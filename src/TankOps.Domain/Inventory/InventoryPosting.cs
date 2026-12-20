using TankOps.Domain.Closing;
using TankOps.Domain.Common;

namespace TankOps.Domain.Inventory;

/// <summary>
/// 원장 한 줄을 화주 재고(OwnerStock)와 탱크 잔액(InventoryBalance)에 반영한다.
/// 호출자는 원장 INSERT 와 이 반영을 같은 트랜잭션으로 커밋한다(ADR-0004).
/// </summary>
public static class InventoryPosting
{
    public static void Apply(
        LedgerEntry entry,
        OwnerStock ownerStock,
        InventoryBalance balance,
        DateOnly? lastClosedDate,
        StandardVolume consumedReservation = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(ownerStock);
        ArgumentNullException.ThrowIfNull(balance);

        BusinessDayGuard.EnsureOpen(entry.BusinessDate, lastClosedDate);

        if (ownerStock.OwnerId != entry.OwnerId || ownerStock.ProductId != entry.ProductId)
        {
            throw new DomainException("STATE", "원장과 화주 재고의 화주·제품이 다릅니다.");
        }

        if (balance.OwnerId != entry.OwnerId || balance.TankId != entry.TankId || balance.ProductId != entry.ProductId)
        {
            throw new DomainException("STATE", "원장과 탱크 잔액의 화주·탱크·제품이 다릅니다.");
        }

        if (!entry.Qty.IsNegative && consumedReservation != StandardVolume.Zero)
        {
            throw new DomainException("STATE", "입고 거래는 예약을 소진할 수 없습니다.");
        }

        ownerStock.Apply(entry.Qty, entry.MassKg, consumedReservation);
        balance.Apply(entry.Qty, entry.MassKg);
    }
}
