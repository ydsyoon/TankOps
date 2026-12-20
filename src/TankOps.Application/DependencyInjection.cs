using Microsoft.Extensions.DependencyInjection;
using TankOps.Application.Approvals;
using TankOps.Application.Audit;
using TankOps.Application.Closing;
using TankOps.Application.Gauging;
using TankOps.Application.Integration;
using TankOps.Application.Inventory;
using TankOps.Application.MasterData;
using TankOps.Application.Orders;
using TankOps.Application.Reports;
using TankOps.Application.Settlements;
using TankOps.Application.Trucking;
using TankOps.Application.Vessels;

namespace TankOps.Application;

public static class DependencyInjection
{
    /// <param name="operations">운영 설정(없으면 기본 가정값).</param>
    /// <param name="erpInbound">ERP 수신 인증 설정(없으면 수신 거절 — 기본 비밀값을 두지 않는다).</param>
    public static IServiceCollection AddTankOpsApplication(this IServiceCollection services, OperationsOptions? operations = null, ErpInboundOptions? erpInbound = null)
    {
        services.AddSingleton(operations ?? new OperationsOptions());
        services.AddSingleton((erpInbound ?? new ErpInboundOptions()).Normalize());
        services.AddScoped<MasterDataService>();
        services.AddScoped<OrderService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<ClosingService>();
        services.AddScoped<GaugingService>();
        services.AddScoped<TruckingService>();
        services.AddScoped<VesselService>();
        services.AddScoped<ApprovalService>();
        services.AddScoped<SettlementService>();
        services.AddScoped<OutboxWriter>();
        services.AddScoped<OutboxService>();
        services.AddScoped<ErpInboundService>();
        services.AddScoped<PipelineReceiptService>();
        services.AddScoped<AuditService>();
        services.AddScoped<ReportService>();
        return services;
    }
}
