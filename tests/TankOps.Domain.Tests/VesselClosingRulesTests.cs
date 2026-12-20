using TankOps.Domain.Closing;
using TankOps.Domain.Common;
using TankOps.Domain.Field;
using TankOps.Domain.Gauging;
using TankOps.Domain.Orders;
using TankOps.Domain.Vessels;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

public class VesselClosingRulesTests
{
    private static readonly StrappingTable Table =
        StrappingTable.Create(0, 1, Today, StrappingTable.CylindricalRows(10_000_000m, 20_000));

    private static TankGauging Gauge(int levelMm, GaugePurpose purpose, int minutes) =>
        TankGauging.Measure(Tank(10_000_000m), Diesel(), Table, levelMm, 0, new Temperature(15m), new Density15(845m),
            GaugeSource.Manual, purpose, Today, Now.AddMinutes(minutes), "op1");

    private static VesselOperation OpenReceipt(decimal docQty)
    {
        var call = VesselCall.Schedule("VC-1", "가상 탱커호", "B1", Now, Now.AddDays(1), []);
        return VesselOperation.Open(call, ReceiptOrder(5_000_000), L(docQty));
    }

    [Fact]
    public void BR19_입고수량은_작업후_계측에서_작업전_계측을_뺀_값이다()
    {
        var op = OpenReceipt(1_000_000);
        op.RecordBefore(0, Gauge(4_000, GaugePurpose.VesselBefore, 0));   // 2,000,000 L
        op.RecordAfter(0, Gauge(6_000, GaugePurpose.VesselAfter, 600));   // 3,000,000 L

        var perTank = op.Finalize(0.5m, "op1", Now);

        perTank.Single().Qty.ShouldBe(L(1_000_000));
        op.MeasuredQty.ShouldBe(L(1_000_000));
        op.DiffPct.ShouldBe(0m);
        op.ClaimFlag.ShouldBeFalse();
    }

    [Fact]
    public void BR19_서류수량과_차이가_허용치를_넘으면_클레임_대상으로_표시한다()
    {
        var op = OpenReceipt(1_010_000);
        op.RecordBefore(0, Gauge(4_000, GaugePurpose.VesselBefore, 0));
        op.RecordAfter(0, Gauge(6_000, GaugePurpose.VesselAfter, 600));

        op.Finalize(0.5m, "op1", Now);

        op.DiffPct.ShouldBe(-0.990m);
        op.ClaimFlag.ShouldBeTrue();
    }

    [Fact]
    public void BR19_전후_차이가_작업방향과_반대면_확정할_수_없다()
    {
        var op = OpenReceipt(1_000_000);
        op.RecordBefore(0, Gauge(6_000, GaugePurpose.VesselBefore, 0));
        op.RecordAfter(0, Gauge(4_000, GaugePurpose.VesselAfter, 600));

        Should.Throw<DomainException>(() => op.Finalize(0.5m, "op1", Now)).Code.ShouldBe("BR-19");
    }

    [Fact]
    public void 선석_일정이_겹치면_등록할_수_없다()
    {
        var first = VesselCall.Schedule("VC-1", "A호", "B1", Now, Now.AddHours(20), []);
        Should.Throw<DomainException>(() => VesselCall.Schedule("VC-2", "B호", "b1", Now.AddHours(10), Now.AddHours(30), [first]));
        VesselCall.Schedule("VC-3", "C호", "B2", Now.AddHours(10), Now.AddHours(30), [first]).Berth.ShouldBe("B2");
    }

    [Fact]
    public void BR14_손실은_화주_장부비율로_배분하고_끝수는_최대보유_화주에_귀속한다()
    {
        // 차이 −1,001 L, 보유 1:2:3 → −166.83, −333.67, −500.5 → 절사 −166, −333, −500 → 끝수 −2 는 화주 3(최대)
        var shares = GainLossAllocator.Allocate(-1_001m, [(1, 1_000m), (2, 2_000m), (3, 3_000m)]);

        shares.ShouldBe([(1, -166m), (2, -333m), (3, -502m)]);
        shares.Sum(s => s.Share).ShouldBe(-1_001m);
    }

    [Fact]
    public void BR14_보유량이_같으면_화주ID가_작은쪽이_끝수를_받는다()
    {
        GainLossAllocator.Allocate(3m, [(7, 500m), (4, 500m)]).ShouldBe([(7, 1m), (4, 2m)]);
    }

    [Fact]
    public void BR14_허용치_이내면_마감할_수_있다()
    {
        var close = DailyClose.Start(Today, null);
        var line = CloseLine.Reconcile(1, 1, 1, L(1_000_000), Kg(843_900), L(998_500), Kg(842_634), 0.20m); // −0.15%

        close.Reconcile([line], "op1").ShouldBeTrue();
        close.Close("op1", Now);
        close.Status.ShouldBe(DailyCloseStatus.Closed);
    }

    [Fact]
    public void BR14_허용치를_넘으면_보류되고_승인_전에는_마감할_수_없다()
    {
        var close = DailyClose.Start(Today, null);
        var line = CloseLine.Reconcile(1, 1, 1, L(1_000_000), Kg(843_900), L(996_000), Kg(840_524), 0.20m); // −0.40%

        close.Reconcile([line], "op1").ShouldBeFalse();
        close.Status.ShouldBe(DailyCloseStatus.Held);
        Should.Throw<DomainException>(() => close.Close("op1", Now)).Code.ShouldBe("BR-14");
    }

    [Fact]
    public void BR14_BR16_보류된_마감은_실행자가_아닌_책임자가_승인한다()
    {
        var close = DailyClose.Start(Today, null);
        close.Reconcile([CloseLine.Reconcile(1, 1, 1, L(1_000_000), Kg(843_900), L(996_000), Kg(840_524), 0.20m)], "op1");

        Should.Throw<DomainException>(() => close.ApproveOverTolerance("op1", "누유 점검")).Code.ShouldBe("BR-16");
        close.ApproveOverTolerance("sv1", "드레인 밸브 누유 확인, 수리 완료");
        close.Close("op1", Now);
        close.Status.ShouldBe(DailyCloseStatus.Closed);
    }

    [Fact]
    public void BR18_갱신카운터가_동결되면_Stale_이다()
    {
        var s = AtgSnapshot.First(1, 5_000, 18.5m, 0, 1, 100, Now);
        s.Update(5_000, 18.5m, 0, 1, 100, Now.AddSeconds(61)); // 읽기는 되지만 카운터 그대로

        s.IsStale(Now.AddSeconds(61), TimeSpan.FromSeconds(60)).ShouldBeTrue();
        Should.Throw<DomainException>(() => s.EnsureUsable(Now.AddSeconds(61), TimeSpan.FromSeconds(60))).Code.ShouldBe("BR-18");
    }

    [Fact]
    public void BR18_읽기가_끊기거나_센서오류면_Stale_이고_정상갱신이면_사용가능하다()
    {
        var s = AtgSnapshot.First(1, 5_000, 18.5m, 0, 1, 100, Now);
        s.IsStale(Now.AddSeconds(30), TimeSpan.FromSeconds(60)).ShouldBeFalse();
        s.IsStale(Now.AddSeconds(90), TimeSpan.FromSeconds(60)).ShouldBeTrue();

        s.Update(5_000, 18.5m, 0, 0b1001, 101, Now.AddSeconds(5));
        s.IsStale(Now.AddSeconds(5), TimeSpan.FromSeconds(60)).ShouldBeTrue();
    }
}
