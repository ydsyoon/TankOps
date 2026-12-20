using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Common;
using TankOps.Domain.Inventory;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Application.Inventory;

/// <summary>
/// 작업 실적 확정. P1 은 운영 담당이 확정 수량을 직접 입력하고,
/// P2 에서 탱크로리 출하(계근·배치)와 선박 전후 계측이 같은 메서드를 호출한다.
/// </summary>
public sealed record ConfirmWorkCommand(string OrderNo, string TankCode, decimal QtyL15, decimal MassKg, string SourceRef);

public sealed record PostingResult(long EntryId, bool AlreadyPosted);

public sealed record OwnerStockDto(string OwnerCode, string ProductCode, decimal BookL15, decimal ReservedL15, decimal HeldL15, decimal AvailableL15, decimal BookMassKg);

public sealed record TankBalanceDto(string OwnerCode, string TankCode, string ProductCode, decimal QtyL15, decimal MassKg);

public sealed record LedgerLineDto(long EntryId, DateOnly BusinessDate, string OwnerCode, string TankCode, string ProductCode, LedgerTxnType TxnType, decimal QtyL15, decimal MassKg, string RefType, long RefId, long? ReversalOfEntryId, string PostedBy, string? ApprovedBy, DateTimeOffset PostedAt, string? Memo);

public sealed record TransferCommand(string FromOwnerCode, string FromTankCode, string ToOwnerCode, string ToTankCode, decimal QtyL15, string SourceRef, string? Memo);

public sealed record AdjustmentRequest(string OwnerCode, string TankCode, decimal QtyL15, decimal MassKg, string ReasonCode, string Memo);

public sealed record StatementLineDto(string OwnerCode, string ProductCode, decimal OpeningL15, decimal ReceiptL15, decimal ShipmentL15, decimal TransferL15, decimal GainLossL15, decimal AdjustmentL15, decimal ClosingL15, decimal ClosingMassKg);

public sealed class InventoryService(IAppDbContext db, IClock clock, ICurrentUser user, OperationsOptions options, IReportingQueries reporting)
{

    /// <summary>입고 확정: 원장 Receipt 전기 + 오더 실적 반영. 같은 SourceRef 재요청은 멱등(BR-17).</summary>
    public Task<PostingResult> ConfirmReceiptAsync(ConfirmWorkCommand cmd, CancellationToken ct = default) =>
        ConfirmAsync(cmd, OrderDirection.Receipt, ct);

    /// <summary>출고 확정: 예약 소진 + 원장 Shipment 전기 + 오더 실적 반영(BR-01, BR-17).</summary>
    public Task<PostingResult> ConfirmShipmentAsync(ConfirmWorkCommand cmd, CancellationToken ct = default) =>
        ConfirmAsync(cmd, OrderDirection.Shipment, ct);

    /// <summary>정정(BR-07 역분개, BR-16 2인 승인). 승인자는 Supervisor 여야 한다.</summary>
    public async Task<PostingResult> ReverseAsync(long entryId, string requestedBy, string reason, CancellationToken ct = default)
    {
        if (!user.IsInRole(Roles.Supervisor))
        {
            throw new ForbiddenException("정정 승인은 운영 책임자(Supervisor)만 할 수 있습니다.");
        }

        return await db.ExecuteInTransactionAsync(async token =>
        {
            if (await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.IdempotencyKey == $"REV:{entryId}", token).ConfigureAwait(false) is { } done)
            {
                return new PostingResult(done.Id, true);
            }

            var original = await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == entryId, token).ConfigureAwait(false)
                ?? throw new NotFoundException("원장", entryId.ToString(System.Globalization.CultureInfo.InvariantCulture));

            var reversal = LedgerEntry.Reverse(original, clock.BusinessDate, requestedBy, user.UserName, reason, clock.Now);
            var stock = await db.OwnerStockAsync(original.OwnerId, original.ProductId, token).ConfigureAwait(false);
            var balance = await db.BalanceAsync(original.OwnerId, original.TankId, original.ProductId, token).ConfigureAwait(false);
            InventoryPosting.Apply(reversal, stock, balance, await db.LastClosedDateAsync(token).ConfigureAwait(false));

            db.LedgerEntries.Add(reversal);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return new PostingResult(reversal.Id, false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OwnerStockDto>> GetOwnerStocksAsync(string? ownerCode = null, CancellationToken ct = default)
    {
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var query = db.OwnerStocks.AsNoTracking().AsQueryable();
        if (user.OwnerScopeId is { } scope)
        {
            query = query.Where(s => s.OwnerId == scope);
        }

        var stocks = await query.ToListAsync(ct).ConfigureAwait(false);
        return stocks
            .Select(s => new OwnerStockDto(owners[s.OwnerId], products[s.ProductId], s.BookQty.Liters, s.ReservedQty.Liters,
                s.HeldQty.Liters, s.Available.Liters, s.BookMass.Kilograms))
            .Where(s => ownerCode is null || s.OwnerCode == Lookups.NormalizeCode(ownerCode))
            .OrderBy(s => s.OwnerCode).ThenBy(s => s.ProductCode)
            .ToList();
    }

    public async Task<IReadOnlyList<TankBalanceDto>> GetTankBalancesAsync(CancellationToken ct = default)
    {
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);
        var query = db.InventoryBalances.AsNoTracking().AsQueryable();
        if (user.OwnerScopeId is { } scope)
        {
            query = query.Where(b => b.OwnerId == scope);
        }

        var balances = await query.ToListAsync(ct).ConfigureAwait(false);
        return balances
            .Where(b => b.Qty != StandardVolume.Zero)
            .Select(b => new TankBalanceDto(owners[b.OwnerId], tanks[b.TankId], products[b.ProductId], b.Qty.Liters, b.MassKg.Kilograms))
            .OrderBy(b => b.TankCode).ThenBy(b => b.OwnerCode)
            .ToList();
    }

    public async Task<IReadOnlyList<LedgerLineDto>> GetLedgerAsync(string? ownerCode, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);

        var query = db.LedgerEntries.AsNoTracking().Where(e => e.BusinessDate >= from && e.BusinessDate <= to);
        if (user.OwnerScopeId is { } scope)
        {
            query = query.Where(e => e.OwnerId == scope);
        }
        else if (!string.IsNullOrWhiteSpace(ownerCode))
        {
            var key = Lookups.NormalizeCode(ownerCode);
            var ownerId = owners.FirstOrDefault(o => o.Value == key).Key;
            query = query.Where(e => e.OwnerId == ownerId);
        }

        var entries = await query.OrderBy(e => e.Id).Take(5_000).ToListAsync(ct).ConfigureAwait(false);
        return entries.Select(e => new LedgerLineDto(
            e.Id, e.BusinessDate, owners[e.OwnerId], tanks[e.TankId], products[e.ProductId], e.TxnType,
            e.Qty.Liters, e.MassKg.Kilograms, e.RefType, e.RefId, e.ReversalOfEntryId, e.PostedBy, e.ApprovedBy, e.PostedAt, e.Memo)).ToList();
    }

    private async Task<PostingResult> ConfirmAsync(ConfirmWorkCommand cmd, OrderDirection direction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        user.EnsureRole("작업 실적을 확정할 권한이 없습니다.", Roles.Operator, Roles.WeighClerk);

        var idempotencyKey = $"{direction}:{Guard(cmd.SourceRef)}";

        return await db.ExecuteInTransactionAsync(async token =>
        {
            if (await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.IdempotencyKey == idempotencyKey, token).ConfigureAwait(false) is { } done)
            {
                return new PostingResult(done.Id, true); // BR-17 멱등
            }

            var order = await db.OrderByNoAsync(cmd.OrderNo, token).ConfigureAwait(false);
            if (order.Direction != direction)
            {
                throw new DomainException("STATE", $"오더 {order.OrderNo}는 {order.Direction} 오더입니다.");
            }

            var tank = await db.TankByCodeAsync(cmd.TankCode, token).ConfigureAwait(false);
            var qty = StandardVolume.FromLiters(RoundingPolicy.Quantity(cmd.QtyL15));
            var mass = Mass.FromKilograms(RoundingPolicy.Quantity(cmd.MassKg));

            var kind = direction == OrderDirection.Receipt ? TankOperationKind.Receipt : TankOperationKind.Shipment;
            tank.StartOperation(kind, clock.Now);
            var entry = await PostWorkAsync(order, tank, qty, mass, idempotencyKey, cmd.SourceRef, token).ConfigureAwait(false);
            tank.CompleteOperation(clock.Now, options.SettlingTime);

            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return new PostingResult(entry.Id, false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 오더 작업 실적 전기(탱크로리·선박·파이프라인 공통, 호출자 트랜잭션 안에서 실행).
    /// 입고는 BR-02/BR-03, 출고는 예약 소진(BR-01, BR-09). 원장 RefType=ORDER, RefId=오더 ID.
    /// 호출자가 멱등 키 중복을 먼저 확인해야 한다(BR-17).
    /// </summary>
    internal async Task<LedgerEntry> PostWorkAsync(Order order, Tank tank, StandardVolume qty, Mass mass, string idempotencyKey, string memo, CancellationToken token)
    {
        if (order.Allocations.All(a => a.TankId != tank.Id))
        {
            throw new DomainException("BR-02", $"탱크 {tank.Code}는 오더 {order.OrderNo}에 배정되지 않았습니다.");
        }

        var date = clock.BusinessDate;
        order.EnsureCanStartWork(date);

        if (qty <= StandardVolume.Zero || mass.Kilograms <= 0)
        {
            throw new DomainException("VALIDATION", "확정 수량과 질량은 0보다 커야 합니다.");
        }

        StandardVolume consumed = StandardVolume.Zero;
        if (order.Direction == OrderDirection.Receipt)
        {
            var tankStock = await db.TankStockAsync(tank.Id, token).ConfigureAwait(false);
            tank.EnsureCanStore(order.ProductId, tankStock);
            tank.EnsureCanReceive(tankStock, qty);
        }
        else
        {
            var reservation = await db.Reservations
                .SingleOrDefaultAsync(r => r.OrderId == order.Id && r.Status == ReservationStatus.Active, token).ConfigureAwait(false);
            consumed = reservation?.Consume(qty) ?? StandardVolume.Zero;
        }

        var receipt = order.Direction == OrderDirection.Receipt;
        var entry = LedgerEntry.Post(
            receipt ? LedgerTxnType.Receipt : LedgerTxnType.Shipment,
            order.OwnerId, tank.Id, order.ProductId, receipt ? qty : -qty, receipt ? mass : -mass, date,
            "ORDER", order.Id, idempotencyKey, user.UserName, clock.Now, memo: memo);

        var stock = await db.OwnerStockAsync(order.OwnerId, order.ProductId, token).ConfigureAwait(false);
        var balance = await db.BalanceAsync(order.OwnerId, tank.Id, order.ProductId, token).ConfigureAwait(false);
        InventoryPosting.Apply(entry, stock, balance, await db.LastClosedDateAsync(token).ConfigureAwait(false), consumed);

        order.RecordProgress(qty);
        db.LedgerEntries.Add(entry);
        return entry;
    }

    /// <summary>
    /// 탱크 간 이송·화주 간 명의 변경(FR-23). 같은 제품끼리만, 받는 탱크는 BR-02/BR-03 검사. 같은 SourceRef 재요청은 멱등.
    /// </summary>
    public async Task<PostingResult> TransferAsync(TransferCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        user.EnsureRole("이송·명의 변경 권한이 없습니다.", Roles.Operator, Roles.Admin);
        var key = $"TRF:{Guard(cmd.SourceRef)}";

        return await db.ExecuteInTransactionAsync(async token =>
        {
            if (await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.IdempotencyKey == key + ":OUT", token).ConfigureAwait(false) is { } done)
            {
                return new PostingResult(done.Id, true);
            }

            var fromOwner = await db.OwnerByCodeAsync(cmd.FromOwnerCode, token).ConfigureAwait(false);
            var toOwner = await db.OwnerByCodeAsync(cmd.ToOwnerCode, token).ConfigureAwait(false);
            var fromTank = await db.TankByCodeAsync(cmd.FromTankCode, token).ConfigureAwait(false);
            var toTank = await db.TankByCodeAsync(cmd.ToTankCode, token).ConfigureAwait(false);
            if (fromOwner.Id == toOwner.Id && fromTank.Id == toTank.Id)
            {
                throw new DomainException("VALIDATION", "보내는 쪽과 받는 쪽이 같습니다.");
            }

            var productId = fromTank.ProductId ?? throw new DomainException("VALIDATION", $"탱크 {fromTank.Code}에 제품이 없습니다.");
            var product = await db.Products.SingleAsync(p => p.Id == productId, token).ConfigureAwait(false);
            var qty = StandardVolume.FromLiters(RoundingPolicy.Quantity(cmd.QtyL15));
            if (qty <= StandardVolume.Zero)
            {
                throw new DomainException("VALIDATION", "이송 수량은 0보다 커야 합니다.");
            }

            var mass = Domain.Gauging.VolumeConversion.MassOf(qty, new Density15(product.RefDensity15));
            if (fromTank.Id != toTank.Id)
            {
                var toStock = await db.TankStockAsync(toTank.Id, token).ConfigureAwait(false);
                toTank.EnsureCanStore(productId, toStock);
                toTank.EnsureCanReceive(toStock, qty);
            }

            var date = clock.BusinessDate;
            var last = await db.LastClosedDateAsync(token).ConfigureAwait(false);
            var memo = string.IsNullOrWhiteSpace(cmd.Memo) ? cmd.SourceRef : $"{cmd.SourceRef} {cmd.Memo}";
            var outEntry = LedgerEntry.Post(LedgerTxnType.TransferOut, fromOwner.Id, fromTank.Id, productId, -qty, -mass, date, "TRANSFER", 0, key + ":OUT", user.UserName, clock.Now, memo);
            var inEntry = LedgerEntry.Post(LedgerTxnType.TransferIn, toOwner.Id, toTank.Id, productId, qty, mass, date, "TRANSFER", 0, key + ":IN", user.UserName, clock.Now, memo);

            InventoryPosting.Apply(outEntry, await db.OwnerStockAsync(fromOwner.Id, productId, token).ConfigureAwait(false),
                await db.BalanceAsync(fromOwner.Id, fromTank.Id, productId, token).ConfigureAwait(false), last);
            InventoryPosting.Apply(inEntry, await db.OwnerStockAsync(toOwner.Id, productId, token).ConfigureAwait(false),
                await db.BalanceAsync(toOwner.Id, toTank.Id, productId, token).ConfigureAwait(false), last);

            db.LedgerEntries.AddRange(outEntry, inEntry);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return new PostingResult(outEntry.Id, false);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>재고 조정 요청(FR-24). 운영 책임자가 승인하면 Adjustment 로 전기된다(BR-16).</summary>
    public async Task<long> RequestAdjustmentAsync(AdjustmentRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        user.EnsureRole("재고 조정을 요청할 권한이 없습니다.", Roles.Operator, Roles.Admin);
        var owner = await db.OwnerByCodeAsync(request.OwnerCode, ct).ConfigureAwait(false);
        var tank = await db.TankByCodeAsync(request.TankCode, ct).ConfigureAwait(false);
        if (request.QtyL15 == 0 || string.IsNullOrWhiteSpace(request.Memo) || string.IsNullOrWhiteSpace(request.ReasonCode))
        {
            throw new DomainException("VALIDATION", "조정 수량(0 아님), 사유 코드, 사유는 필수입니다.");
        }

        var approval = Domain.Approvals.ApprovalRequest.Create(
            Domain.Approvals.ApprovalKind.StockAdjustment, $"ADJ:{owner.Code}:{tank.Code}",
            $"재고 조정 {owner.Code} {tank.Code} {request.QtyL15:+#,0;-#,0} L ({request.ReasonCode})",
            Lookups.Json(request), user.UserName, clock.Now);
        db.ApprovalRequests.Add(approval);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return approval.Id;
    }

    /// <summary>원장 정정 요청(FR-51). 운영 책임자가 승인하면 역분개된다(BR-07, BR-16).</summary>
    public async Task<long> RequestCorrectionAsync(long entryId, string reason, CancellationToken ct = default)
    {
        user.EnsureRole("정정을 요청할 권한이 없습니다.", Roles.Operator, Roles.WeighClerk, Roles.Admin);
        var entry = await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == entryId, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("원장", entryId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (entry.TxnType == LedgerTxnType.Reversal)
        {
            throw new DomainException("BR-07", "역분개 거래는 다시 역분개할 수 없습니다.");
        }

        var approval = Domain.Approvals.ApprovalRequest.Create(
            Domain.Approvals.ApprovalKind.LedgerCorrection, $"REV:{entryId}",
            $"원장 #{entryId} 정정(역분개) {entry.TxnType} {entry.Qty.Liters:N0} L",
            Lookups.Json(new CorrectionPayload(entryId, Domain.Common.Guard2.NotBlank(reason, "정정 사유"))), user.UserName, clock.Now);
        db.ApprovalRequests.Add(approval);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return approval.Id;
    }

    internal sealed record CorrectionPayload(long EntryId, string Reason);

    /// <summary>승인된 재고 조정 전기(ApprovalService 가 같은 트랜잭션에서 호출).</summary>
    internal async Task ApplyAdjustmentAsync(AdjustmentRequest request, string requestedBy, string approvedBy, long approvalId, CancellationToken token)
    {
        var owner = await db.OwnerByCodeAsync(request.OwnerCode, token).ConfigureAwait(false);
        var tank = await db.TankByCodeAsync(request.TankCode, token).ConfigureAwait(false);
        var productId = tank.ProductId ?? throw new DomainException("VALIDATION", $"탱크 {tank.Code}에 제품이 없습니다.");
        var entry = LedgerEntry.Post(
            LedgerTxnType.Adjustment, owner.Id, tank.Id, productId,
            StandardVolume.FromLiters(RoundingPolicy.Quantity(request.QtyL15)), Mass.FromKilograms(RoundingPolicy.Quantity(request.MassKg)),
            clock.BusinessDate, "ADJUSTMENT", approvalId, $"ADJ:{approvalId}", requestedBy, clock.Now,
            memo: $"[{request.ReasonCode}] {request.Memo}", approvedBy: approvedBy);
        InventoryPosting.Apply(entry, await db.OwnerStockAsync(owner.Id, productId, token).ConfigureAwait(false),
            await db.BalanceAsync(owner.Id, tank.Id, productId, token).ConfigureAwait(false), await db.LastClosedDateAsync(token).ConfigureAwait(false));
        db.LedgerEntries.Add(entry);
    }

    /// <summary>승인된 정정(역분개) 전기.</summary>
    internal async Task ApplyCorrectionAsync(CorrectionPayload payload, string requestedBy, string approvedBy, CancellationToken token)
    {
        if (await db.LedgerEntries.AsNoTracking().AnyAsync(e => e.IdempotencyKey == $"REV:{payload.EntryId}", token).ConfigureAwait(false))
        {
            return;
        }

        var original = await db.LedgerEntries.AsNoTracking().SingleAsync(e => e.Id == payload.EntryId, token).ConfigureAwait(false);
        var reversal = LedgerEntry.Reverse(original, clock.BusinessDate, requestedBy, approvedBy, payload.Reason, clock.Now);
        InventoryPosting.Apply(reversal, await db.OwnerStockAsync(original.OwnerId, original.ProductId, token).ConfigureAwait(false),
            await db.BalanceAsync(original.OwnerId, original.TankId, original.ProductId, token).ConfigureAwait(false), await db.LastClosedDateAsync(token).ConfigureAwait(false));
        db.LedgerEntries.Add(reversal);
    }

    /// <summary>화주 수불부(FR-21): 기초·입고·출고·이송·손실이득·조정·기말.</summary>
    public async Task<IReadOnlyList<StatementLineDto>> GetStatementAsync(DateOnly from, DateOnly to, string? ownerCode, CancellationToken ct = default)
    {
        if (to < from)
        {
            throw new DomainException("VALIDATION", "조회 종료일이 시작일보다 빠릅니다.");
        }

        int? ownerId = user.OwnerScopeId;
        if (ownerId is null && !string.IsNullOrWhiteSpace(ownerCode))
        {
            ownerId = (await db.OwnerByCodeAsync(ownerCode, ct).ConfigureAwait(false)).Id;
        }

        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var rows = await reporting.StatementAsync(from, to, ownerId, ct).ConfigureAwait(false);
        return rows.Select(r => new StatementLineDto(owners[r.OwnerId], products[r.ProductId], r.OpeningL15, r.ReceiptL15, r.ShipmentL15,
                r.TransferL15, r.GainLossL15, r.AdjustmentL15, r.ClosingL15, r.ClosingMassKg))
            .OrderBy(r => r.OwnerCode).ThenBy(r => r.ProductCode).ToList();
    }

    private static string Guard(string sourceRef) =>
        string.IsNullOrWhiteSpace(sourceRef)
            ? throw new DomainException("VALIDATION", "실적 출처 참조(SourceRef)는 필수입니다(중복 전기 방지 키).")
            : sourceRef.Trim();
}
