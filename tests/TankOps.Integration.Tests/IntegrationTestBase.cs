using Microsoft.Extensions.DependencyInjection;
using TankOps.Application.MasterData;
using TankOps.Domain.MasterData;

namespace TankOps.Integration.Tests;

public abstract class IntegrationTestBase(SqlServerFixture fixture) : IAsyncLifetime
{
    protected SqlServerFixture Fixture { get; } = fixture;
    protected TestUser User { get; } = new();
    protected TestClock Clock { get; } = new();
    protected ServiceProvider Provider { get; private set; } = null!;
    protected FakeErpClient Erp { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Fixture.ResetAsync();
        Provider = Fixture.BuildProvider(User, Clock, erp: Erp);
    }

    public async ValueTask DisposeAsync() => await Provider.DisposeAsync();

    /// <summary>새 스코프(= 새 DbContext, 요청 하나)에서 서비스를 실행한다.</summary>
    protected async Task<TResult> InScope<TService, TResult>(Func<TService, Task<TResult>> action)
        where TService : notnull
    {
        await using var scope = Provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    protected async Task InScope<TService>(Func<TService, Task> action)
        where TService : notnull
    {
        await using var scope = Provider.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>사용자를 바꿔 실행한다(2인 원칙 시험용).</summary>
    protected void ActAs(string userName, params string[] roles)
    {
        User.UserName = userName;
        User.Roles.Clear();
        foreach (var r in roles)
        {
            User.Roles.Add(r);
        }
    }

    /// <summary>화주 OWN-001, 제품 DSL, 탱크 T-101(100만 L) 기본 기준정보.</summary>
    protected async Task SeedBasicsAsync(bool bonded = false)
    {
        await InScope<MasterDataService>(async s =>
        {
            await s.CreateOwnerAsync("OWN-001", "한빛에너지(가상)", "101-81-00001");
            await s.CreateOwnerAsync("OWN-002", "동해석유(가상)", "101-81-00002");
            await s.CreateProductAsync("DSL", "초저유황 경유", VcfGroup.FuelOil, 845.0m, bonded, 0.2m);
            await s.CreateTankAsync("T-101", 1_000_000m, 95m, "DSL");
        });
    }
}
