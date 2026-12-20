using TankOps.Domain.Common;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Domain.Tests;

internal static class TestData
{
    public static readonly DateOnly Today = new(2026, 12, 21);
    public static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.FromHours(9));

    public static StandardVolume L(decimal liters) => StandardVolume.FromLiters(liters);

    public static Mass Kg(decimal kg) => Mass.FromKilograms(kg);

    public static Owner Owner(string code = "OWN-001") => MasterData.Owner.Create(code, "가상정유", "123-45-67890");

    public static Product Diesel(bool bonded = false) =>
        Product.Create("DSL", "초저유황 경유", VcfGroup.FuelOil, 845.0m, bonded);

    public static Tank Tank(decimal capacity = 1_000_000m, int? productId = null) =>
        MasterData.Tank.Create("T-101", capacity, 95m, productId);

    public static Order ShipmentOrder(decimal qty, Product? product = null, StandardVolume? customs = null)
    {
        var order = Order.Create(
            "ORD-1", Owner(), product ?? Diesel(), OrderDirection.Shipment, TransportMode.Truck,
            L(qty), Today, Today.AddDays(6), customs);
        order.Submit();
        return order;
    }

    public static Order ReceiptOrder(decimal qty)
    {
        var order = Order.Create(
            "ORD-2", Owner(), Diesel(), OrderDirection.Receipt, TransportMode.Vessel,
            L(qty), Today, Today.AddDays(6));
        order.Submit();
        return order;
    }
}
