using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Inventory;

namespace TankOps.Application.Reports;

/// <summary>보고서 데이터 조립(M8). 렌더링(PDF/Excel)은 <see cref="IReportRenderer"/>.</summary>
public sealed class ReportService(IAppDbContext db, IClock clock, InventoryService inventory)
{
    /// <summary>일일 재고 보고서: 화주×제품 수불(당일) + 탱크별 장부/실물(마감 대사 결과).</summary>
    public async Task<DailyInventoryData> DailyInventoryAsync(DateOnly date, CancellationToken ct = default)
    {
        var rows = await inventory.GetStatementAsync(date, date, null, ct).ConfigureAwait(false);
        var close = await db.DailyCloses.AsNoTracking().SingleOrDefaultAsync(c => c.BusinessDate == date, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var tankRows = close?.Lines.Select(l => new DailyTankRow(tanks[l.TankId], products[l.ProductId], l.BookQty.Liters, l.PhysicalQty.Liters, l.DiffQty.Liters, l.DiffPct)).ToList() ?? [];
        return new DailyInventoryData(date, rows.Select(ToRow).ToList(), tankRows, clock.Now);
    }

    public async Task<StatementData> StatementAsync(DateOnly from, DateOnly to, string? ownerCode, CancellationToken ct = default)
    {
        var rows = await inventory.GetStatementAsync(from, to, ownerCode, ct).ConfigureAwait(false);
        return new StatementData(from, to, rows.Select(ToRow).ToList());
    }

    private static DailyInventoryRow ToRow(StatementLineDto r) =>
        new(r.OwnerCode, r.ProductCode, r.OpeningL15, r.ReceiptL15, r.ShipmentL15, r.TransferL15, r.GainLossL15, r.AdjustmentL15, r.ClosingL15, r.ClosingMassKg);
}
