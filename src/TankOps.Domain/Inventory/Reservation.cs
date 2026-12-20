using TankOps.Domain.Common;
using TankOps.Domain.Orders;

namespace TankOps.Domain.Inventory;

public enum ReservationStatus
{
    Active = 0,
    Consumed = 1,
    Released = 2,
}

/// <summary>출고 오더 승인 시 만드는 재고 예약(BR-01b, BR-09).</summary>
public sealed class Reservation
{
    public long Id { get; private set; }
    public long OrderId { get; private set; }
    public int OwnerId { get; private set; }
    public int ProductId { get; private set; }
    public StandardVolume Qty { get; private set; }
    public StandardVolume ConsumedQty { get; private set; }
    public ReservationStatus Status { get; private set; }

    public StandardVolume Remaining => Status == ReservationStatus.Active ? Qty - ConsumedQty : StandardVolume.Zero;

    private Reservation() { }

    /// <summary>BR-09: 예약 수량은 오더 잔량을 넘을 수 없다.</summary>
    public static Reservation For(Order order, StandardVolume qty)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (order.Direction != OrderDirection.Shipment)
        {
            throw new DomainException("STATE", "예약은 출고 오더에만 만들 수 있습니다.");
        }

        if (qty <= StandardVolume.Zero || qty > order.RemainingQty)
        {
            throw new DomainException("BR-09", $"예약 수량 {qty}은(는) 0보다 크고 오더 잔량 {order.RemainingQty} 이하여야 합니다.");
        }

        return new Reservation
        {
            OrderId = order.Id,
            OwnerId = order.OwnerId,
            ProductId = order.ProductId,
            Qty = qty,
            ConsumedQty = StandardVolume.Zero,
            Status = ReservationStatus.Active,
        };
    }

    /// <summary>출고 실적만큼 예약을 소진하고 실제 소진량(잔량 한도)을 돌려준다.</summary>
    public StandardVolume Consume(StandardVolume shipped)
    {
        if (Status != ReservationStatus.Active)
        {
            return StandardVolume.Zero;
        }

        var consumed = StandardVolume.Min(shipped, Remaining);
        ConsumedQty += consumed;
        if (Remaining == StandardVolume.Zero)
        {
            Status = ReservationStatus.Consumed;
        }

        return consumed;
    }

    /// <summary>BR-09: 오더 취소·완료 시 남은 예약을 해제하고 해제량을 돌려준다.</summary>
    public StandardVolume Release()
    {
        var remaining = Remaining;
        if (Status == ReservationStatus.Active)
        {
            Status = remaining == StandardVolume.Zero ? ReservationStatus.Consumed : ReservationStatus.Released;
        }

        return remaining;
    }
}
