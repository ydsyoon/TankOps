using System.Net;
using FluentModbus;
using Microsoft.Extensions.Options;
using TankOps.Domain.Field;

namespace TankOps.FieldSim;

/// <summary>
/// ATG(IF-10, Unit 1)와 Bay 제어기(IF-11, Unit 1..n) Modbus TCP 서버. 200 ms 마다 물리 상태를 진행하고 레지스터를 갱신한다.
/// </summary>
public sealed partial class ModbusHost(SimState state, TankLoader loader, IOptions<FieldSimOptions> options, ILogger<ModbusHost> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(200);
    private readonly Random _random = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await loader.LoadAsync(stoppingToken).ConfigureAwait(false);
        var o = options.Value;

        using var atg = new ModbusTcpServer();
        atg.AddUnit(RegisterMap.AtgUnit);
        atg.Start(new IPEndPoint(IPAddress.Any, o.AtgPort));

        using var bays = new ModbusTcpServer();
        lock (state.Sync)
        {
            state.Bays.Clear();
            for (byte unit = 1; unit <= o.BayCount; unit++)
            {
                bays.AddUnit(unit);
                state.Bays.Add(new SimBay { UnitId = unit });
            }
        }

        bays.Start(new IPEndPoint(IPAddress.Any, o.BayPort));
        LogStarted(logger, o.AtgPort, o.BayPort);

        var started = DateTimeOffset.UtcNow;
        using var timer = new PeriodicTimer(Tick);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            var elapsed = (DateTimeOffset.UtcNow - started).TotalSeconds;
            lock (state.Sync)
            {
                StepTanks(elapsed);
                StepBays(bays, o.LoadingRateLps * (decimal)Tick.TotalSeconds);
                lock (atg.Lock)
                {
                    var regs = atg.GetInputRegisterBuffer<byte>(RegisterMap.AtgUnit);
                    foreach (var t in state.Tanks)
                    {
                        RegisterMap.WriteAtg(regs, new AtgReading(t.No, t.LevelMm, t.TemperatureC, t.WaterMm, (t.SensorError ? 0b1000 : 0b0001), t.Counter));
                    }
                }
            }
        }
    }

    /// <summary>온도는 천천히 오르내리고(GSV 보존), 동결되지 않은 탱크는 갱신 카운터를 올린다.</summary>
    private void StepTanks(double elapsedSeconds)
    {
        foreach (var t in state.Tanks)
        {
            if (t.Frozen)
            {
                continue;
            }

            t.TemperatureC = Math.Round(t.BaseTemperatureC + (decimal)(0.3 * Math.Sin(elapsedSeconds / 600.0 + t.No)), 1);
            t.Counter++;
        }
    }

    private void StepBays(ModbusTcpServer server, decimal litersPerTick)
    {
        foreach (var bay in state.Bays)
        {
            BayCommandFrame cmd;
            lock (server.Lock)
            {
                cmd = RegisterMap.DecodeBayCommand(server.GetHoldingRegisterBuffer<byte>(bay.UnitId)[..(RegisterMap.BayCommandCount * 2)]);
            }

            if (cmd.Command == RegisterMap.CmdStart && cmd.BatchId.Length > 0 && cmd.BatchId != bay.ActiveBatchId && cmd.BatchId != bay.CompletedBatchId
                && bay.State is RegisterMap.BayIdle or RegisterMap.BayCompleted)
            {
                var tank = state.Tanks.FirstOrDefault(t => t.No == cmd.TankNo);
                if (tank is null)
                {
                    bay.State = RegisterMap.BayError;
                }
                else
                {
                    bay.State = RegisterMap.BayLoading;
                    bay.ActiveBatchId = cmd.BatchId;
                    bay.TankNo = tank.No;
                    bay.PresetGsvL = cmd.PresetL;
                    bay.DeliveredGsvL = 0;
                    bay.GovL = 0;
                    bay.TemperatureC = tank.TemperatureC;
                    bay.Density15 = tank.Density15;
                    LogLoading(logger, bay.UnitId, cmd.BatchId, tank.Code, cmd.PresetL);
                }
            }
            else if (cmd.Command == RegisterMap.CmdStop && bay.State == RegisterMap.BayLoading)
            {
                bay.State = RegisterMap.BayEmergencyStop;
            }
            else if (cmd.Command == RegisterMap.CmdReset && bay.State is RegisterMap.BayEmergencyStop or RegisterMap.BayError)
            {
                bay.State = RegisterMap.BayIdle;
                bay.ActiveBatchId = null;
            }

            if (bay.State == RegisterMap.BayLoading)
            {
                var tank = state.Tanks.First(t => t.No == bay.TankNo);
                var step = Math.Min(litersPerTick, bay.PresetGsvL - bay.DeliveredGsvL);
                bay.DeliveredGsvL += step;
                tank.GsvL -= step;
                bay.GovL = Math.Round(bay.DeliveredGsvL / tank.Vcf, 0, MidpointRounding.AwayFromZero);
                if (bay.DeliveredGsvL >= bay.PresetGsvL)
                {
                    // 미터 오차(±3 L) 를 얹어 완료
                    bay.GovL += _random.Next(-3, 4);
                    bay.State = RegisterMap.BayCompleted;
                    bay.CompletedBatchId = bay.ActiveBatchId!;
                    bay.LastMassKg = Math.Round(bay.DeliveredGsvL * (bay.Density15 - 1.1m) / 1000m, 0);
                    bay.ActiveBatchId = null;
                }
            }

            lock (server.Lock)
            {
                var input = server.GetInputRegisterBuffer<byte>(bay.UnitId);
                RegisterMap.WriteBayStatus(input.Slice(RegisterMap.BayStatusStart * 2, RegisterMap.BayStatusCount * 2),
                    new BayStatusFrame(bay.State, (uint)Math.Max(0, bay.GovL), bay.TemperatureC, bay.Density15, bay.CompletedBatchId));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Modbus 서버 시작: ATG {AtgPort}, Bay {BayPort}")]
    private static partial void LogStarted(ILogger logger, int atgPort, int bayPort);

    [LoggerMessage(Level = LogLevel.Information, Message = "Bay {Unit} 적재 시작 {BatchId} 탱크 {Tank} 프리셋 {Preset} L")]
    private static partial void LogLoading(ILogger logger, byte unit, string batchId, string tank, uint preset);
}
