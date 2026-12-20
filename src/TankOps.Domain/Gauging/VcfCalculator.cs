using TankOps.Domain.Common;
using TankOps.Domain.MasterData;

namespace TankOps.Domain.Gauging;

/// <summary>
/// 체적 환산 계수(VCF, 15°C 기준) 계산. ADR-0006.
/// <para>
/// 식: ΔT = t − 15, α15 = K0/ρ15² + K1/ρ15 (전이 구간은 α15 = A + B/ρ15²),
/// VCF = exp(−α15·ΔT·(1 + 0.8·α15·ΔT)). 1980 Petroleum Measurement Tables(ASTM D1250-80 / API 2540)
/// Table 54A(원유)·54B(제품)·54D(윤활유)의 계산식이다.
/// </para>
/// <para>
/// 단순화(docs/business-rules.md §5 가정): API MPMS 11.1(2004)의 60°F 경유 변환·압력 보정·중간 자리수 처리는
/// 구현하지 않았다. 계수는 아래 <see cref="Bands"/> 한 곳에 두고, 운영 전 정식 표준 문서로 대조해야 한다.
/// </para>
/// </summary>
public static class VcfCalculator
{
    public const decimal BaseTemperature = 15m;

    /// <summary>제품군별 적용 밀도 범위와 계수(1980 Table 54 계수).</summary>
    public static readonly IReadOnlyList<VcfBand> Bands =
    [
        new(VcfGroup.CrudeOil, 610.5m, 1075.0m, K0: 613.9723m, K1: 0m),
        new(VcfGroup.Gasoline, 653.0m, 770.5m, K0: 346.4228m, K1: 0.4388m),
        new(VcfGroup.TransitionZone, 770.5m, 787.5m, A: -0.00336312m, B: 2680.3206m),
        new(VcfGroup.JetFuel, 787.5m, 839.0m, K0: 594.5418m, K1: 0m),
        new(VcfGroup.FuelOil, 839.0m, 1075.0m, K0: 186.9696m, K1: 0.4862m),
        new(VcfGroup.LubricatingOil, 800.0m, 1164.0m, K0: 0m, K1: 0.6278m),
    ];

    /// <summary>환산 가능한 관측 온도 범위(°C).</summary>
    public const decimal MinTemperature = -18m;
    public const decimal MaxTemperature = 150m;

    public static VcfBand BandFor(VcfGroup group) => Bands.Single(b => b.Group == group);

    /// <summary>제품 밀도에 맞는 제품군(Table 54B는 밀도로 구간을 정한다). 기준정보 등록 시 안내용.</summary>
    public static VcfGroup? SuggestRefinedGroup(Density15 density) =>
        Bands.Where(b => b.Group is VcfGroup.Gasoline or VcfGroup.TransitionZone or VcfGroup.JetFuel or VcfGroup.FuelOil)
            .FirstOrDefault(b => b.Contains(density.KgPerM3))?.Group;

    /// <summary>열팽창 계수 α15 (1/°C). 단계별 검증을 위해 공개한다(ADR-0006 결과 항목).</summary>
    public static double Alpha(VcfGroup group, Density15 density)
    {
        var band = BandFor(group);
        EnsureInRange(band, density);
        var rho = (double)density.KgPerM3;
        return band.Group == VcfGroup.TransitionZone
            ? (double)band.A + ((double)band.B / (rho * rho))
            : ((double)band.K0 / (rho * rho)) + ((double)band.K1 / rho);
    }

    /// <summary>BR-15: 범위 밖 밀도·온도는 환산하지 않는다.</summary>
    public static Vcf Calculate(VcfGroup group, Density15 density, Temperature temperature)
    {
        if (temperature.Celsius is < MinTemperature or > MaxTemperature)
        {
            throw new DomainException("BR-15", $"관측 온도 {temperature}는 환산 범위({MinTemperature}~{MaxTemperature} °C)를 벗어났습니다.");
        }

        var alpha = Alpha(group, density);
        var dt = (double)(temperature.Celsius - BaseTemperature);
        var vcf = Math.Exp(-alpha * dt * (1.0 + (0.8 * alpha * dt)));
        return new Vcf(Math.Round((decimal)vcf, Vcf.Decimals, MidpointRounding.AwayFromZero));
    }

    private static void EnsureInRange(VcfBand band, Density15 density)
    {
        if (!band.Contains(density.KgPerM3))
        {
            throw new DomainException(
                "BR-15",
                $"밀도 {density}는 제품군 {band.Group}의 적용 범위({band.MinDensity}~{band.MaxDensity} kg/m³) 밖이라 환산할 수 없습니다.");
        }
    }
}

/// <summary>제품군 구간. 밀도 범위는 [Min, Max) 이며 범위 최상단 구간(연료유·원유·윤활유)은 Max 를 포함한다.</summary>
/// 계수는 표에 적힌 10진 값 그대로 decimal 로 두고, 지수 계산 직전에만 double 로 바꾼다.
public sealed record VcfBand(VcfGroup Group, decimal MinDensity, decimal MaxDensity, decimal K0 = 0, decimal K1 = 0, decimal A = 0, decimal B = 0)
{
    public bool Contains(decimal density)
    {
        var upperInclusive = Group is VcfGroup.FuelOil or VcfGroup.CrudeOil or VcfGroup.LubricatingOil;
        return density >= MinDensity && (upperInclusive ? density <= MaxDensity : density < MaxDensity);
    }
}
