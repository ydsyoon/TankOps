using TankOps.Domain.Common;

namespace TankOps.Domain.Inventory;

/// <summary>화주 × 탱크 잔액. 원장의 합을 미리 계산한 값(ADR-0004).</summary>
public sealed class InventoryBalance
{
    public int OwnerId { get; private set; }
    public int TankId { get; private set; }
    public int ProductId { get; private set; }
    public StandardVolume Qty { get; private set; }
    public Mass MassKg { get; private set; }

    private InventoryBalance() { }

    public static InventoryBalance Open(int ownerId, int tankId, int productId) => new()
    {
        OwnerId = ownerId,
        TankId = tankId,
        ProductId = productId,
        Qty = StandardVolume.Zero,
        MassKg = Mass.Zero,
    };

    internal void Apply(StandardVolume qtyDelta, Mass massDelta)
    {
        var newQty = Qty + qtyDelta;
        if (newQty.IsNegative)
        {
            throw new DomainException("INVENTORY", $"탱크 잔액이 음수가 됩니다(화주 {OwnerId}, 탱크 {TankId}, 결과 {newQty}).");
        }

        Qty = newQty;
        MassKg += massDelta;
    }
}
