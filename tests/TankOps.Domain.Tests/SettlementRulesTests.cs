using TankOps.Domain.Common;
using TankOps.Domain.Integration;
using TankOps.Domain.Settlements;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

public class SettlementRulesTests
{
    [Fact]
    public void BR20_보관료는_일별_마감잔액_kL에_월단가를_곱하고_월일수로_나눈다()
    {
        // 12월(31일), 매일 1,000,000 L(=1,000 kL), 단가 3,100원/kL·월 → 31,000 kL·일 × 3,100 ÷ 31 = 3,100,000원
        var (storage, topUp, klDays) = FeeCalculator.StorageFee(2026, 12, Enumerable.Repeat(L(1_000_000), 31), 3_100m, 0m);

        klDays.ShouldBe(31_000m);
        storage.ShouldBe(3_100_000m);
        topUp.ShouldBe(0m);
    }

    [Fact]
    public void BR20_월_보관료가_최소보관료보다_작으면_차액을_최소보관료_라인으로_보탠다()
    {
        var (storage, topUp, _) = FeeCalculator.StorageFee(2026, 2, [L(100_000), L(100_000)], 3_000m, 500_000m);

        // 200 kL·일 × 3,000 ÷ 28 = 21,428.57 → 21,428
        storage.ShouldBe(21_428m);
        topUp.ShouldBe(478_572m);
    }

    [Fact]
    public void BR21_라인금액과_부가세는_원미만_절사한다()
    {
        FeeCalculator.HandlingFee(L(30_289), 1_250m).ShouldBe(37_861m); // 30.289 kL × 1,250 = 37,861.25
        FeeCalculator.Vat(37_861m).ShouldBe(3_786m);
    }

    [Fact]
    public void BR21_합계는_절사된_라인의_합이다()
    {
        var s = Settlement.Draft("ST-1", 1, 2026, 12, "ac1", Now);
        s.ReplaceLines([(FeeType.Storage, "보관료", 1m, 1m, 1_005m), (FeeType.HandlingTruck, "작업료", 1m, 1m, 1_009m)]);

        s.SupplyAmount.ShouldBe(2_014m);
        s.VatAmount.ShouldBe(201m);
        s.TotalAmount.ShouldBe(2_215m);
        Should.Throw<DomainException>(() => s.ReplaceLines([(FeeType.Storage, "보관료", 1m, 1m, 10.5m)])).Code.ShouldBe("BR-21");
    }

    [Fact]
    public void BR22_확정된_정산서는_수정할_수_없다()
    {
        var s = Settlement.Draft("ST-1", 1, 2026, 12, "ac1", Now);
        s.ReplaceLines([(FeeType.Storage, "보관료", 1m, 1m, 1_000m)]);
        s.Confirm("ac1", Now);

        Should.Throw<DomainException>(() => s.ReplaceLines([(FeeType.Storage, "보관료", 1m, 1m, 2_000m)])).Code.ShouldBe("BR-22");
    }

    [Fact]
    public void BR22_정정정산서는_원정산서_라인을_음수로_되돌리고_새_라인을_더한다()
    {
        var original = Settlement.Draft("ST-1", 1, 2026, 12, "ac1", Now);
        original.ReplaceLines([(FeeType.Storage, "보관료", 1m, 1m, 1_000m)]);
        original.Confirm("ac1", Now);

        var correction = Settlement.Correction("ST-2", original, "ac1", Now);
        correction.ReplaceLines([(FeeType.Storage, "보관료(정정)", 1m, 1m, 1_200m)]);

        correction.Lines.Select(l => l.Amount).ShouldBe([-1_000m, 1_200m]);
        correction.SupplyAmount.ShouldBe(200m);
        correction.CorrectsSettlementId.ShouldBe(original.Id);
    }

    [Fact]
    public void BR22_확정되지_않은_정산서는_정정대상이_아니다()
    {
        var draft = Settlement.Draft("ST-1", 1, 2026, 12, "ac1", Now);
        Should.Throw<DomainException>(() => Settlement.Correction("ST-2", draft, "ac1", Now)).Code.ShouldBe("BR-22");
    }

    [Fact]
    public void Outbox_일시오류는_백오프_후_재시도하고_6회를_넘으면_DeadLetter()
    {
        var m = OutboxMessage.Create("Shipment", "TT-1", "{}", Now);
        for (var i = 0; i < 6; i++)
        {
            m.MarkTransientFailure("503", Now);
            m.Status.ShouldBe(OutboxStatus.Retrying);
            m.NextAttemptAt.ShouldBe(Now + OutboxMessage.Backoff[i]);
        }

        m.MarkTransientFailure("503", Now);
        m.Status.ShouldBe(OutboxStatus.DeadLetter);
        m.Resend(Now);
        m.Status.ShouldBe(OutboxStatus.Pending);
    }

    [Fact]
    public void Outbox_4xx_는_바로_DeadLetter()
    {
        var m = OutboxMessage.Create("Shipment", "TT-1", "{}", Now);
        m.MarkPermanentFailure("422");
        m.Status.ShouldBe(OutboxStatus.DeadLetter);
    }
}
