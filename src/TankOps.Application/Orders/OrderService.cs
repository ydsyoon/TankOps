using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Common;
using TankOps.Domain.Inventory;
using TankOps.Domain.Orders;

namespace TankOps.Application.Orders;

public sealed record CreateOrderCommand(
    string OwnerCode,
    string ProductCode,
    OrderDirection Direction,
    TransportMode Mode,
    decimal PlannedQtyL15,
    DateOnly ValidFrom,
    DateOnly ValidTo,
    decimal? CustomsClearedQtyL15 = null,
    string? ErpOrderNo = null,
    string? Remarks = null);

public sealed record OrderAllocationDto(string TankCode, decimal AllocatedQtyL15);

public sealed record OrderDto(
    long Id,
    string OrderNo,
    string? ErpOrderNo,
    string OwnerCode,
    string OwnerName,
    string ProductCode,
    OrderDirection Direction,
    TransportMode Mode,
    decimal PlannedQtyL15,
    decimal CompletedQtyL15,
    decimal ReservedRemainingL15,
    OrderStatus Status,
    DateOnly ValidFrom,
    DateOnly ValidTo,
    string? StatusReason,
    IReadOnlyList<OrderAllocationDto> Allocations);

public sealed record OrderFilter(OrderStatus? Status = null, string? OwnerCode = null, DateOnly? From = null, DateOnly? To = null);

/// <summary>오더 유스케이스(FR-10~12). 업무 규칙 판단은 Domain 이, 트랜잭션·권한·조회는 여기서 한다.</summary>
public sealed class OrderService(IAppDbContext db, IClock clock, ICurrentUser user)
{
    public Task<string> CreateAsync(CreateOrderCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        EnsureRole(Roles.Operator, Roles.Admin);
        return CreateCoreAsync(cmd, submit: false, ct);
    }

    /// <summary>ERP 수신 오더(IF-01): 인증은 호출자(ErpInboundService)가 끝냈다. 생성 후 바로 승인 대기(Submitted).</summary>
    internal Task<string> CreateFromErpAsync(CreateOrderCommand cmd, CancellationToken ct = default) => CreateCoreAsync(cmd, submit: true, ct);

    private async Task<string> CreateCoreAsync(CreateOrderCommand cmd, bool submit, CancellationToken ct)
    {
        return await db.ExecuteInTransactionAsync(async token =>
        {
            var owner = await db.OwnerByCodeAsync(cmd.OwnerCode, token).ConfigureAwait(false);
            var product = await db.ProductByCodeAsync(cmd.ProductCode, token).ConfigureAwait(false);
            var seq = await db.NextOrderSequenceAsync(token).ConfigureAwait(false);
            var orderNo = $"ORD-{clock.BusinessDate:yyyyMMdd}-{seq:D5}";

            var order = Order.Create(
                orderNo, owner, product, cmd.Direction, cmd.Mode,
                StandardVolume.FromLiters(cmd.PlannedQtyL15), cmd.ValidFrom, cmd.ValidTo,
                cmd.CustomsClearedQtyL15 is { } c ? StandardVolume.FromLiters(c) : null,
                cmd.ErpOrderNo, cmd.Remarks);
            if (submit)
            {
                order.Submit();
            }

            db.Orders.Add(order);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return order.OrderNo;
        }, ct).ConfigureAwait(false);
    }

    public Task SubmitAsync(string orderNo, CancellationToken ct = default) =>
        MutateAsync(orderNo, [Roles.Operator, Roles.Admin], (order, _) =>
        {
            order.Submit();
            return Task.CompletedTask;
        }, ct);

    /// <summary>
    /// 승인(BR-01, BR-01b, BR-08). 출고 오더는 화주 재고 행을 갱신해 예약하므로
    /// 동시 승인 경합은 rowversion 충돌 → 재시도 → 가용재고 재검사로 해소된다.
    /// </summary>
    public Task ApproveAsync(string orderNo, CancellationToken ct = default) =>
        MutateAsync(orderNo, [Roles.Operator, Roles.Admin], async (order, token) =>
        {
            var product = await db.Products.SingleAsync(p => p.Id == order.ProductId, token).ConfigureAwait(false);
            var stock = await db.OwnerStockAsync(order.OwnerId, order.ProductId, token).ConfigureAwait(false);

            var reserveQty = order.Approve(product, stock.Available);
            if (reserveQty > StandardVolume.Zero)
            {
                stock.Reserve(reserveQty);
                db.Reservations.Add(Reservation.For(order, reserveQty));
            }
        }, ct);

    public Task RejectAsync(string orderNo, string reason, CancellationToken ct = default) =>
        MutateAsync(orderNo, [Roles.Operator, Roles.Admin], (order, _) =>
        {
            order.Reject(reason);
            return Task.CompletedTask;
        }, ct);

    /// <summary>취소(BR-09: 남은 예약 해제).</summary>
    public Task CancelAsync(string orderNo, string reason, CancellationToken ct = default) =>
        MutateAsync(orderNo, [Roles.Operator, Roles.Admin], async (order, token) =>
        {
            order.Cancel(reason);
            await ReleaseReservationsAsync(order, token).ConfigureAwait(false);
        }, ct);

    /// <summary>완료(BR-09: 남은 예약 해제).</summary>
    public Task CompleteAsync(string orderNo, CancellationToken ct = default) =>
        MutateAsync(orderNo, [Roles.Operator, Roles.Admin], async (order, token) =>
        {
            order.Complete();
            await ReleaseReservationsAsync(order, token).ConfigureAwait(false);
        }, ct);

    /// <summary>탱크 배정(BR-02, BR-03).</summary>
    public Task AllocateTankAsync(string orderNo, string tankCode, decimal qtyL15, CancellationToken ct = default) =>
        MutateAsync(orderNo, [Roles.Operator, Roles.Admin], async (order, token) =>
        {
            var tank = await db.TankByCodeAsync(tankCode, token).ConfigureAwait(false);
            StandardVolume current;
            if (order.Direction == OrderDirection.Shipment)
            {
                // 출고는 해당 화주의 탱크 재고 안에서만 배정한다.
                var mine = await db.InventoryBalances.AsNoTracking()
                    .SingleOrDefaultAsync(b => b.OwnerId == order.OwnerId && b.TankId == tank.Id, token).ConfigureAwait(false);
                current = mine?.Qty ?? StandardVolume.Zero;
            }
            else
            {
                current = await db.TankStockAsync(tank.Id, token).ConfigureAwait(false);
            }

            order.AllocateTank(tank, StandardVolume.FromLiters(qtyL15), current);
        }, ct);

    public async Task<IReadOnlyList<OrderDto>> SearchAsync(OrderFilter filter, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = db.Orders.AsNoTracking().AsQueryable();

        if (user.OwnerScopeId is { } scope)
        {
            query = query.Where(o => o.OwnerId == scope);
        }

        if (filter.Status is { } status)
        {
            query = query.Where(o => o.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(filter.OwnerCode))
        {
            var code = Lookups.NormalizeCode(filter.OwnerCode);
            query = query.Where(o => db.Owners.Any(w => w.Id == o.OwnerId && w.Code == code));
        }

        if (filter.From is { } from)
        {
            query = query.Where(o => o.ValidTo >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(o => o.ValidFrom <= to);
        }

        var orders = await query.OrderByDescending(o => o.Id).Take(500).ToListAsync(ct).ConfigureAwait(false);
        return await ToDtosAsync(orders, ct).ConfigureAwait(false);
    }

    public async Task<OrderDto> GetAsync(string orderNo, CancellationToken ct = default)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.OrderNo == orderNo, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("오더", orderNo);
        if (user.OwnerScopeId is { } scope && order.OwnerId != scope)
        {
            throw new NotFoundException("오더", orderNo);
        }

        return (await ToDtosAsync([order], ct).ConfigureAwait(false))[0];
    }

    private async Task<IReadOnlyList<OrderDto>> ToDtosAsync(List<Order> orders, CancellationToken ct)
    {
        var ownerIds = orders.Select(o => o.OwnerId).Distinct().ToList();
        var owners = await db.Owners.AsNoTracking().Where(o => ownerIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);
        var orderIds = orders.Select(o => o.Id).ToList();
        var reservations = await db.Reservations.AsNoTracking()
            .Where(r => orderIds.Contains(r.OrderId) && r.Status == ReservationStatus.Active)
            .ToListAsync(ct).ConfigureAwait(false);
        var reservedByOrder = reservations.GroupBy(r => r.OrderId).ToDictionary(g => g.Key, g => g.Sum(r => r.Remaining.Liters));

        return orders.Select(o => new OrderDto(
            o.Id, o.OrderNo, o.ErpOrderNo, owners[o.OwnerId].Code, owners[o.OwnerId].Name, products[o.ProductId],
            o.Direction, o.Mode, o.PlannedQty.Liters, o.CompletedQty.Liters, reservedByOrder.GetValueOrDefault(o.Id),
            o.Status, o.ValidFrom, o.ValidTo, o.StatusReason,
            o.Allocations.Select(a => new OrderAllocationDto(tanks[a.TankId], a.AllocatedQty.Liters)).ToList())).ToList();
    }

    private async Task ReleaseReservationsAsync(Order order, CancellationToken ct)
    {
        var active = await db.Reservations
            .Where(r => r.OrderId == order.Id && r.Status == ReservationStatus.Active)
            .ToListAsync(ct).ConfigureAwait(false);
        if (active.Count == 0)
        {
            return;
        }

        var stock = await db.OwnerStockAsync(order.OwnerId, order.ProductId, ct).ConfigureAwait(false);
        foreach (var reservation in active)
        {
            stock.ReleaseReservation(reservation.Release());
        }
    }

    private async Task MutateAsync(string orderNo, string[] roles, Func<Order, CancellationToken, Task> action, CancellationToken ct)
    {
        EnsureRole(roles);
        await db.ExecuteInTransactionAsync(async token =>
        {
            var order = await db.OrderByNoAsync(orderNo, token).ConfigureAwait(false);
            await action(order, token).ConfigureAwait(false);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    private void EnsureRole(params string[] roles)
    {
        if (!roles.Any(user.IsInRole))
        {
            throw new ForbiddenException("오더를 처리할 권한이 없습니다.");
        }
    }
}
