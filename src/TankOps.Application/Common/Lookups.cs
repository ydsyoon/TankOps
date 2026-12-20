using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Domain.Closing;
using TankOps.Domain.Inventory;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Application.Common;

internal static class Lookups
{
    public static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    public static async Task<Owner> OwnerByCodeAsync(this IAppDbContext db, string code, CancellationToken ct)
    {
        var key = NormalizeCode(code);
        return await db.Owners.SingleOrDefaultAsync(o => o.Code == key, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("화주", code);
    }

    public static async Task<Product> ProductByCodeAsync(this IAppDbContext db, string code, CancellationToken ct)
    {
        var key = NormalizeCode(code);
        return await db.Products.SingleOrDefaultAsync(p => p.Code == key, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("제품", code);
    }

    public static async Task<Tank> TankByCodeAsync(this IAppDbContext db, string code, CancellationToken ct)
    {
        var key = NormalizeCode(code);
        return await db.Tanks.SingleOrDefaultAsync(t => t.Code == key, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("탱크", code);
    }

    public static async Task<Order> OrderByNoAsync(this IAppDbContext db, string orderNo, CancellationToken ct) =>
        await db.Orders.SingleOrDefaultAsync(o => o.OrderNo == orderNo.Trim(), ct).ConfigureAwait(false)
        ?? throw new NotFoundException("오더", orderNo);

    public static async Task<DateOnly?> LastClosedDateAsync(this IAppDbContext db, CancellationToken ct) =>
        await db.DailyCloses
            .Where(c => c.Status == DailyCloseStatus.Closed)
            .MaxAsync(c => (DateOnly?)c.BusinessDate, ct).ConfigureAwait(false);

    public static async Task<OwnerStock> OwnerStockAsync(this IAppDbContext db, int ownerId, int productId, CancellationToken ct)
    {
        var stock = await db.OwnerStocks.SingleOrDefaultAsync(s => s.OwnerId == ownerId && s.ProductId == productId, ct).ConfigureAwait(false);
        if (stock is null)
        {
            stock = OwnerStock.Open(ownerId, productId);
            db.OwnerStocks.Add(stock);
        }

        return stock;
    }

    public static async Task<InventoryBalance> BalanceAsync(this IAppDbContext db, int ownerId, int tankId, int productId, CancellationToken ct)
    {
        var balance = await db.InventoryBalances.SingleOrDefaultAsync(b => b.OwnerId == ownerId && b.TankId == tankId, ct).ConfigureAwait(false);
        if (balance is null)
        {
            balance = InventoryBalance.Open(ownerId, tankId, productId);
            db.InventoryBalances.Add(balance);
        }
        else if (balance.ProductId != productId)
        {
            throw new Domain.Common.DomainException("BR-02", "탱크 잔액의 제품과 거래 제품이 다릅니다(혼유 금지).");
        }

        return balance;
    }

    public static async Task<Domain.Trucking.TruckTicket> TicketByNoAsync(this IAppDbContext db, string ticketNo, CancellationToken ct) =>
        await db.TruckTickets.SingleOrDefaultAsync(t => t.TicketNo == ticketNo.Trim(), ct).ConfigureAwait(false)
        ?? throw new NotFoundException("출하표", ticketNo);

    public static async Task<Domain.Gauging.StrappingTable> ActiveStrappingAsync(this IAppDbContext db, int tankId, CancellationToken ct) =>
        await db.StrappingTables.Include(s => s.Rows).SingleOrDefaultAsync(s => s.TankId == tankId && s.IsActive, ct).ConfigureAwait(false)
        ?? throw new Domain.Common.DomainException("BR-15", "사용 중인 검정표(스트래핑 테이블)가 없는 탱크입니다.");

    public static void EnsureRole(this ICurrentUser user, string message, params string[] roles)
    {
        if (!roles.Any(user.IsInRole))
        {
            throw new ForbiddenException(message);
        }
    }

    public static string Json<T>(T value) => System.Text.Json.JsonSerializer.Serialize(value, JsonOptions);

    public static T FromJson<T>(string json) => System.Text.Json.JsonSerializer.Deserialize<T>(json, JsonOptions)
        ?? throw new InvalidOperationException("JSON 본문을 읽을 수 없습니다.");

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <summary>탱크의 전 화주 재고 합계(L15).</summary>
    public static async Task<Domain.Common.StandardVolume> TankStockAsync(this IAppDbContext db, int tankId, CancellationToken ct)
    {
        var qty = await db.InventoryBalances.Where(b => b.TankId == tankId)
            .Select(b => b.Qty).ToListAsync(ct).ConfigureAwait(false);
        return qty.Aggregate(Domain.Common.StandardVolume.Zero, (a, b) => a + b);
    }
}
