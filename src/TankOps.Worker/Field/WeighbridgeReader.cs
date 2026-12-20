using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Options;
using TankOps.Application.Trucking;
using TankOps.Domain.Trucking;

namespace TankOps.Worker.Field;

/// <summary>
/// 계근 인디케이터(IF-12) 연속 출력을 읽어 안정값을 판정하고(같은 ST 값 연속 3회, BR-13) 1초마다 계근대 상태로 기록한다.
/// </summary>
internal sealed partial class WeighbridgeReader(IServiceScopeFactory scopes, IOptions<FieldOptions> options, ILogger<WeighbridgeReader> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(o.Host, o.ScalePort, stoppingToken).ConfigureAwait(false);
                using var reader = new StreamReader(tcp.GetStream(), Encoding.ASCII);
                var detector = new StableWeightDetector();
                decimal last = 0;
                decimal? stable = null;
                var lastReport = DateTimeOffset.MinValue;
                LogConnected(logger, o.Host, o.ScalePort);

                while (await reader.ReadLineAsync(stoppingToken).ConfigureAwait(false) is { } line)
                {
                    stable = detector.Push(line);
                    if (ScaleLine.TryParse(line, out var parsed))
                    {
                        last = parsed.Kilograms;
                    }

                    if (DateTimeOffset.UtcNow - lastReport >= TimeSpan.FromSeconds(1))
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<TruckingService>().ObserveScaleAsync(last, stable, detector.ErrorCount, stoppingToken).ConfigureAwait(false);
                        lastReport = DateTimeOffset.UtcNow;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException)
            {
                LogFailed(logger, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "계근 인디케이터 연결 {Host}:{Port}")]
    private static partial void LogConnected(ILogger logger, string host, int port);

    [LoggerMessage(Level = LogLevel.Warning, Message = "계근 인디케이터 연결 실패(5초 후 재시도): {Message}")]
    private static partial void LogFailed(ILogger logger, string message);
}
