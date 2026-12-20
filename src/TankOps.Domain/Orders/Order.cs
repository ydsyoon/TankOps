using TankOps.Domain.Common;
using TankOps.Domain.MasterData;

namespace TankOps.Domain.Orders;

public enum OrderDirection
{
    Receipt = 1,
    Shipment = 2,
}

public enum TransportMode
{
    Vessel = 1,
    Pipeline = 2,
    Truck = 3,
}

public enum OrderStatus
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    InProgress = 3,
    OnHold = 4,
    Completed = 5,
    Settled = 6,
    Rejected = 8,
    Cancelled = 9,
}

/// <summary>
/// 입고/출고 오더. 상태 전이(설계서 §5.3)와 BR-01(가용재고), BR-02/03(탱크 배정), BR-08(보세), BR-09(예약 해제),
/// BR-10(유효기간)을 책임진다. 재고 수량 자체는 <see cref="Inventory.OwnerStock"/> 이 관리한다.
/// </summary>
public sealed class Order
{
    private readonly List<OrderTank> _allocations = [];

    public long Id { get; private set; }
    public string OrderNo { get; private set; } = null!;
    public string? ErpOrderNo { get; private set; }
    public int OwnerId { get; private set; }
    public int ProductId { get; private set; }
    public OrderDirection Direction { get; private set; }
    public TransportMode Mode { get; private set; }
    public StandardVolume PlannedQty { get; private set; }
    public StandardVolume CompletedQty { get; private set; }
    public OrderStatus Status { get; private set; }
    public DateOnly ValidFrom { get; private set; }
    public DateOnly ValidTo { get; private set; }

    /// <summary>보세 제품의 통관 완료 수량(BR-08). 비보세 제품이면 null.</summary>
    public StandardVolume? CustomsClearedQty { get; private set; }

    public string? Remarks { get; private set; }
    public string? StatusReason { get; private set; }

    public IReadOnlyList<OrderTank> Allocations => _allocations;

    public StandardVolume RemainingQty =>
        CompletedQty >= PlannedQty ? StandardVolume.Zero : PlannedQty - CompletedQty;

    private Order() { }

    public static Order Create(
        string orderNo,
        Owner owner,
        Product product,
        OrderDirection direction,
        TransportMode mode,
        StandardVolume plannedQty,
        DateOnly validFrom,
        DateOnly validTo,
        StandardVolume? customsClearedQty = null,
        string? erpOrderNo = null,
        string? remarks = null)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(product);

        if (!owner.IsActive)
        {
            throw new DomainException("VALIDATION", $"비활성 화주({owner.Code})는 오더를 등록할 수 없습니다.");
        }

        if (!product.IsActive)
        {
            throw new DomainException("VALIDATION", $"사용 중지된 제품({product.Code})입니다.");
        }

        if (plannedQty <= StandardVolume.Zero)
        {
            throw new DomainException("VALIDATION", "계획 수량은 0보다 커야 합니다.");
        }

        if (validTo < validFrom)
        {
            throw new DomainException("VALIDATION", "유효기간 종료일이 시작일보다 빠릅니다.");
        }

        if (customsClearedQty is { IsNegative: true })
        {
            throw new DomainException("VALIDATION", "통관 수량은 음수일 수 없습니다.");
        }

        return new Order
        {
            OrderNo = Guard.NotBlank(orderNo, "오더번호", 30),
            ErpOrderNo = string.IsNullOrWhiteSpace(erpOrderNo) ? null : erpOrderNo.Trim(),
            OwnerId = owner.Id,
            ProductId = product.Id,
            Direction = direction,
            Mode = mode,
            PlannedQty = plannedQty,
            CompletedQty = StandardVolume.Zero,
            Status = OrderStatus.Draft,
            ValidFrom = validFrom,
            ValidTo = validTo,
            CustomsClearedQty = product.IsBonded ? customsClearedQty ?? StandardVolume.Zero : null,
            Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(),
        };
    }

    public void Submit()
    {
        EnsureStatus(OrderStatus.Draft);
        Status = OrderStatus.Submitted;
    }

    /// <summary>
    /// 승인. 출고 오더는 BR-01(가용재고)·BR-08(보세 통관 수량)을 검사하고 예약할 수량을 돌려준다.
    /// 실제 예약 차감은 호출자가 같은 트랜잭션에서 <see cref="Inventory.OwnerStock.Reserve"/> 로 한다.
    /// </summary>
    public StandardVolume Approve(Product product, StandardVolume availableStock)
    {
        ArgumentNullException.ThrowIfNull(product);
        EnsureStatus(OrderStatus.Submitted);

        if (product.Id != ProductId)
        {
            throw new DomainException("STATE", "오더 제품과 다른 제품 정보로 승인할 수 없습니다.");
        }

        if (Direction == OrderDirection.Shipment)
        {
            if (PlannedQty > availableStock)
            {
                throw new DomainException(
                    "BR-01",
                    $"가용재고 부족: 요청 {PlannedQty}, 가용 {availableStock}, 부족 {PlannedQty - availableStock}.");
            }

            if (product.IsBonded)
            {
                var cleared = CustomsClearedQty ?? StandardVolume.Zero;
                if (PlannedQty > cleared)
                {
                    throw new DomainException(
                        "BR-08",
                        $"보세 재고 반출 한도 초과: 요청 {PlannedQty}, 통관 완료 {cleared}.");
                }
            }
        }

        Status = OrderStatus.Approved;
        StatusReason = null;
        return Direction == OrderDirection.Shipment ? PlannedQty : StandardVolume.Zero;
    }

    public void Reject(string reason)
    {
        EnsureStatus(OrderStatus.Submitted);
        StatusReason = Guard.NotBlank(reason, "반려 사유", 200);
        Status = OrderStatus.Rejected;
    }

    /// <summary>취소. 승인 이후 작업 전까지만 가능하며, 호출자는 남은 예약을 해제해야 한다(BR-09).</summary>
    public void Cancel(string reason)
    {
        if (Status is not (OrderStatus.Draft or OrderStatus.Submitted or OrderStatus.Approved))
        {
            throw new DomainException("STATE", $"{Status} 상태의 오더는 취소할 수 없습니다.");
        }

        StatusReason = Guard.NotBlank(reason, "취소 사유", 200);
        Status = OrderStatus.Cancelled;
    }

    /// <summary>BR-10: 유효기간 안에서만 신규 작업을 시작할 수 있다.</summary>
    public void EnsureCanStartWork(DateOnly businessDate)
    {
        if (Status is not (OrderStatus.Approved or OrderStatus.InProgress))
        {
            throw new DomainException("STATE", $"{Status} 상태의 오더로는 작업을 시작할 수 없습니다.");
        }

        if (businessDate < ValidFrom || businessDate > ValidTo)
        {
            throw new DomainException("BR-10", $"오더 유효기간({ValidFrom:yyyy-MM-dd}~{ValidTo:yyyy-MM-dd})이 아닙니다.");
        }
    }

    /// <summary>작업 실적 반영. 첫 실적에서 InProgress 로 바뀐다.</summary>
    public void RecordProgress(StandardVolume qty)
    {
        if (Status is not (OrderStatus.Approved or OrderStatus.InProgress))
        {
            throw new DomainException("STATE", $"{Status} 상태의 오더에는 실적을 반영할 수 없습니다.");
        }

        if (qty <= StandardVolume.Zero)
        {
            throw new DomainException("VALIDATION", "실적 수량은 0보다 커야 합니다.");
        }

        CompletedQty += qty;
        Status = OrderStatus.InProgress;
    }

    /// <summary>완료. 호출자는 남은 예약을 해제해야 한다(BR-09).</summary>
    public void Complete()
    {
        if (Status is not (OrderStatus.Approved or OrderStatus.InProgress))
        {
            throw new DomainException("STATE", $"{Status} 상태의 오더는 완료할 수 없습니다.");
        }

        Status = OrderStatus.Completed;
    }

    public void Hold(string reason)
    {
        EnsureStatus(OrderStatus.InProgress);
        StatusReason = Guard.NotBlank(reason, "보류 사유", 200);
        Status = OrderStatus.OnHold;
    }

    public void Resume()
    {
        EnsureStatus(OrderStatus.OnHold);
        StatusReason = null;
        Status = OrderStatus.InProgress;
    }

    /// <summary>
    /// 탱크 배정. BR-02(혼유 금지)는 모든 오더, BR-03(안전 상한)은 입고 오더에 적용한다.
    /// 배정 합계는 계획 수량을 넘을 수 없다.
    /// </summary>
    public void AllocateTank(Tank tank, StandardVolume qty, StandardVolume currentTankStock)
    {
        ArgumentNullException.ThrowIfNull(tank);

        if (Status is not (OrderStatus.Draft or OrderStatus.Submitted or OrderStatus.Approved))
        {
            throw new DomainException("STATE", $"{Status} 상태의 오더에는 탱크를 배정할 수 없습니다.");
        }

        if (qty <= StandardVolume.Zero)
        {
            throw new DomainException("VALIDATION", "배정 수량은 0보다 커야 합니다.");
        }

        tank.EnsureCanStore(ProductId, currentTankStock);

        var existing = _allocations.Find(a => a.TankId == tank.Id);
        var otherAllocated = _allocations
            .Where(a => a.TankId != tank.Id)
            .Aggregate(StandardVolume.Zero, (sum, a) => sum + a.AllocatedQty);

        if (otherAllocated + qty > PlannedQty)
        {
            throw new DomainException("VALIDATION", $"탱크 배정 합계가 계획 수량 {PlannedQty}을(를) 넘습니다.");
        }

        if (Direction == OrderDirection.Receipt)
        {
            tank.EnsureCanReceive(currentTankStock, qty);
        }
        else if (qty > currentTankStock)
        {
            throw new DomainException("VALIDATION", $"탱크 {tank.Code} 재고({currentTankStock})보다 많이 배정할 수 없습니다.");
        }

        if (existing is null)
        {
            _allocations.Add(new OrderTank(tank.Id, qty));
        }
        else
        {
            existing.ChangeQty(qty);
        }
    }

    private void EnsureStatus(OrderStatus expected)
    {
        if (Status != expected)
        {
            throw new DomainException("STATE", $"{expected} 상태에서만 가능한 작업입니다(현재 {Status}).");
        }
    }
}

/// <summary>오더-탱크 배정.</summary>
public sealed class OrderTank
{
    public int TankId { get; private set; }
    public StandardVolume AllocatedQty { get; private set; }

    private OrderTank() { }

    internal OrderTank(int tankId, StandardVolume qty)
    {
        TankId = tankId;
        AllocatedQty = qty;
    }

    internal void ChangeQty(StandardVolume qty) => AllocatedQty = qty;
}
