using TankOps.Domain.Common;
using TankOps.Domain.Inventory;
using TankOps.Domain.Orders;
using static TankOps.Domain.Tests.TestData;

namespace TankOps.Domain.Tests;

public class OrderRulesTests
{
    [Fact]
    public void BR01_출고오더_가용재고_이내면_승인되고_예약수량을_돌려준다()
    {
        var order = ShipmentOrder(30_000);

        var reserve = order.Approve(Diesel(), L(30_000));

        order.Status.ShouldBe(OrderStatus.Approved);
        reserve.ShouldBe(L(30_000));
    }

    [Fact]
    public void BR01_출고오더_가용재고_초과면_승인거절()
    {
        var order = ShipmentOrder(30_000);

        var ex = Should.Throw<DomainException>(() => order.Approve(Diesel(), L(29_999)));

        ex.Code.ShouldBe("BR-01");
        order.Status.ShouldBe(OrderStatus.Submitted);
    }

    [Fact]
    public void BR01_입고오더는_가용재고와_무관하게_승인되고_예약하지_않는다()
    {
        var order = ReceiptOrder(500_000);

        order.Approve(Diesel(), StandardVolume.Zero).ShouldBe(StandardVolume.Zero);
        order.Status.ShouldBe(OrderStatus.Approved);
    }

    [Fact]
    public void BR08_보세제품_출고는_통관수량을_넘으면_승인거절()
    {
        var bonded = Diesel(bonded: true);
        var order = ShipmentOrder(30_000, bonded, customs: L(20_000));

        var ex = Should.Throw<DomainException>(() => order.Approve(bonded, L(100_000)));

        ex.Code.ShouldBe("BR-08");
    }

    [Fact]
    public void BR08_보세제품_출고는_통관수량_이내면_승인()
    {
        var bonded = Diesel(bonded: true);
        var order = ShipmentOrder(20_000, bonded, customs: L(20_000));

        order.Approve(bonded, L(100_000));

        order.Status.ShouldBe(OrderStatus.Approved);
    }

    [Fact]
    public void BR10_유효기간_밖에서는_작업을_시작할_수_없다()
    {
        var order = ShipmentOrder(10_000);
        order.Approve(Diesel(), L(10_000));

        Should.Throw<DomainException>(() => order.EnsureCanStartWork(Today.AddDays(7))).Code.ShouldBe("BR-10");
        Should.Throw<DomainException>(() => order.EnsureCanStartWork(Today.AddDays(-1))).Code.ShouldBe("BR-10");
        Should.NotThrow(() => order.EnsureCanStartWork(Today));
    }

    [Fact]
    public void 상태전이_반려는_제출상태에서만_가능하고_사유가_필수()
    {
        var order = ShipmentOrder(10_000);

        Should.Throw<DomainException>(() => order.Reject(" ")).Code.ShouldBe("VALIDATION");
        order.Reject("화주 요청 철회");

        order.Status.ShouldBe(OrderStatus.Rejected);
        Should.Throw<DomainException>(() => order.Approve(Diesel(), L(10_000))).Code.ShouldBe("STATE");
    }

    [Fact]
    public void 상태전이_작업이_시작된_오더는_취소할_수_없다()
    {
        var order = ShipmentOrder(10_000);
        order.Approve(Diesel(), L(10_000));
        order.RecordProgress(L(5_000));

        order.Status.ShouldBe(OrderStatus.InProgress);
        Should.Throw<DomainException>(() => order.Cancel("취소")).Code.ShouldBe("STATE");
    }

    [Fact]
    public void 잔량은_실적이_계획을_넘어도_음수가_되지_않는다()
    {
        var order = ReceiptOrder(10_000);
        order.Approve(Diesel(), StandardVolume.Zero);

        order.RecordProgress(L(10_250));

        order.RemainingQty.ShouldBe(StandardVolume.Zero);
        order.CompletedQty.ShouldBe(L(10_250));
    }

    [Fact]
    public void BR09_예약수량은_오더잔량을_넘을_수_없다()
    {
        var order = ShipmentOrder(10_000);
        order.Approve(Diesel(), L(10_000));

        Should.Throw<DomainException>(() => Reservation.For(order, L(10_001))).Code.ShouldBe("BR-09");
        Reservation.For(order, L(10_000)).Remaining.ShouldBe(L(10_000));
    }

    [Fact]
    public void BR09_예약_해제는_남은수량을_돌려주고_다시_해제해도_0()
    {
        var order = ShipmentOrder(10_000);
        order.Approve(Diesel(), L(10_000));
        var reservation = Reservation.For(order, L(10_000));
        reservation.Consume(L(4_000)).ShouldBe(L(4_000));

        reservation.Release().ShouldBe(L(6_000));
        reservation.Status.ShouldBe(ReservationStatus.Released);
        reservation.Release().ShouldBe(StandardVolume.Zero);
    }

    [Fact]
    public void BR09_예약소진은_잔량까지만_하고_전부_소진되면_Consumed()
    {
        var order = ShipmentOrder(10_000);
        order.Approve(Diesel(), L(10_000));
        var reservation = Reservation.For(order, L(10_000));

        reservation.Consume(L(10_300)).ShouldBe(L(10_000));

        reservation.Status.ShouldBe(ReservationStatus.Consumed);
        reservation.Remaining.ShouldBe(StandardVolume.Zero);
    }

    [Fact]
    public void 오더생성_유효기간_역전과_0수량은_거절()
    {
        Should.Throw<DomainException>(() => Order.Create("O", Owner(), Diesel(), OrderDirection.Shipment,
            TransportMode.Truck, L(1), Today, Today.AddDays(-1))).Code.ShouldBe("VALIDATION");
        Should.Throw<DomainException>(() => Order.Create("O", Owner(), Diesel(), OrderDirection.Shipment,
            TransportMode.Truck, L(0), Today, Today)).Code.ShouldBe("VALIDATION");
    }

    [Fact]
    public void 비활성_화주는_오더를_등록할_수_없다()
    {
        var owner = Owner();
        owner.Deactivate();

        Should.Throw<DomainException>(() => Order.Create("O", owner, Diesel(), OrderDirection.Shipment,
            TransportMode.Truck, L(1), Today, Today)).Code.ShouldBe("VALIDATION");
    }
}
