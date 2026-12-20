using TankOps.Domain.Common;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;
using TankOps.Domain.Trucking;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

public class TruckRulesTests
{
    private static Vehicle Vehicle(DateOnly? inspection = null, bool permit = true)
    {
        var v = MasterData.Vehicle.Create("울산12가3456", "남구운수(가상)", 40_000m, 15_000m, 30_000m, inspection ?? Today.AddYears(1));
        if (permit)
        {
            v.PermitOwner(0);
        }

        return v;
    }

    private static Driver Driver(DateOnly? qualification = null) => MasterData.Driver.Create("김기사", "HZ-0001", qualification ?? Today.AddYears(1));

    private static Order ApprovedTruckOrder(decimal qty = 30_000)
    {
        var order = ShipmentOrder(qty);
        order.Approve(Diesel(), L(qty));
        return order;
    }

    private static TruckTicket Arrived(decimal qty = 30_000) =>
        TruckTicket.Arrive("TT-1", ApprovedTruckOrder(qty), Vehicle(), Driver(), Today, Now, "wc1");

    private static TruckTicket Loaded(decimal meterMass = 25_000m)
    {
        var t = Arrived();
        t.RecordTare(15_000m, WeighSource.Scale, "wc1");
        var tank = Tank(productId: 0);
        t.AssignBay(LoadingBay.Create("BAY-1", 1, null), tank, L(29_000));
        t.StartLoading(Now);
        t.RecordBatch(t.BatchId!, 29_100m, new Temperature(20m), new Density15(845m), new Vcf(0.99581m), L(29_000), Kg(meterMass), Now);
        return t;
    }

    [Fact]
    public void BR11_검사기간이_지난_차량은_입문할_수_없다()
    {
        var ex = Should.Throw<DomainException>(() =>
            TruckTicket.Arrive("TT-1", ApprovedTruckOrder(), Vehicle(Today.AddDays(-1)), Driver(), Today, Now, "wc1"));
        ex.Code.ShouldBe("BR-11");
    }

    [Fact]
    public void BR11_자격이_만료된_기사는_입문할_수_없다()
    {
        Should.Throw<DomainException>(() =>
            TruckTicket.Arrive("TT-1", ApprovedTruckOrder(), Vehicle(), Driver(Today.AddDays(-1)), Today, Now, "wc1")).Code.ShouldBe("BR-11");
    }

    [Fact]
    public void BR11_화주가_허용하지_않은_차량은_입문할_수_없다()
    {
        Should.Throw<DomainException>(() =>
            TruckTicket.Arrive("TT-1", ApprovedTruckOrder(), Vehicle(permit: false), Driver(), Today, Now, "wc1")).Code.ShouldBe("BR-11");
    }

    [Fact]
    public void BR11_승인되지_않은_오더로는_입문할_수_없다()
    {
        Should.Throw<DomainException>(() =>
            TruckTicket.Arrive("TT-1", ShipmentOrder(30_000), Vehicle(), Driver(), Today, Now, "wc1")).Code.ShouldBe("BR-11");
    }

    [Fact]
    public void BR10_유효기간이_지난_오더로는_입문할_수_없다()
    {
        Should.Throw<DomainException>(() =>
            TruckTicket.Arrive("TT-1", ApprovedTruckOrder(), Vehicle(), Driver(), Today.AddDays(7), Now, "wc1")).Code.ShouldBe("BR-10");
    }

    [Fact]
    public void BR04_프리셋은_오더잔량_중량한도_구획용량_중_최소값()
    {
        var d = new Density15(845.0m);
        // 중량 한도 = (40,000 − 15,000) × 1000 / 843.9 = 29,624.3 → 29,624
        PresetCalculator.Calculate(L(50_000), 40_000m, 15_000m, 32_000m, d).ShouldBe(L(29_624));
        PresetCalculator.Calculate(L(10_000), 40_000m, 15_000m, 32_000m, d).ShouldBe(L(10_000));
        PresetCalculator.Calculate(L(50_000), 40_000m, 15_000m, 20_000m, d).ShouldBe(L(20_000));
    }

    [Fact]
    public void BR04_공차가_최대총중량_이상이면_프리셋을_계산하지_않는다()
    {
        Should.Throw<DomainException>(() => PresetCalculator.Calculate(L(10_000), 40_000m, 40_000m, 30_000m, new Density15(845m))).Code.ShouldBe("BR-04");
    }

    [Fact]
    public void BR05_계근_미터_차이가_허용치_이내면_확정된다()
    {
        var t = Loaded(meterMass: 25_000m);
        t.RecordGross(40_060m, WeighSource.Scale, "wc1"); // 순중량 25,060 → 0.24%

        t.Verify(0.30m, "wc1").ShouldBeTrue();
        t.Status.ShouldBe(TicketStatus.Verified);
        t.DiffPct.ShouldBe(0.240m);
    }

    [Fact]
    public void BR05_허용치를_넘으면_보류되고_송장을_발행할_수_없다()
    {
        var t = Loaded(meterMass: 25_000m);
        t.RecordGross(40_100m, WeighSource.Scale, "wc1"); // 0.40%

        t.Verify(0.30m, "wc1").ShouldBeFalse();
        t.Status.ShouldBe(TicketStatus.Held);
        Should.Throw<DomainException>(() => t.Invoice("WB-1"));
    }

    [Fact]
    public void BR16_보류건은_대조_확인자가_아닌_사람이_승인해야_한다()
    {
        var t = Loaded(meterMass: 25_000m);
        t.RecordGross(40_100m, WeighSource.Scale, "wc1");
        t.Verify(0.30m, "wc1");

        Should.Throw<DomainException>(() => t.ApproveHeld("wc1", "재계근 확인")).Code.ShouldBe("BR-16");
        t.ApproveHeld("sv1", "미터 검정 이력 확인");
        t.Status.ShouldBe(TicketStatus.Verified);
    }

    [Fact]
    public void BR12_적재가_시작된_출하표는_취소할_수_없다()
    {
        var t = Loaded();
        Should.Throw<DomainException>(() => t.Cancel("기사 요청")).Code.ShouldBe("BR-12");
    }

    [Fact]
    public void BR12_적재_전에는_취소할_수_있다()
    {
        var t = Arrived();
        t.Cancel("차량 고장");
        t.Status.ShouldBe(TicketStatus.Cancelled);
    }

    [Fact]
    public void BR17_같은_배치결과를_다시_받으면_무시한다()
    {
        var t = Loaded();
        t.RecordBatch(t.BatchId!, 29_100m, new Temperature(20m), new Density15(845m), new Vcf(0.99581m), L(29_000), Kg(25_000), Now).ShouldBeFalse();
        t.Status.ShouldBe(TicketStatus.Loaded);
    }

    [Fact]
    public void BR13_수기_계근은_사유와_다른사람의_승인이_필요하다()
    {
        var t = Arrived();
        Should.Throw<DomainException>(() => t.RecordTare(15_000m, WeighSource.Manual, "wc1")).Code.ShouldBe("BR-13");
        Should.Throw<DomainException>(() => t.RecordTare(15_000m, WeighSource.Manual, "wc1", "계근대 고장", "wc1")).Code.ShouldBe("BR-16");
        t.RecordTare(15_000m, WeighSource.Manual, "wc1", "계근대 고장", "sv1");
        t.TareSource.ShouldBe(WeighSource.Manual);
    }

    [Fact]
    public void BR13_안정값은_연속_3회_같은_ST_행에서만_확정된다()
    {
        var d = new StableWeightDetector();
        d.Push("ST,GS,+0025260kg").ShouldBeNull();
        d.Push("ST,GS,+0025260kg").ShouldBeNull();
        d.Push("ST,GS,+0025260kg").ShouldBe(25_260m);
    }

    [Fact]
    public void BR13_불안정_행이나_값_변화는_카운트를_초기화한다()
    {
        var d = new StableWeightDetector();
        d.Push("ST,GS,+0025260kg");
        d.Push("ST,GS,+0025260kg");
        d.Push("US,GS,+0025180kg").ShouldBeNull();
        d.Push("ST,GS,+0025260kg").ShouldBeNull();
        d.Push("ST,GS,+0025270kg").ShouldBeNull();
    }

    [Fact]
    public void BR13_과부하와_형식오류_행은_버리고_오류를_센다()
    {
        var d = new StableWeightDetector();
        d.Push("OL,GS,+9999999kg").ShouldBeNull();
        d.Push("garbage").ShouldBeNull();
        d.ErrorCount.ShouldBe(2);
    }

    [Fact]
    public void 계근_행은_형식대로_만들고_읽을_수_있다()
    {
        var line = new ScaleLine(ScaleStatus.Stable, true, 25_260m);
        line.Format().ShouldBe("ST,GS,+0025260kg");
        ScaleLine.TryParse(line.Format(), out var parsed).ShouldBeTrue();
        parsed.ShouldBe(line);
    }
}
