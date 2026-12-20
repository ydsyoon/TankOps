using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TankOps.Application.Abstractions;
using TankOps.Infrastructure.Identity;
using TankOps.Infrastructure.Persistence;
using TankOps.Infrastructure.Seeding;
using TankOps.Infrastructure.Services;

namespace TankOps.Infrastructure;

public static class DependencyInjection
{
    /// <summary>SQL Server 2025 호환성 수준(docs/versions.md).</summary>
    public const int SqlCompatibilityLevel = 170;

    public const string ConnectionName = "tankops";

    /// <summary>호스트(Web/Worker)용: 연결 문자열 "ConnectionStrings:tankops" + Aspire 텔레메트리·헬스체크·재시도.</summary>
    public static IHostApplicationBuilder AddTankOpsInfrastructure(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var connectionString = builder.Configuration.GetConnectionString(ConnectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"연결 문자열 'ConnectionStrings:{ConnectionName}'이(가) 없습니다. 환경변수 ConnectionStrings__{ConnectionName} 으로 설정하세요.");
        }

        // 재시도(실행 전략)는 Enrich 가 설정하므로 여기서는 끈다.
        builder.Services.AddTankOpsPersistence(connectionString, enableRetryOnFailure: false);
        builder.EnrichSqlServerDbContext<TankOpsDbContext>();
        return builder;
    }

    /// <summary>테스트·도구용 최소 등록.</summary>
    public static IServiceCollection AddTankOpsPersistence(this IServiceCollection services, string connectionString, bool enableRetryOnFailure = true)
    {
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<TankOpsDbContext>((sp, options) => options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>()).UseSqlServer(
            connectionString,
            sql =>
            {
                sql.UseCompatibilityLevel(SqlCompatibilityLevel);
                if (enableRetryOnFailure)
                {
                    sql.EnableRetryOnFailure(3);
                }
            }));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<TankOpsDbContext>());
        services.AddScoped<ILedgerVerifier, LedgerVerifier>();
        services.AddScoped<IReportingQueries, ReportingQueries>();
        services.AddSingleton<IReportRenderer, Reports.ReportRenderer>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddScoped<DevDataSeeder>();
        return services;
    }

    /// <summary>ERP 송신 클라이언트(Worker 가 송신, Web 은 재송신 화면에서 상태만 바꾼다).</summary>
    public static IHttpClientBuilder AddTankOpsErpClient(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(Integration.ErpOutboundOptions.From(configuration));
        return services.AddHttpClient<IErpClient, Integration.HttpErpClient>(c => c.Timeout = TimeSpan.FromSeconds(30));
    }

    /// <summary>Identity 저장소(Web 전용).</summary>
    public static IdentityBuilder AddTankOpsIdentityStores(this IdentityBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddRoles<IdentityRole>().AddEntityFrameworkStores<TankOpsDbContext>();
    }
}
