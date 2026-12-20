using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Gauging;
using TankOps.Application.Integration;
using TankOps.Application.Inventory;
using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.Orders;
using TankOps.Domain.Vessels;

namespace TankOps.Application.Vessels;

public sealed record ScheduleCallCommand(string VesselName, string Berth, DateTimeOffset Eta, DateTimeOffset Etd);

public sealed record VesselCallDto(int Id, string CallNo, string VesselName, string Berth, DateTimeOffset Eta, DateTimeOffset Etd, VesselCallStatus Status, IReadOnlyList<VesselOpDto> Operations);

public sealed record VesselOpTankDto(string TankCode, decimal BeforeL15, decimal? AfterL15, DateTimeOffset BeforeAt);

public sealed record VesselOpDto(long Id, string OrderNo, string OwnerCode, string ProductCode, OrderDirection Direction, decimal DocumentQtyL15, VesselOpStatus Status, decimal? MeasuredL15, decimal? DiffPct, bool ClaimFlag, IReadOnlyList<VesselOpTankDto> Tanks);

/// <summary>
/// 선박 입출하(FR-40~42): 입항 일정 → 작업 열기(오더·B/L 수량) → 탱크별 작업 전·후 계측(ATG 또는 수기) → 확정(BR-19) → 원장 전기·ERP 실적.
/// </summary>
public sealed class VesselService(IAppDbContext db, IClock clock, ICurrentUser user, OperationsOptions options, GaugingService gauging, InventoryService inventory, OutboxWriter outbox)
{
    private static readonly string[] OpRoles = [Roles.Operator, Roles.Admin];

    public async Task<string> ScheduleAsync(ScheduleCallCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        user.EnsureRole("선박 일정 등록 권한이 없습니다.", OpRoles);
        return await db.ExecuteInTransactionAsync(async token =>
        {
            var berth = cmd.Berth.Trim().ToUpperInvariant();
            var sameBerth = await db.VesselCalls.AsNoTracking().Where(c => c.Berth == berth && c.Status != VesselCallStatus.Cancelled).ToListAsync(token).ConfigureAwait(false);
            var seq = await db.NextSequenceAsync(SequenceName.VesselCallNo, token).ConfigureAwait(false);
            var call = VesselCall.Schedule($"VC-{cmd.Eta:yyyyMM}-{seq:D3}", cmd.VesselName, berth, cmd.Eta, cmd.Etd, sameBerth);
            db.VesselCalls.Add(call);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return call.CallNo;
        }, ct).ConfigureAwait(false);
    }

    public Task BerthAsync(string callNo, CancellationToken ct = default) => MutateCallAsync(callNo, c => c.MarkBerthed(), ct);

    public Task CancelAsync(string callNo, CancellationToken ct = default) => MutateCallAsync(callNo, c => c.Cancel(), ct);

    public async Task CompleteAsync(string callNo, CancellationToken ct = default)
    {
        user.EnsureRole("선박 작업 권한이 없습니다.", OpRoles);
        var call = await db.VesselCalls.SingleOrDefaultAsync(c => c.CallNo == callNo, ct).ConfigureAwait(false) ?? throw new NotFoundException("입항", callNo);
        if (await db.VesselOperations.AnyAsync(o => o.VesselCallId == call.Id && o.Status == VesselOpStatus.Open, ct).ConfigureAwait(false))
        {
            throw new DomainException("STATE", "확정되지 않은 작업이 있습니다.");
        }

        call.Complete();
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>작업 열기: 승인된 선박 오더와 서류(B/L) 수량.</summary>
    public async Task<long> OpenOperationAsync(string callNo, string orderNo, decimal documentQtyL15, CancellationToken ct = default)
    {
        user.EnsureRole("선박 작업 권한이 없습니다.", OpRoles);
        var call = await db.VesselCalls.SingleOrDefaultAsync(c => c.CallNo == callNo, ct).ConfigureAwait(false) ?? throw new NotFoundException("입항", callNo);
        var order = await db.OrderByNoAsync(orderNo, ct).ConfigureAwait(false);
        var op = VesselOperation.Open(call, order, StandardVolume.FromLiters(RoundingPolicy.Quantity(documentQtyL15)));
        db.VesselOperations.Add(op);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return op.Id;
    }

    /// <summary>작업 전/후 계측. 수기 값이 없으면 ATG 최신값(BR-18)으로 계측한다.</summary>
    public async Task RecordGaugeAsync(long operationId, string tankCode, bool after, ManualGaugeCommand? manual, CancellationToken ct = default)
    {
        user.EnsureRole("선박 작업 권한이 없습니다.", OpRoles);
        await db.ExecuteInTransactionAsync(async token =>
        {
            var op = await db.VesselOperations.SingleOrDefaultAsync(o => o.Id == operationId, token).ConfigureAwait(false)
                ?? throw new NotFoundException("선박 작업", operationId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var order = await db.Orders.SingleAsync(o => o.Id == op.OrderId, token).ConfigureAwait(false);
            var tank = await db.TankByCodeAsync(tankCode, token).ConfigureAwait(false);
            if (order.Allocations.All(a => a.TankId != tank.Id))
            {
                throw new DomainException("BR-02", $"탱크 {tank.Code}는 오더 {order.OrderNo}에 배정되지 않았습니다.");
            }

            var purpose = after ? GaugePurpose.VesselAfter : GaugePurpose.VesselBefore;
            var g = manual is null
                ? await gauging.CaptureCoreAsync(tank.Code, purpose, clock.BusinessDate, token).ConfigureAwait(false)
                : await gauging.ManualCoreAsync(manual with { TankCode = tank.Code, Purpose = purpose }, token).ConfigureAwait(false);
            db.TankGaugings.Add(g);
            await db.SaveChangesAsync(token).ConfigureAwait(false);

            if (!after)
            {
                var tankEntity = await db.Tanks.SingleAsync(t => t.Id == tank.Id, token).ConfigureAwait(false);
                tankEntity.StartOperation(order.Direction == OrderDirection.Receipt ? Domain.MasterData.TankOperationKind.Receipt : Domain.MasterData.TankOperationKind.Shipment, clock.Now);
                op.RecordBefore(tank.Id, g);
            }
            else
            {
                op.RecordAfter(tank.Id, g);
            }

            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>확정(BR-19): 탱크별 실측 수량으로 원장 전기, 서류 대비 차이·클레임 표시, ERP 실적 Outbox.</summary>
    public async Task<VesselOpDto> FinalizeAsync(long operationId, CancellationToken ct = default)
    {
        user.EnsureRole("선박 작업 권한이 없습니다.", OpRoles);
        await db.ExecuteInTransactionAsync(async token =>
        {
            var op = await db.VesselOperations.SingleOrDefaultAsync(o => o.Id == operationId, token).ConfigureAwait(false)
                ?? throw new NotFoundException("선박 작업", operationId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var order = await db.Orders.SingleAsync(o => o.Id == op.OrderId, token).ConfigureAwait(false);
            var call = await db.VesselCalls.AsNoTracking().SingleAsync(c => c.Id == op.VesselCallId, token).ConfigureAwait(false);
            var perTank = op.Finalize(options.VesselClaimTolerancePct, user.UserName, clock.Now);

            foreach (var (tankId, qty, mass) in perTank)
            {
                var key = $"VSL:{op.Id}:{tankId}";
                if (await db.LedgerEntries.AnyAsync(e => e.IdempotencyKey == key, token).ConfigureAwait(false))
                {
                    continue;
                }

                var tank = await db.Tanks.SingleAsync(t => t.Id == tankId, token).ConfigureAwait(false);
                await inventory.PostWorkAsync(order, tank, qty, mass, key, $"{call.CallNo} {call.VesselName}", token).ConfigureAwait(false);
                tank.CompleteOperation(clock.Now, options.SettlingTime);
            }

            var owner = await db.Owners.AsNoTracking().SingleAsync(o => o.Id == order.OwnerId, token).ConfigureAwait(false);
            var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == order.ProductId, token).ConfigureAwait(false);
            var tankCodes = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, token).ConfigureAwait(false);
            outbox.Add(order.Direction == OrderDirection.Receipt ? ErpMessageTypes.Receipt : ErpMessageTypes.Shipment, $"VSL-{op.Id}",
                new ShipmentMessage($"VSL-{op.Id}", order.OrderNo, order.ErpOrderNo, clock.BusinessDate, owner.Code, product.Code,
                    string.Join(",", perTank.Select(p => tankCodes[p.TankId])), call.VesselName, "VESSEL", null, null, null, null,
                    op.MeasuredQty!.Value.Liters, op.MeasuredMass!.Value.Kilograms, null, op.DocumentQty.Liters, clock.Now));

            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);

        var calls = await ListAsync(ct).ConfigureAwait(false);
        return calls.SelectMany(c => c.Operations).Single(o => o.Id == operationId);
    }

    public async Task<IReadOnlyList<VesselCallDto>> ListAsync(CancellationToken ct = default)
    {
        var calls = await db.VesselCalls.AsNoTracking().OrderByDescending(c => c.Eta).Take(100).ToListAsync(ct).ConfigureAwait(false);
        var callIds = calls.Select(c => c.Id).ToList();
        var ops = await db.VesselOperations.AsNoTracking().Where(o => callIds.Contains(o.VesselCallId)).ToListAsync(ct).ConfigureAwait(false);
        var orderIds = ops.Select(o => o.OrderId).ToList();
        var orders = await db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct).ConfigureAwait(false);
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);

        return calls.Select(c => new VesselCallDto(c.Id, c.CallNo, c.VesselName, c.Berth, c.Eta, c.Etd, c.Status,
            ops.Where(o => o.VesselCallId == c.Id).Select(o =>
            {
                var order = orders[o.OrderId];
                return new VesselOpDto(o.Id, order.OrderNo, owners[order.OwnerId], products[order.ProductId], o.Direction, o.DocumentQty.Liters, o.Status,
                    o.MeasuredQty?.Liters, o.DiffPct, o.ClaimFlag,
                    o.Tanks.Select(t => new VesselOpTankDto(tanks[t.TankId], t.BeforeGsv.Liters, t.AfterGsv?.Liters, t.BeforeMeasuredAt)).ToList());
            }).ToList())).ToList();
    }

    private async Task MutateCallAsync(string callNo, Action<VesselCall> action, CancellationToken ct)
    {
        user.EnsureRole("선박 일정 권한이 없습니다.", OpRoles);
        var call = await db.VesselCalls.SingleOrDefaultAsync(c => c.CallNo == callNo, ct).ConfigureAwait(false) ?? throw new NotFoundException("입항", callNo);
        action(call);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
