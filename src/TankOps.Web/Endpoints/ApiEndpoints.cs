using TankOps.Application.Inventory;
using TankOps.Application.MasterData;
using TankOps.Application.Orders;
using TankOps.Domain.Orders;

namespace TankOps.Web.Endpoints;

/// <summary>내부 API /api/v1 (docs/interface-spec.md §4). 인증은 화면과 같은 쿠키.</summary>
public static class ApiEndpoints
{
    public sealed record ReasonRequest(string Reason);

    public sealed record AllocateRequest(string TankCode, decimal QtyL15);

    public static IEndpointRouteBuilder MapTankOpsApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().DisableAntiforgery();

        var orders = api.MapGroup("/orders").WithTags("Orders");
        orders.MapGet("/", (OrderStatus? status, string? ownerCode, DateOnly? from, DateOnly? to, OrderService s, CancellationToken ct) =>
            s.SearchAsync(new OrderFilter(status, ownerCode, from, to), ct));
        orders.MapGet("/{orderNo}", (string orderNo, OrderService s, CancellationToken ct) => s.GetAsync(orderNo, ct));
        orders.MapPost("/", async (CreateOrderCommand cmd, OrderService s, CancellationToken ct) =>
        {
            var orderNo = await s.CreateAsync(cmd, ct).ConfigureAwait(false);
            return Results.Created($"/api/v1/orders/{orderNo}", new { orderNo });
        });
        orders.MapPost("/{orderNo}/submit", async (string orderNo, OrderService s, CancellationToken ct) =>
        {
            await s.SubmitAsync(orderNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        orders.MapPost("/{orderNo}/approve", async (string orderNo, OrderService s, CancellationToken ct) =>
        {
            await s.ApproveAsync(orderNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        orders.MapPost("/{orderNo}/reject", async (string orderNo, ReasonRequest body, OrderService s, CancellationToken ct) =>
        {
            await s.RejectAsync(orderNo, body.Reason, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        orders.MapPost("/{orderNo}/cancel", async (string orderNo, ReasonRequest body, OrderService s, CancellationToken ct) =>
        {
            await s.CancelAsync(orderNo, body.Reason, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        orders.MapPost("/{orderNo}/allocations", async (string orderNo, AllocateRequest body, OrderService s, CancellationToken ct) =>
        {
            await s.AllocateTankAsync(orderNo, body.TankCode, body.QtyL15, ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        var inventory = api.MapGroup("/inventory").WithTags("Inventory");
        inventory.MapGet("/owner-stocks", (string? ownerCode, InventoryService s, CancellationToken ct) => s.GetOwnerStocksAsync(ownerCode, ct));
        inventory.MapGet("/balances", (InventoryService s, CancellationToken ct) => s.GetTankBalancesAsync(ct));
        inventory.MapGet("/ledger", (string? ownerCode, DateOnly from, DateOnly to, InventoryService s, CancellationToken ct) =>
            s.GetLedgerAsync(ownerCode, from, to, ct));
        inventory.MapPost("/receipts", (ConfirmWorkCommand cmd, InventoryService s, CancellationToken ct) => s.ConfirmReceiptAsync(cmd, ct));
        inventory.MapPost("/shipments", (ConfirmWorkCommand cmd, InventoryService s, CancellationToken ct) => s.ConfirmShipmentAsync(cmd, ct));

        var master = api.MapGroup("/master").WithTags("MasterData");
        master.MapGet("/owners", (MasterDataService s, CancellationToken ct) => s.GetOwnersAsync(ct));
        master.MapGet("/products", (MasterDataService s, CancellationToken ct) => s.GetProductsAsync(ct));
        master.MapGet("/tanks", (MasterDataService s, CancellationToken ct) => s.GetTanksAsync(ct));

        return app;
    }
}
