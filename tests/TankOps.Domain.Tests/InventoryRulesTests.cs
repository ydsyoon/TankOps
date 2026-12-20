using TankOps.Domain.Common;
using TankOps.Domain.Inventory;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

public class InventoryRulesTests
{
    private const int OwnerId = 1, TankId = 2, ProductId = 3;

    private static LedgerEntry Entry(LedgerTxnType type, decimal qty, decimal mass, string key, DateOnly? date = null) =>
        LedgerEntry.Post(type, OwnerId, TankId, ProductId, L(qty), Kg(mass), date ?? Today, "TEST", 1, key, "op1", Now);

    private static (OwnerStock Stock, InventoryBalance Balance) Stocked(decimal qty)
    {
        var stock = OwnerStock.Open(OwnerId, ProductId);
        var balance = InventoryBalance.Open(OwnerId, TankId, ProductId);
        InventoryPosting.Apply(Entry(LedgerTxnType.Receipt, qty, qty * 0.8m, "R0"), stock, balance, null);
        return (stock, balance);
    }

    [Fact]
    public void BR01_가용재고는_장부에서_예약을_뺀_값()
    {
        var (stock, _) = Stocked(100_000);

        stock.Reserve(L(30_000));

        stock.Available.ShouldBe(L(70_000));
        Should.Throw<DomainException>(() => stock.Reserve(L(70_001))).Code.ShouldBe("BR-01");
    }

    [Fact]
    public void BR01_예약분_출고는_예약을_소진하고_장부를_줄인다()
    {
        var (stock, balance) = Stocked(100_000);
        stock.Reserve(L(30_000));

        InventoryPosting.Apply(Entry(LedgerTxnType.Shipment, -30_000, -24_000, "S1"), stock, balance, null, L(30_000));

        stock.BookQty.ShouldBe(L(70_000));
        stock.ReservedQty.ShouldBe(StandardVolume.Zero);
        stock.Available.ShouldBe(L(70_000));
        balance.Qty.ShouldBe(L(70_000));
        balance.MassKg.ShouldBe(Kg(56_000));
    }

    [Fact]
    public void BR01_예약을_넘는_출고분은_남의_예약을_침범할_수_없다()
    {
        var (stock, balance) = Stocked(100_000);
        stock.Reserve(L(100_000)); // 두 오더가 전량 예약했다고 가정

        // 30,000 예약 소진 + 500 초과 출고 → 가용 0 이라 거절
        var ex = Should.Throw<DomainException>(() =>
            InventoryPosting.Apply(Entry(LedgerTxnType.Shipment, -30_500, -24_400, "S1"), stock, balance, null, L(30_000)));

        ex.Code.ShouldBe("BR-01");
        stock.BookQty.ShouldBe(L(100_000));
    }

    [Fact]
    public void 탱크잔액은_음수가_될_수_없다()
    {
        var stock = OwnerStock.Open(OwnerId, ProductId);
        var balance = InventoryBalance.Open(OwnerId, TankId, ProductId);

        Should.Throw<DomainException>(() =>
            InventoryPosting.Apply(Entry(LedgerTxnType.Shipment, -1, 0, "S1"), stock, balance, null));
    }

    [Fact]
    public void BR07_마감된_일자에는_전기할_수_없다()
    {
        var (stock, balance) = Stocked(100_000);
        var entry = Entry(LedgerTxnType.Shipment, -1_000, -800, "S1", Today);

        var ex = Should.Throw<DomainException>(() => InventoryPosting.Apply(entry, stock, balance, lastClosedDate: Today));

        ex.Code.ShouldBe("BR-07");
    }

    [Fact]
    public void BR07_정정은_반대부호_역분개로_만들어진다()
    {
        var original = Entry(LedgerTxnType.Receipt, 10_000, 8_000, "R1");

        var reversal = LedgerEntry.Reverse(original, Today.AddDays(1), "op1", "sv1", "계측 오입력", Now);

        reversal.TxnType.ShouldBe(LedgerTxnType.Reversal);
        reversal.Qty.ShouldBe(L(-10_000));
        reversal.MassKg.ShouldBe(Kg(-8_000));
        reversal.ReversalOfEntryId.ShouldBe(original.Id);
        Should.Throw<DomainException>(() => LedgerEntry.Reverse(reversal, Today, "op1", "sv1", "x", Now)).Code.ShouldBe("BR-07");
    }

    [Fact]
    public void BR16_정정과_재고조정은_요청자와_승인자가_달라야_한다()
    {
        var original = Entry(LedgerTxnType.Receipt, 10_000, 8_000, "R1");

        Should.Throw<DomainException>(() => LedgerEntry.Reverse(original, Today, "op1", "OP1", "사유", Now)).Code.ShouldBe("BR-16");
        Should.Throw<DomainException>(() => LedgerEntry.Post(LedgerTxnType.Adjustment, OwnerId, TankId, ProductId,
            L(-10), Kg(-8), Today, "ADJ", 1, "A1", "op1", Now, memo: "누유", approvedBy: null)).Code.ShouldBe("BR-16");
    }

    [Fact]
    public void 원장_거래유형별_부호를_검사한다()
    {
        Should.Throw<DomainException>(() => Entry(LedgerTxnType.Receipt, -10, -8, "X"));
        Should.Throw<DomainException>(() => Entry(LedgerTxnType.Shipment, 10, 8, "X"));
        Should.Throw<DomainException>(() => Entry(LedgerTxnType.GainLoss, 10, -8, "X"));
        Entry(LedgerTxnType.GainLoss, -10, -8, "X").Qty.ShouldBe(L(-10));
    }

    [Fact]
    public void BR06_원장_수량은_정수리터만_허용한다()
    {
        Should.Throw<DomainException>(() => StandardVolume.FromLiters(10.5m)).Code.ShouldBe("BR-06");
        Should.Throw<DomainException>(() => Mass.FromKilograms(0.1m)).Code.ShouldBe("BR-06");
    }

    [Fact]
    public void BR06_반올림정책_수량은_사사오입_금액은_절사()
    {
        RoundingPolicy.Quantity(10.5m).ShouldBe(11m);
        RoundingPolicy.Quantity(-10.5m).ShouldBe(-11m);
        RoundingPolicy.Temperature(8.45m).ShouldBe(8.5m);
        RoundingPolicy.Density(834.25m).ShouldBe(834.3m);
        RoundingPolicy.Money(12_345.99m).ShouldBe(12_345m);
        RoundingPolicy.Money(-12_345.99m).ShouldBe(-12_345m);
    }

    [Fact]
    public void BR07_마감은_순서대로만_가능하다()
    {
        Should.Throw<DomainException>(() => Closing.DailyClose.Start(Today.AddDays(2), Today)).Code.ShouldBe("BR-07");
        var close = Closing.DailyClose.Start(Today.AddDays(1), Today);
        close.Close("sv1", Now);
        close.Status.ShouldBe(Closing.DailyCloseStatus.Closed);
    }
}
