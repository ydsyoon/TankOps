using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Integration;
using TankOps.Application.Reports;
using TankOps.Domain.Common;
using TankOps.Domain.Inventory;
using TankOps.Domain.Orders;
using TankOps.Domain.Settlements;

namespace TankOps.Application.Settlements;

public sealed record ContractDto(int Id, string ContractNo, string OwnerCode, DateOnly ValidFrom, DateOnly ValidTo, decimal StoragePricePerKlMonth, decimal MinStorageFee, decimal HandlingPriceTruck, decimal HandlingPriceVessel, decimal HandlingPricePipeline);

public sealed record SettlementLineDto(int LineNo, FeeType FeeType, string Description, decimal BaseQty, decimal UnitPrice, decimal Amount);

public sealed record SettlementDto(long Id, string SettlementNo, string OwnerCode, string YearMonth, SettlementStatus Status, string? CorrectsSettlementNo, decimal Supply, decimal Vat, decimal Total, DateTimeOffset CreatedAt, DateTimeOffset? ConfirmedAt, string? ConfirmedBy, IReadOnlyList<SettlementLineDto> Lines);

public sealed record SettlementCheck(string FeeType, decimal CSharpAmount, decimal SpAmount)
{
    public bool Match => CSharpAmount == SpAmount;
}

/// <summary>
/// 월 정산(FR-61, 설계서 §7.2). 보관료 = 일별 마감 잔액(DailyBalance)으로 kL·일 누계 × 월단가 ÷ 월일수(BR-20),
/// 작업료 = 그 달 원장 입·출고 처리량 × 운송수단별 단가, 부가세 10% 원 미만 절사(BR-21), 확정 후 수정 불가·정정 정산(BR-22).
/// 같은 계산을 저장 프로시저로도 해 두 결과를 대조한다(<see cref="CrossCheckAsync"/>).
/// </summary>
public sealed class SettlementService(IAppDbContext db, IClock clock, ICurrentUser user, IReportingQueries reporting, OutboxWriter outbox)
{
    private static readonly string[] Roles2 = [Roles.Accountant, Roles.Admin];

    public async Task<IReadOnlyList<ContractDto>> GetContractsAsync(CancellationToken ct = default)
    {
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var list = await db.Contracts.AsNoTracking().OrderBy(c => c.ContractNo).ToListAsync(ct).ConfigureAwait(false);
        return list.Select(c => new ContractDto(c.Id, c.ContractNo, owners[c.OwnerId], c.ValidFrom, c.ValidTo, c.StoragePricePerKlMonth, c.MinStorageFee,
            c.HandlingPriceTruck, c.HandlingPriceVessel, c.HandlingPricePipeline)).ToList();
    }

    public async Task<int> CreateContractAsync(string contractNo, string ownerCode, DateOnly from, DateOnly to, decimal storagePrice, decimal minFee, decimal truck, decimal vessel, decimal pipeline, CancellationToken ct = default)
    {
        user.EnsureRole("계약을 등록할 권한이 없습니다.", Roles2);
        var owner = await db.OwnerByCodeAsync(ownerCode, ct).ConfigureAwait(false);
        var contract = Contract.Create(contractNo, owner.Id, from, to, storagePrice, minFee, truck, vessel, pipeline);
        if (await db.Contracts.AnyAsync(c => c.OwnerId == owner.Id && c.ValidFrom <= to && c.ValidTo >= from, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", "같은 화주의 계약 기간이 겹칩니다.");
        }

        db.Contracts.Add(contract);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return contract.Id;
    }

    /// <summary>정산 계산(초안 생성 또는 초안 재계산). 그 달 말일까지 마감되어 있어야 한다.</summary>
    public async Task<string> CalculateAsync(string ownerCode, int year, int month, CancellationToken ct = default)
    {
        user.EnsureRole("정산 권한이 없습니다.", Roles2);
        var first = new DateOnly(year, month, 1);
        var lastDay = first.AddMonths(1).AddDays(-1);
        var lastClosed = await db.LastClosedDateAsync(ct).ConfigureAwait(false);
        if (lastClosed is null || lastClosed < lastDay)
        {
            throw new DomainException("BR-20", $"{year}-{month:D2} 말일({lastDay:yyyy-MM-dd})까지 일마감이 끝나야 정산할 수 있습니다.");
        }

        return await db.ExecuteInTransactionAsync(async token =>
        {
            var owner = await db.OwnerByCodeAsync(ownerCode, token).ConfigureAwait(false);
            var lines = await ComputeLinesAsync(owner.Id, year, month, token).ConfigureAwait(false);
            var ym = $"{year:D4}-{month:D2}";
            var settlements = await db.Settlements.Where(s => s.OwnerId == owner.Id && s.YearMonth == ym).OrderByDescending(s => s.Id).ToListAsync(token).ConfigureAwait(false);
            var draft = settlements.FirstOrDefault(s => s.Status == SettlementStatus.Draft);
            if (draft is null)
            {
                var seq = await db.NextSequenceAsync(SequenceName.SettlementNo, token).ConfigureAwait(false);
                var no = $"ST-{year:D4}{month:D2}-{seq:D4}";
                var confirmed = settlements.FirstOrDefault(s => s.Status != SettlementStatus.Draft);
                draft = confirmed is null
                    ? Settlement.Draft(no, owner.Id, year, month, user.UserName, clock.Now)
                    : Settlement.Correction(no, confirmed, user.UserName, clock.Now);
                db.Settlements.Add(draft);
            }

            draft.ReplaceLines(lines);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return draft.SettlementNo;
        }, ct).ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<(FeeType Type, string Description, decimal BaseQty, decimal UnitPrice, decimal Amount)>> ComputeLinesAsync(int ownerId, int year, int month, CancellationToken ct)
    {
        var first = new DateOnly(year, month, 1);
        var lastDay = first.AddMonths(1).AddDays(-1);
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.OwnerId == ownerId && c.ValidFrom <= first && c.ValidTo >= lastDay, ct).ConfigureAwait(false)
            ?? throw new DomainException("BR-20", $"{year}-{month:D2} 전체 기간을 덮는 계약이 없습니다.");

        var balances = await db.DailyBalances.AsNoTracking()
            .Where(b => b.OwnerId == ownerId && b.BusinessDate >= first && b.BusinessDate <= lastDay).ToListAsync(ct).ConfigureAwait(false);
        var daily = balances.GroupBy(b => b.BusinessDate).Select(g => StandardVolume.FromLiters(g.Sum(b => b.ClosingQty.Liters))).ToList();
        var (storage, topUp, klDays) = FeeCalculator.StorageFee(year, month, daily, contract.StoragePricePerKlMonth, contract.MinStorageFee);

        var lines = new List<(FeeType, string, decimal, decimal, decimal)>
        {
            (FeeType.Storage, $"보관료 {year}-{month:D2} ({klDays:N3} kL·일)", klDays, contract.StoragePricePerKlMonth, storage),
        };
        if (topUp > 0)
        {
            lines.Add((FeeType.StorageMinimum, "최소 보관료 차액", 1m, topUp, topUp));
        }

        // 작업료: 그 달의 오더 입·출고 원장(역분개 반영) 처리량 × 운송수단 단가
        var entries = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && e.BusinessDate >= first && e.BusinessDate <= lastDay && e.RefType == "ORDER"
                && (e.TxnType == LedgerTxnType.Receipt || e.TxnType == LedgerTxnType.Shipment))
            .Select(e => new { e.Id, e.RefId, e.Qty }).ToListAsync(ct).ConfigureAwait(false);
        var reversed = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.OwnerId == ownerId && e.TxnType == LedgerTxnType.Reversal && e.ReversalOfEntryId != null)
            .Select(e => e.ReversalOfEntryId!.Value).ToListAsync(ct).ConfigureAwait(false);
        var reversedSet = reversed.ToHashSet();
        var orderIds = entries.Select(e => e.RefId).Distinct().ToList();
        var modes = await db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Mode, ct).ConfigureAwait(false);

        foreach (var mode in new[] { TransportMode.Truck, TransportMode.Vessel, TransportMode.Pipeline })
        {
            var liters = entries.Where(e => !reversedSet.Contains(e.Id) && modes.GetValueOrDefault(e.RefId) == mode).Sum(e => Math.Abs(e.Qty.Liters));
            if (liters == 0)
            {
                continue;
            }

            var price = contract.HandlingPrice(mode);
            lines.Add((FeeCalculator.HandlingType(mode), $"작업료({mode}) {liters / 1000m:N3} kL", liters / 1000m, price, FeeCalculator.HandlingFee(StandardVolume.FromLiters(liters), price)));
        }

        return lines;
    }

    /// <summary>C# 계산과 저장 프로시저(stl.usp_Settlement_Calculate) 계산을 유형별로 대조한다.</summary>
    public async Task<IReadOnlyList<SettlementCheck>> CrossCheckAsync(string ownerCode, int year, int month, CancellationToken ct = default)
    {
        user.EnsureRole("정산 권한이 없습니다.", Roles2);
        var owner = await db.OwnerByCodeAsync(ownerCode, ct).ConfigureAwait(false);
        var cs = await ComputeLinesAsync(owner.Id, year, month, ct).ConfigureAwait(false);
        var sp = await reporting.SettlementBySpAsync(owner.Id, year, month, ct).ConfigureAwait(false);
        var types = cs.Select(l => l.Type.ToString()).Union(sp.Select(s => s.FeeType)).Distinct().OrderBy(x => x, StringComparer.Ordinal);
        return types.Select(t => new SettlementCheck(t, cs.Where(l => l.Type.ToString() == t).Sum(l => l.Amount), sp.Where(s => s.FeeType == t).Sum(s => s.Amount))).ToList();
    }

    public async Task ConfirmAsync(string settlementNo, CancellationToken ct = default)
    {
        user.EnsureRole("정산 확정 권한이 없습니다.", Roles2);
        await db.ExecuteInTransactionAsync(async token =>
        {
            var s = await db.Settlements.SingleOrDefaultAsync(x => x.SettlementNo == settlementNo, token).ConfigureAwait(false) ?? throw new NotFoundException("정산서", settlementNo);
            s.Confirm(user.UserName, clock.Now);
            var owner = await db.Owners.AsNoTracking().SingleAsync(o => o.Id == s.OwnerId, token).ConfigureAwait(false);
            string? corrects = s.CorrectsSettlementId is { } cid
                ? await db.Settlements.AsNoTracking().Where(x => x.Id == cid).Select(x => x.SettlementNo).SingleAsync(token).ConfigureAwait(false)
                : null;
            outbox.Add(ErpMessageTypes.Settlement, s.SettlementNo, new SettlementMessage(s.SettlementNo, owner.Code, s.YearMonth, corrects, s.SupplyAmount, s.VatAmount, s.TotalAmount,
                s.Lines.Select(l => new SettlementMessageLine(l.FeeType.ToString(), l.Description, l.BaseQty, l.UnitPrice, l.Amount)).ToList()));
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SettlementDto>> ListAsync(string? yearMonth, CancellationToken ct = default)
    {
        var query = db.Settlements.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(yearMonth))
        {
            query = query.Where(s => s.YearMonth == yearMonth);
        }

        if (user.OwnerScopeId is { } scope)
        {
            query = query.Where(s => s.OwnerId == scope && s.Status != SettlementStatus.Draft);
        }

        var list = await query.OrderByDescending(s => s.Id).Take(200).ToListAsync(ct).ConfigureAwait(false);
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var numbers = await db.Settlements.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.SettlementNo, ct).ConfigureAwait(false);
        return list.Select(s => new SettlementDto(s.Id, s.SettlementNo, owners[s.OwnerId], s.YearMonth, s.Status,
            s.CorrectsSettlementId is { } c ? numbers.GetValueOrDefault(c) : null, s.SupplyAmount, s.VatAmount, s.TotalAmount, s.CreatedAt, s.ConfirmedAt, s.ConfirmedBy,
            s.Lines.OrderBy(l => l.LineNo).Select(l => new SettlementLineDto(l.LineNo, l.FeeType, l.Description, l.BaseQty, l.UnitPrice, l.Amount)).ToList())).ToList();
    }

    public async Task<SettlementData> GetPrintDataAsync(string settlementNo, CancellationToken ct = default)
    {
        var dto = (await ListAsync(null, ct).ConfigureAwait(false)).SingleOrDefault(s => s.SettlementNo == settlementNo) ?? throw new NotFoundException("정산서", settlementNo);
        var owner = await db.OwnerByCodeAsync(dto.OwnerCode, ct).ConfigureAwait(false);
        return new SettlementData(dto.SettlementNo, owner.Code, owner.Name, owner.BizRegNo, dto.YearMonth, dto.Status.ToString(), dto.CorrectsSettlementNo,
            dto.Lines.Select(l => new SettlementLineData(l.LineNo, l.FeeType.ToString(), l.Description, l.BaseQty, l.UnitPrice, l.Amount)).ToList(),
            dto.Supply, dto.Vat, dto.Total, dto.ConfirmedAt, dto.ConfirmedBy);
    }
}
