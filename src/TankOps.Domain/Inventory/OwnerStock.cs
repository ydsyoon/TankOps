using TankOps.Domain.Common;

namespace TankOps.Domain.Inventory;

/// <summary>
/// 화주 × 제품 재고 요약(장부·예약·보류). 가용재고 계산(BR-01)과 동시 승인 경합 제어 지점이다.
/// DB 에서는 rowversion 으로 낙관적 동시성 제어를 한다(ADR-0004, BR-01b).
/// </summary>
public sealed class OwnerStock
{
    public int OwnerId { get; private set; }
    public int ProductId { get; private set; }
    public StandardVolume BookQty { get; private set; }
    public Mass BookMass { get; private set; }
    public StandardVolume ReservedQty { get; private set; }
    public StandardVolume HeldQty { get; private set; }

    /// <summary>BR-01 가용재고 = 장부재고 − 미소진 예약 − 보류수량.</summary>
    public StandardVolume Available => BookQty - ReservedQty - HeldQty;

    private OwnerStock() { }

    public static OwnerStock Open(int ownerId, int productId) => new()
    {
        OwnerId = ownerId,
        ProductId = productId,
        BookQty = StandardVolume.Zero,
        BookMass = Mass.Zero,
        ReservedQty = StandardVolume.Zero,
        HeldQty = StandardVolume.Zero,
    };

    /// <summary>BR-01: 가용재고를 넘는 예약은 거절한다.</summary>
    public void Reserve(StandardVolume qty)
    {
        if (qty <= StandardVolume.Zero)
        {
            throw new DomainException("VALIDATION", "예약 수량은 0보다 커야 합니다.");
        }

        if (qty > Available)
        {
            throw new DomainException("BR-01", $"가용재고 부족: 요청 {qty}, 가용 {Available}.");
        }

        ReservedQty += qty;
    }

    public void ReleaseReservation(StandardVolume qty)
    {
        if (qty > ReservedQty || qty.IsNegative)
        {
            throw new DomainException("BR-09", $"해제 수량 {qty}이(가) 예약 합계 {ReservedQty}와 맞지 않습니다.");
        }

        ReservedQty -= qty;
    }

    /// <summary>
    /// 원장 전기 반영. 출고(음수)일 때 예약에서 소진한 수량을 함께 받아 예약을 줄인다.
    /// 예약을 넘는 출고분은 가용재고 안에서만 허용한다(BR-01).
    /// </summary>
    internal void Apply(StandardVolume qtyDelta, Mass massDelta, StandardVolume consumedReservation)
    {
        if (consumedReservation > ReservedQty || consumedReservation.IsNegative)
        {
            throw new DomainException("BR-09", "소진할 예약 수량이 예약 합계를 넘습니다.");
        }

        if (qtyDelta.IsNegative)
        {
            var outgoing = -qtyDelta;
            var unreserved = outgoing > consumedReservation ? outgoing - consumedReservation : StandardVolume.Zero;
            if (unreserved > Available)
            {
                throw new DomainException("BR-01", $"예약 없이 출고할 수 있는 가용재고가 부족합니다: 필요 {unreserved}, 가용 {Available}.");
            }
        }

        var newBook = BookQty + qtyDelta;
        if (newBook.IsNegative)
        {
            throw new DomainException("INVENTORY", $"화주 장부재고가 음수가 됩니다({newBook}).");
        }

        ReservedQty -= consumedReservation;
        BookQty = newBook;
        BookMass += massDelta;
    }
}
