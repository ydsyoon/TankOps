using Microsoft.Extensions.Options;
using TankOps.Application.Trucking;
using TankOps.Domain.Field;

namespace TankOps.Worker.Field;

/// <summary>
/// Bay 제어(IF-11): 적재 지시된 출하표의 프리셋·BatchId·탱크 번호를 쓰고 시작 명령을 보낸 뒤(명령 레지스터는 마지막에),
/// 적재 중인 Bay 상태를 폴링해 완료(BatchId 일치) 결과를 반영한다. 같은 결과를 다시 읽어도 BatchId 로 한 번만 전기된다(BR-17).
/// </summary>
internal sealed partial class BayDispatcher(IServiceScopeFactory scopes, IOptions<FieldOptions> options, ILogger<BayDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        using var connection = new ModbusConnection(o.Host, o.BayPort);
        using var timer = new PeriodicTimer(o.BayInterval);
        var failures = 0;
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var trucking = scope.ServiceProvider.GetRequiredService<TruckingService>();

                var pending = await trucking.GetPendingBayCommandsAsync(stoppingToken).ConfigureAwait(false);
                var loading = await trucking.GetLoadingAsync(stoppingToken).ConfigureAwait(false);
                if (pending.Count == 0 && loading.Count == 0)
                {
                    continue;
                }

                var client = await connection.GetAsync(stoppingToken).ConfigureAwait(false);
                foreach (var cmd in pending)
                {
                    var frame = RegisterMap.EncodeBayCommand(new BayCommandFrame((uint)cmd.PresetL15, 0, cmd.BatchId, (ushort)cmd.TankNo));
                    await client.WriteMultipleRegistersAsync(cmd.UnitId, (ushort)0, frame, stoppingToken).ConfigureAwait(false);
                    await client.WriteMultipleRegistersAsync(cmd.UnitId, (ushort)2, new byte[] { 0, (byte)RegisterMap.CmdStart }, stoppingToken).ConfigureAwait(false);
                    await trucking.MarkBayCommandSentAsync(cmd.TicketId, stoppingToken).ConfigureAwait(false);
                    LogSent(logger, cmd.TicketNo, cmd.UnitId, cmd.BatchId, cmd.PresetL15);
                }

                foreach (var t in loading)
                {
                    var bytes = await client.ReadInputRegistersAsync(t.UnitId, RegisterMap.BayStatusStart, RegisterMap.BayStatusCount, stoppingToken).ConfigureAwait(false);
                    var status = RegisterMap.ReadBayStatus(bytes.Span);
                    if (status.State == RegisterMap.BayCompleted && status.CompletedBatchId == t.BatchId)
                    {
                        var applied = await trucking.RecordBatchResultAsync(t.TicketId, new BatchResult(status.CompletedBatchId, status.GovL, status.TemperatureC, status.Density15), stoppingToken).ConfigureAwait(false);
                        if (applied)
                        {
                            LogCompleted(logger, t.TicketNo, status.GovL, status.TemperatureC);
                        }
                    }
                    else if (status.State is RegisterMap.BayEmergencyStop or RegisterMap.BayError)
                    {
                        LogAlarm(logger, t.TicketNo, t.UnitId, status.State);
                    }
                }

                failures = 0;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                connection.Reset();
                if (failures++ % 30 == 0)
                {
                    LogFailed(logger, ex.Message);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Bay 명령 {TicketNo} → Unit {Unit} {BatchId} 프리셋 {Preset} L")]
    private static partial void LogSent(ILogger logger, string ticketNo, byte unit, string batchId, decimal preset);

    [LoggerMessage(Level = LogLevel.Information, Message = "적재 완료 {TicketNo}: GOV {Gov} L, {Temperature} ℃")]
    private static partial void LogCompleted(ILogger logger, string ticketNo, uint gov, decimal temperature);

    [LoggerMessage(Level = LogLevel.Error, Message = "Bay 경보 {TicketNo} Unit {Unit} 상태 {State} — 현장 확인 필요")]
    private static partial void LogAlarm(ILogger logger, string ticketNo, byte unit, ushort state);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Bay 통신 실패(재시도 중): {Message}")]
    private static partial void LogFailed(ILogger logger, string message);
}
