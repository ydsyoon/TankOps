using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Respawn;
using Testcontainers.MsSql;
using TankOps.Application;
using TankOps.Application.Abstractions;
using TankOps.Infrastructure;
using TankOps.Infrastructure.Identity;
using TankOps.Infrastructure.Persistence;

[assembly: AssemblyFixture(typeof(TankOps.Integration.Tests.SqlServerFixture))]

namespace TankOps.Integration.Tests;

/// <summary>
/// SQL Server 2025 컨테이너 1개를 테스트 어셈블리 전체에서 공유한다.
/// 이미지는 패키지 기본값(2022) 대신 운영과 같은 2025 CU11 로 고정(docs/versions.md).
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2025-CU11-ubuntu-24.04";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image).Build();
    private Respawner _respawner = null!;

    public string ConnectionString { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        ConnectionString = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = "TankOps" }.ConnectionString;

        await using (var provider = BuildProvider(new TestUser(), new TestClock()))
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<TankOpsDbContext>().Database.MigrateAsync();
        }

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        _respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.SqlServer,
            TablesToIgnore = ["__EFMigrationsHistory"],
        });
    }

    /// <summary>테스트 간 초기화. 원장 삭제 차단 트리거를 잠시 끈다(테스트 전용).</summary>
    public async Task ResetAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using (var disable = new SqlCommand("DISABLE TRIGGER inv.TR_LedgerEntry_Immutable ON inv.LedgerEntry;", connection))
        {
            await disable.ExecuteNonQueryAsync();
        }

        try
        {
            await _respawner.ResetAsync(connection);
        }
        finally
        {
            await using var enable = new SqlCommand("ENABLE TRIGGER inv.TR_LedgerEntry_Immutable ON inv.LedgerEntry;", connection);
            await enable.ExecuteNonQueryAsync();
        }
    }

    /// <summary>테스트 전용 연계 인증 값(실제 비밀값 아님).</summary>
    public const string TestApiKey = "test-erp-api-key-not-a-secret";
    public const string TestHmacSecret = "test-erp-hmac-not-a-secret";

    public ServiceProvider BuildProvider(TestUser user, TestClock clock, IDictionary<string, string?>? settings = null, IErpClient? erp = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings ?? new Dictionary<string, string?>()).Build());
        services.AddTankOpsPersistence(ConnectionString);
        services.AddTankOpsApplication(null, new Application.Integration.ErpInboundOptions { ApiKey = TestApiKey, HmacSecret = TestHmacSecret });
        services.AddSingleton(erp ?? new FakeErpClient());
        services.AddSingleton<ICurrentUser>(user);
        services.AddSingleton<IClock>(clock);
        services.AddIdentityCore<AppUser>().AddTankOpsIdentityStores();
        return services.BuildServiceProvider(validateScopes: true);
    }

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

public sealed class TestUser : ICurrentUser
{
    public string UserName { get; set; } = "op1";
    public HashSet<string> Roles { get; } = new(StringComparer.Ordinal) { Application.Common.Roles.Operator };
    public int? OwnerScopeId { get; set; }

    public bool IsInRole(string role) => Roles.Contains(role);
}

public sealed class TestClock : IClock
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 9, 0, 0, TimeSpan.FromHours(9));

    public DateOnly BusinessDate => DateOnly.FromDateTime(Now.DateTime);
}

/// <summary>ERP 송신 대역: 결과를 차례로 돌려주고(비면 성공) 받은 메시지를 기록한다.</summary>
public sealed class FakeErpClient : IErpClient
{
    public Queue<ErpSendResult> Outcomes { get; } = new();
    public List<(string Type, Guid Id, string Payload)> Sent { get; } = [];

    public Task<ErpSendResult> SendAsync(string messageType, Guid messageId, string payloadJson, CancellationToken ct = default)
    {
        var result = Outcomes.Count > 0 ? Outcomes.Dequeue() : new ErpSendResult(ErpSendOutcome.Success);
        if (result.Outcome == ErpSendOutcome.Success)
        {
            Sent.Add((messageType, messageId, payloadJson));
        }

        return Task.FromResult(result);
    }
}
