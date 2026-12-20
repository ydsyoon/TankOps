using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Options;
using TankOps.Domain.Trucking;

namespace TankOps.FieldSim;

/// <summary>
/// 계근 인디케이터(IF-12): 접속한 클라이언트마다 초당 5행 "ST,GS,+0025260kg\r\n" 형식으로 보낸다.
/// 목표 중량이 바뀌면 몇 행은 흔들리는 값(US)을 보내고 안정(ST)된다. 60 t 초과는 OL.
/// </summary>
public sealed partial class ScaleServer(SimState state, IOptions<FieldSimOptions> options, ILogger<ScaleServer> logger) : BackgroundService
{
    private decimal _current;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = new TcpListener(IPAddress.Any, options.Value.ScalePort);
        listener.Start();
        LogStarted(logger, options.Value.ScalePort);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stoppingToken).ConfigureAwait(false);
                _ = StreamAsync(client, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            listener.Stop();
        }
    }

    private async Task StreamAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            var stream = client.GetStream();
            var random = new Random();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(200));
            try
            {
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    var line = NextLine(random);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"), ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
            {
                // 클라이언트 끊김
            }
        }
    }

    private string NextLine(Random random)
    {
        decimal target;
        bool settling;
        lock (state.Sync)
        {
            target = state.ScaleTargetKg;
            settling = state.ScaleSettleTicks > 0;
            if (settling)
            {
                state.ScaleSettleTicks--;
            }
        }

        if (target > 60_000m)
        {
            return "OL,GS,+9999999kg";
        }

        if (settling)
        {
            _current = Math.Round(target + random.Next(-120, 121), 0);
            return new ScaleLine(ScaleStatus.Unstable, true, Math.Max(0, _current)).Format();
        }

        _current = target;
        return new ScaleLine(ScaleStatus.Stable, true, target).Format();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "계근 인디케이터 TCP 시작: {Port}")]
    private static partial void LogStarted(ILogger logger, int port);
}
