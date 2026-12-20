using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TankOps.Application.Abstractions;
using TankOps.Application.Gauging;
using TankOps.Domain.Field;

namespace TankOps.Worker.Field;

/// <summary>
/// ATG 폴링(IF-10): 5초마다 탱크별 입력 레지스터를 읽어 fld.AtgSnapshot 에 반영한다.
/// 읽기가 끊기면 스냅샷이 갱신되지 않아 화면·계측에서 Stale(BR-18)로 드러난다.
/// </summary>
internal sealed partial class AtgPoller(IServiceScopeFactory scopes, IOptions<FieldOptions> options, ILogger<AtgPoller> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        using var connection = new ModbusConnection(o.Host, o.AtgPort);
        using var timer = new PeriodicTimer(o.AtgInterval);
        var failures = 0;
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
                var tankCount = Math.Min(12, await db.Tanks.CountAsync(stoppingToken).ConfigureAwait(false));
                if (tankCount == 0)
                {
                    continue;
                }

                var client = await connection.GetAsync(stoppingToken).ConfigureAwait(false);
                var bytes = await client.ReadInputRegistersAsync(RegisterMap.AtgUnit, 0, (ushort)(tankCount * RegisterMap.AtgRegistersPerTank), stoppingToken).ConfigureAwait(false);
                var readings = Enumerable.Range(1, tankCount)
                    .Select(n => RegisterMap.ReadAtg(bytes.Span, n))
                    .Select(r => (r.TankNo, r.LevelMm, r.TemperatureC, r.WaterMm, r.StatusBits, r.Counter))
                    .ToList();
                await scope.ServiceProvider.GetRequiredService<GaugingService>().UpsertAtgAsync(readings, stoppingToken).ConfigureAwait(false);
                failures = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                connection.Reset();
                if (failures++ % 12 == 0)
                {
                    LogFailed(logger, ex.Message);
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ATG 폴링 실패(재시도 중): {Message}")]
    private static partial void LogFailed(ILogger logger, string message);
}
