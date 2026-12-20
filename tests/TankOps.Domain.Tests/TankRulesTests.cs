using TankOps.Domain.Common;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

public class TankRulesTests
{
    private const int DieselId = 0;
    private const int GasolineId = 7;

    [Fact]
    public void BR02_다른제품이_있는_탱크에는_배정할_수_없다()
    {
        var tank = Tank(productId: GasolineId);
        var order = ReceiptOrder(10_000);

        var ex = Should.Throw<DomainException>(() => order.AllocateTank(tank, L(10_000), L(50_000)));

        ex.Code.ShouldBe("BR-02");
    }

    [Fact]
    public void BR02_재고0인_빈탱크는_제품을_바꿔_배정할_수_있다()
    {
        var tank = Tank(productId: GasolineId);
        var order = ReceiptOrder(10_000);

        order.AllocateTank(tank, L(10_000), StandardVolume.Zero);

        tank.ProductId.ShouldBe(DieselId);
        order.Allocations.Count.ShouldBe(1);
    }

    [Fact]
    public void BR03_안전상한을_넘는_입고배정은_거절()
    {
        var tank = Tank(capacity: 100_000m, productId: DieselId); // 상한 95,000 L
        var order = ReceiptOrder(10_000);

        var ex = Should.Throw<DomainException>(() => order.AllocateTank(tank, L(10_000), L(85_001)));

        ex.Code.ShouldBe("BR-03");
    }

    [Fact]
    public void BR03_안전상한과_정확히_같으면_허용()
    {
        var tank = Tank(capacity: 100_000m, productId: DieselId);
        var order = ReceiptOrder(10_000);

        order.AllocateTank(tank, L(10_000), L(85_000));

        order.Allocations[0].AllocatedQty.ShouldBe(L(10_000));
    }

    [Fact]
    public void 출고배정은_탱크재고를_넘을_수_없다()
    {
        var tank = Tank(productId: DieselId);
        var order = ShipmentOrder(10_000);

        Should.Throw<DomainException>(() => order.AllocateTank(tank, L(10_000), L(9_999))).Code.ShouldBe("VALIDATION");
    }

    [Fact]
    public void 배정합계는_계획수량을_넘을_수_없고_같은탱크는_수량을_바꾼다()
    {
        var tank = Tank(productId: DieselId);
        var order = ReceiptOrder(10_000);

        order.AllocateTank(tank, L(6_000), L(0));
        order.AllocateTank(tank, L(10_000), L(0));

        order.Allocations.Single().AllocatedQty.ShouldBe(L(10_000));
    }

    [Fact]
    public void BR02b_입고중인_탱크에서는_출고를_시작할_수_없다()
    {
        var tank = Tank(productId: DieselId);
        tank.StartOperation(TankOperationKind.Receipt, Now);

        Should.Throw<DomainException>(() => tank.StartOperation(TankOperationKind.Shipment, Now)).Code.ShouldBe("BR-02b");
    }

    [Fact]
    public void BR02b_입고완료후_정치시간_동안은_출고불가_이후_허용()
    {
        var tank = Tank(productId: DieselId);
        tank.StartOperation(TankOperationKind.Receipt, Now);
        tank.CompleteOperation(Now, TimeSpan.FromHours(2));

        Should.Throw<DomainException>(() => tank.StartOperation(TankOperationKind.Shipment, Now.AddMinutes(119)))
            .Code.ShouldBe("BR-02b");
        tank.StartOperation(TankOperationKind.Shipment, Now.AddHours(2));
        tank.OpState.ShouldBe(TankOpState.Shipping);
    }

    [Fact]
    public void BR02b_정비중_탱크는_작업할_수_없다()
    {
        var tank = Tank(productId: DieselId);
        tank.SetMaintenance(true);

        Should.Throw<DomainException>(() => tank.StartOperation(TankOperationKind.Receipt, Now)).Code.ShouldBe("BR-02b");
    }

    [Fact]
    public void 탱크생성_안전율_범위검사()
    {
        Should.Throw<DomainException>(() => MasterData.Tank.Create("T", 1000m, 0m));
        Should.Throw<DomainException>(() => MasterData.Tank.Create("T", 1000m, 100.1m));
        MasterData.Tank.Create("t-1", 1000m).Code.ShouldBe("T-1");
    }
}
