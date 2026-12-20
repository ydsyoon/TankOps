using TankOps.Domain.Common;
using TankOps.Domain.MasterData;

namespace TankOps.Domain.Gauging;

public enum GaugeSource
{
    Manual = 1,
    Atg = 2,
}

public enum GaugePurpose
{
    Routine = 1,
    Closing = 2,
    VesselBefore = 3,
    VesselAfter = 4,
}

/// <summary>
/// 탱크 계측 1건과 환산 결과(설계서 §6.1). 계측값은 그대로, 계산값은 마지막에 한 번만 반올림한다(BR-06).
/// TOV(검정표) − FW(수분) = GOV → × VCF = GSV → × (ρ15 − 1.1) = 공기중 질량.
/// </summary>
public sealed class TankGauging
{
    public long Id { get; private set; }
    public int TankId { get; private set; }
    public int ProductId { get; private set; }
    public int StrappingTableId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public DateTimeOffset MeasuredAt { get; private set; }
    public GaugeSource Source { get; private set; }
    public GaugePurpose Purpose { get; private set; }
    public int LevelMm { get; private set; }
    public int WaterMm { get; private set; }
    public decimal TemperatureC { get; private set; }
    public decimal Density15 { get; private set; }
    public ObservedVolume Tov { get; private set; }
    public ObservedVolume FreeWater { get; private set; }
    public ObservedVolume Gov { get; private set; }
    public decimal Vcf { get; private set; }
    public StandardVolume Gsv { get; private set; }
    public Mass MassAir { get; private set; }
    public string MeasuredBy { get; private set; } = null!;
    public string? Memo { get; private set; }

    private TankGauging() { }

    public static TankGauging Measure(
        Tank tank,
        Product product,
        StrappingTable table,
        int levelMm,
        int waterMm,
        Temperature temperature,
        Density15 density,
        GaugeSource source,
        GaugePurpose purpose,
        DateOnly businessDate,
        DateTimeOffset measuredAt,
        string measuredBy,
        string? memo = null)
    {
        ArgumentNullException.ThrowIfNull(tank);
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(table);

        if (table.TankId != tank.Id || !table.IsActive)
        {
            throw new DomainException("STATE", $"탱크 {tank.Code}의 사용 중인 검정표가 아닙니다.");
        }

        if (tank.ProductId is { } p && p != product.Id)
        {
            throw new DomainException("BR-02", $"탱크 {tank.Code}의 제품과 계측 제품이 다릅니다.");
        }

        if (waterMm < 0 || waterMm > levelMm)
        {
            throw new DomainException("VALIDATION", "수분 높이는 0 이상, 액위 이하여야 합니다.");
        }

        var tov = table.VolumeAt(levelMm);
        var fw = waterMm == 0 ? 0m : table.VolumeAt(waterMm);
        var gov = tov - fw;
        var vcf = VcfCalculator.Calculate(product.VcfGroup, density, temperature);
        var gsv = gov * vcf.Value;
        var massAir = gsv * density.InAir / 1000m;

        return new TankGauging
        {
            TankId = tank.Id,
            ProductId = product.Id,
            StrappingTableId = table.Id,
            BusinessDate = businessDate,
            MeasuredAt = measuredAt,
            Source = source,
            Purpose = purpose,
            LevelMm = levelMm,
            WaterMm = waterMm,
            TemperatureC = temperature.Celsius,
            Density15 = density.KgPerM3,
            Tov = new ObservedVolume(RoundingPolicy.Quantity(tov)),
            FreeWater = new ObservedVolume(RoundingPolicy.Quantity(fw)),
            Gov = new ObservedVolume(RoundingPolicy.Quantity(gov)),
            Vcf = vcf.Value,
            Gsv = StandardVolume.FromLiters(RoundingPolicy.Quantity(gsv)),
            MassAir = Mass.FromKilograms(RoundingPolicy.Quantity(massAir)),
            MeasuredBy = Guard.NotBlank(measuredBy, "계측자", 100),
            Memo = string.IsNullOrWhiteSpace(memo) ? null : memo.Trim(),
        };
    }
}

/// <summary>
/// 체적 → 표준체적·질량 환산(배치 결과·계근 대조에 사용). 반올림은 마지막에 한 번(BR-06).
/// </summary>
public static class VolumeConversion
{
    public static (StandardVolume Gsv, Mass MassAir, Vcf Vcf) FromObserved(decimal govL, VcfGroup group, Density15 density, Temperature temperature)
    {
        var vcf = VcfCalculator.Calculate(group, density, temperature);
        var gsv = govL * vcf.Value;
        return (StandardVolume.FromLiters(RoundingPolicy.Quantity(gsv)),
                Mass.FromKilograms(RoundingPolicy.Quantity(gsv * density.InAir / 1000m)),
                vcf);
    }

    /// <summary>표준체적의 공기중 질량.</summary>
    public static Mass MassOf(StandardVolume gsv, Density15 density) =>
        Mass.FromKilograms(RoundingPolicy.Quantity(gsv.Liters * density.InAir / 1000m));
}
