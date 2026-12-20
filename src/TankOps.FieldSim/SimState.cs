using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.MasterData;

namespace TankOps.FieldSim;

public sealed class FieldSimOptions
{
    public int AtgPort { get; set; } = 5020;
    public int BayPort { get; set; } = 5021;
    public int ScalePort { get; set; } = 5030;
    public int BayCount { get; set; } = 4;
    public decimal LoadingRateLps { get; set; } = 2500;
}

/// <summary>시뮬레이션 탱크: 표준 체적(GSV)을 보존하고 온도에 따라 관측 체적·액위가 변한다.</summary>
public sealed class SimTank
{
    public required int No { get; init; }
    public required string Code { get; init; }
    public required VcfGroup Group { get; init; }
    public required decimal Density15 { get; init; }
    public required StrappingTable Table { get; init; }
    public decimal GsvL { get; set; }
    public decimal BaseTemperatureC { get; set; } = 15m;
    public decimal TemperatureC { get; set; } = 15m;
    public int WaterMm { get; set; }
    public bool Frozen { get; set; }
    public bool SensorError { get; set; }
    public long Counter { get; set; }

    public int LevelMm
    {
        get
        {
            var vcf = VcfCalculator.Calculate(Group, new Density15(Density15), new Temperature(TemperatureC)).Value;
            var tov = GsvL / vcf + Table.VolumeAt(Math.Min(WaterMm, Table.MaxLevelMm));
            return Table.LevelFor(Math.Clamp(tov, Table.Rows[0].VolumeL, Table.Rows[^1].VolumeL));
        }
    }

    public decimal Vcf => VcfCalculator.Calculate(Group, new Density15(Density15), new Temperature(TemperatureC)).Value;
}

public sealed class SimBay
{
    public required byte UnitId { get; init; }
    public ushort State { get; set; }
    public string? ActiveBatchId { get; set; }
    public int TankNo { get; set; }
    public decimal PresetGsvL { get; set; }
    public decimal DeliveredGsvL { get; set; }
    public decimal GovL { get; set; }
    public decimal TemperatureC { get; set; }
    public decimal Density15 { get; set; }
    public string CompletedBatchId { get; set; } = "";
    public decimal LastMassKg { get; set; }
}

/// <summary>현장 전체 상태(스레드 간 공유, <see cref="Sync"/> 로 잠근다).</summary>
public sealed class SimState
{
    public object Sync { get; } = new();
    public List<SimTank> Tanks { get; } = [];
    public List<SimBay> Bays { get; } = [];
    public decimal ScaleTargetKg { get; set; }
    public int ScaleSettleTicks { get; set; }
    public string Source { get; set; } = "기본값";
}
