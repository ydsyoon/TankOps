using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Integration;
using TankOps.Domain.Approvals;
using TankOps.Domain.Closing;
using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.Inventory;
using TankOps.Domain.Trucking;

namespace TankOps.Application.Closing;

public enum CloseOutcome
{
    Closed,
    LedgerMismatch,
    MissingGauging,
    OpenWork,
    Held,
}

public sealed record CloseLineDto(string TankCode, string ProductCode, decimal BookL15, decimal PhysicalL15, decimal DiffL15, decimal DiffPct, decimal TolerancePct, bool WithinTolerance);

public sealed record CloseResult(DateOnly BusinessDate, CloseOutcome Outcome, IReadOnlyList<LedgerMismatch> Mismatches, IReadOnlyList<string> Problems, IReadOnlyList<CloseLineDto> Lines)
{
    public bool Closed => Outcome == CloseOutcome.Closed;
}

public sealed record DailyCloseDto(DateOnly BusinessDate, DailyCloseStatus Status, string? RequestedBy, string? ApprovedBy, string? ClosedBy, DateTimeOffset? ClosedAt, string? HeldReason, IReadOnlyList<CloseLineDto> Lines);

/// <summary>
/// 일마감(FR-50, 설계서 §7.1):
/// ① 사전 점검(미완료 출하·선박 작업) ② 원장 검산(BR-14b) ③ 탱크별 마감 계측 확인 ④ 장부 vs 실물 대사(BR-14)
/// ⑤ 허용치 초과면 보류 + 승인 요청(BR-16) ⑥ 손실/이득 화주 배분 전기 ⑦ 일별 잔액 스냅샷 ⑧ ERP 일일 재고 Outbox ⑨ 일자 잠금(BR-07).
/// ⑥~⑨는 한 트랜잭션이다.
/// </summary>
public sealed class ClosingService(IAppDbContext db, ILedgerVerifier verifier, IReportingQueries reporting, IClock clock, ICurrentUser user, OutboxWriter outbox)
{
    public Task<DateOnly?> GetLastClosedDateAsync(CancellationToken ct = default) => db.LastClosedDateAsync(ct);

    public async Task<IReadOnlyList<DailyCloseDto>> ListAsync(int take = 31, CancellationToken ct = default)
    {
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var closes = await db.DailyCloses.AsNoTracking().OrderByDescending(c => c.BusinessDate).Take(take).ToListAsync(ct).ConfigureAwait(false);
        return closes.Select(c => new DailyCloseDto(c.BusinessDate, c.Status, c.RequestedBy, c.ApprovedBy, c.ClosedBy, c.ClosedAt, c.HeldReason,
            c.Lines.Select(l => ToDto(l, tanks, products)).ToList())).ToList();
    }

    public async Task<CloseResult> CloseAsync(DateOnly businessDate, CancellationToken ct = default)
    {
        user.EnsureRole("일마감 권한이 없습니다.", Roles.Supervisor, Roles.Operator);
        if (businessDate >= clock.BusinessDate)
        {
            throw new DomainException("BR-07", "당일 또는 미래 일자는 마감할 수 없습니다.");
        }

        var last = await db.LastClosedDateAsync(ct).ConfigureAwait(false);
        if (last is { } l && businessDate <= l)
        {
            throw new DomainException("STATE", $"{businessDate:yyyy-MM-dd}는 이미 마감되었습니다.");
        }

        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, ct).ConfigureAwait(false);
        var tankCodes = tanks.ToDictionary(t => t.Key, t => t.Value.Code);
        var productCodes = products.ToDictionary(p => p.Key, p => p.Value.Code);

        // ① 사전 점검: 그 일자까지의 출하표가 적재~대조 중이거나 보류면 마감하지 않는다.
        var openTickets = await db.TruckTickets.AsNoTracking()
            .Where(t => t.BusinessDate <= businessDate && (t.Status == TicketStatus.Loading || t.Status == TicketStatus.Loaded || t.Status == TicketStatus.GrossWeighed || t.Status == TicketStatus.Held))
            .Select(t => t.TicketNo + " " + t.Status).ToListAsync(ct).ConfigureAwait(false);
        if (openTickets.Count > 0)
        {
            return new CloseResult(businessDate, CloseOutcome.OpenWork, [], openTickets.Select(t => "미완료 출하: " + t).ToList(), []);
        }

        // ② 원장 검산
        var mismatches = await verifier.VerifyAsync(ct).ConfigureAwait(false);
        if (mismatches.Count > 0)
        {
            return new CloseResult(businessDate, CloseOutcome.LedgerMismatch, mismatches, [], []);
        }

        // ③ 마감 계측: 장부 재고가 있거나 제품이 지정된 탱크는 그 일자의 Closing 계측이 있어야 한다.
        var book = await reporting.BookAsOfAsync(businessDate, ct).ConfigureAwait(false);
        var bookByTank = book.GroupBy(b => b.TankId).ToDictionary(g => g.Key, g => g.ToList());
        var gaugings = (await db.TankGaugings.AsNoTracking()
                .Where(g => g.BusinessDate == businessDate && g.Purpose == GaugePurpose.Closing)
                .ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(g => g.TankId).ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.MeasuredAt).First());

        var targetTanks = tanks.Values.Where(t => bookByTank.ContainsKey(t.Id) && bookByTank[t.Id].Sum(b => b.QtyL15) != 0).OrderBy(t => t.Code).ToList();
        var missing = targetTanks.Where(t => !gaugings.ContainsKey(t.Id)).Select(t => $"마감 계측 없음: {t.Code}").ToList();
        if (missing.Count > 0)
        {
            return new CloseResult(businessDate, CloseOutcome.MissingGauging, [], missing, []);
        }

        return await db.ExecuteInTransactionAsync(async token =>
        {
            var close = await db.DailyCloses.SingleOrDefaultAsync(c => c.BusinessDate == businessDate, token).ConfigureAwait(false);
            if (close is null)
            {
                close = DailyClose.Start(businessDate, last);
                db.DailyCloses.Add(close);
            }

            // ④ 대사(승인된 보류건은 승인 당시 대사 결과를 그대로 쓴다)
            var approved = close.Status == DailyCloseStatus.Open && close.ApprovedBy is not null && close.Lines.Count > 0;
            if (!approved)
            {
                var lines = targetTanks.Select(t =>
                {
                    var g = gaugings[t.Id];
                    var rows = bookByTank[t.Id];
                    return CloseLine.Reconcile(t.Id, g.ProductId, g.Id,
                        StandardVolume.FromLiters(rows.Sum(r => r.QtyL15)), Mass.FromKilograms(rows.Sum(r => r.MassKg)),
                        g.Gsv, g.MassAir, products[g.ProductId].LossTolerancePct);
                }).ToList();

                if (!close.Reconcile(lines, user.UserName))
                {
                    // ⑤ 보류 + 승인 요청(이미 대기 중이면 새로 만들지 않음)
                    var refKey = $"CLOSE:{businessDate:yyyy-MM-dd}";
                    if (!await db.ApprovalRequests.AnyAsync(a => a.RefKey == refKey && a.Status == ApprovalStatus.Pending, token).ConfigureAwait(false))
                    {
                        db.ApprovalRequests.Add(ApprovalRequest.Create(ApprovalKind.CloseOverTolerance, refKey,
                            $"일마감 {businessDate:yyyy-MM-dd} 허용치 초과 — {close.HeldReason}", "{}", user.UserName, clock.Now));
                    }

                    await db.SaveChangesAsync(token).ConfigureAwait(false);
                    return new CloseResult(businessDate, CloseOutcome.Held, [], [close.HeldReason ?? "허용치 초과"], close.Lines.Select(x => ToDto(x, tankCodes, productCodes)).ToList());
                }
            }

            // ⑥ 손실/이득 배분 전기(BR-14). 마감일자로 전기하고 멱등 키로 중복을 막는다.
            var stocks = new Dictionary<(int, int), decimal>();
            var pendingMass = new Dictionary<(int, int), decimal>();
            foreach (var line in close.Lines.Where(x => x.DiffQty != StandardVolume.Zero))
            {
                var holders = bookByTank[line.TankId].Where(r => r.QtyL15 > 0).OrderBy(r => r.OwnerId).ToList();
                if (holders.Count == 0)
                {
                    continue;
                }

                var qtyShares = GainLossAllocator.Allocate(line.DiffQty.Liters, holders.Select(h => (h.OwnerId, h.QtyL15)).ToList());
                var massShares = GainLossAllocator.Allocate(line.PhysicalMass.Kilograms - line.BookMass.Kilograms, holders.Select(h => (h.OwnerId, h.QtyL15)).ToList())
                    .ToDictionary(s => s.OwnerId, s => s.Share);
                foreach (var (ownerId, share) in qtyShares.Where(s => s.Share != 0))
                {
                    var key = $"GL:{businessDate:yyyyMMdd}:{line.TankId}:{ownerId}";
                    if (await db.LedgerEntries.AnyAsync(e => e.IdempotencyKey == key, token).ConfigureAwait(false))
                    {
                        continue;
                    }

                    var entry = LedgerEntry.Post(LedgerTxnType.GainLoss, ownerId, line.TankId, line.ProductId,
                        StandardVolume.FromLiters(share), Mass.FromKilograms(massShares[ownerId]), businessDate, "CLOSE", line.GaugingId, key,
                        user.UserName, clock.Now, memo: $"일마감 {businessDate:yyyy-MM-dd} 손실/이득 배분", approvedBy: close.ApprovedBy);
                    InventoryPosting.Apply(entry, await db.OwnerStockAsync(ownerId, line.ProductId, token).ConfigureAwait(false),
                        await db.BalanceAsync(ownerId, line.TankId, line.ProductId, token).ConfigureAwait(false), last);
                    db.LedgerEntries.Add(entry);
                    stocks[(ownerId, line.ProductId)] = stocks.GetValueOrDefault((ownerId, line.ProductId)) + share;
                    pendingMass[(ownerId, line.ProductId)] = pendingMass.GetValueOrDefault((ownerId, line.ProductId)) + massShares[ownerId];
                }
            }

            // 배분 전기를 마감 잠금보다 먼저 저장한다(DB 트리거가 잠긴 일자 전기를 막으므로 순서가 중요).
            await db.SaveChangesAsync(token).ConfigureAwait(false);

            // ⑦ 일별 잔액 스냅샷(화주 × 제품) = 마감일 장부 + 배분분
            var snapshots = book.GroupBy(b => (b.OwnerId, b.ProductId))
                .Select(g => (g.Key.OwnerId, g.Key.ProductId, Qty: g.Sum(x => x.QtyL15), Mass: g.Sum(x => x.MassKg))).ToList();
            var existing = await db.DailyBalances.Where(b => b.BusinessDate == businessDate).ToListAsync(token).ConfigureAwait(false);
            db.DailyBalances.RemoveRange(existing);
            foreach (var s in snapshots)
            {
                var addQty = stocks.GetValueOrDefault((s.OwnerId, s.ProductId));
                var addMass = pendingMass.GetValueOrDefault((s.OwnerId, s.ProductId));
                db.DailyBalances.Add(DailyBalance.Snapshot(businessDate, s.OwnerId, s.ProductId,
                    StandardVolume.FromLiters(s.Qty + addQty), Mass.FromKilograms(s.Mass + addMass)));
            }

            // ⑧ ERP 일일 재고(IF-03)
            var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, token).ConfigureAwait(false);
            outbox.Add(ErpMessageTypes.DailyInventory, businessDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                new DailyInventoryMessage(businessDate, snapshots.Select(s => new DailyInventoryLine(owners[s.OwnerId], productCodes[s.ProductId],
                    s.Qty + stocks.GetValueOrDefault((s.OwnerId, s.ProductId)), s.Mass + pendingMass.GetValueOrDefault((s.OwnerId, s.ProductId)))).ToList()));

            // ⑨ 잠금
            close.Close(user.UserName, clock.Now);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return new CloseResult(businessDate, CloseOutcome.Closed, [], [], close.Lines.Select(x => ToDto(x, tankCodes, productCodes)).ToList());
        }, ct).ConfigureAwait(false);
    }

    private static CloseLineDto ToDto(CloseLine l, Dictionary<int, string> tanks, Dictionary<int, string> products) =>
        new(tanks[l.TankId], products[l.ProductId], l.BookQty.Liters, l.PhysicalQty.Liters, l.DiffQty.Liters, l.DiffPct, l.TolerancePct, l.WithinTolerance);
}
