namespace TankOps.Domain.Common;

/// <summary>관측체적(GOV/TOV, 리터, 정수). 표준체적과 섞이지 않도록 별도 타입(설계서 §5.2).</summary>
public readonly record struct ObservedVolume
{
    public decimal Liters { get; }

    public ObservedVolume(decimal liters)
    {
        if (!RoundingPolicy.IsWholeQuantity(liters))
        {
            throw new DomainException("BR-06", $"관측체적은 정수 리터여야 합니다: {liters}");
        }

        Liters = liters;
    }

    public override string ToString() => $"{Liters:N0} L";
}

/// <summary>온도(°C, 0.1 단위). 허용 범위 −50~150 °C.</summary>
public readonly record struct Temperature
{
    public const decimal Min = -50m;
    public const decimal Max = 150m;

    public decimal Celsius { get; }

    public Temperature(decimal celsius)
    {
        var rounded = RoundingPolicy.Temperature(celsius);
        if (rounded is < Min or > Max)
        {
            throw new DomainException("BR-15", $"온도 {celsius} °C는 허용 범위({Min}~{Max})를 벗어났습니다.");
        }

        Celsius = rounded;
    }

    public override string ToString() => $"{Celsius:0.0} °C";
}

/// <summary>15°C 기준 밀도(kg/m³, 0.1 단위).</summary>
public readonly record struct Density15
{
    public decimal KgPerM3 { get; }

    public Density15(decimal kgPerM3)
    {
        var rounded = RoundingPolicy.Density(kgPerM3);
        if (rounded is < 500m or > 1200m)
        {
            throw new DomainException("BR-15", $"밀도 {kgPerM3} kg/m³는 허용 범위(500~1200)를 벗어났습니다.");
        }

        KgPerM3 = rounded;
    }

    /// <summary>공기중 질량 환산 밀도(진공중 밀도 − 1.1 kg/m³, 설계서 §6.1).</summary>
    public decimal InAir => KgPerM3 - 1.1m;

    public override string ToString() => $"{KgPerM3:0.0} kg/m³";
}

/// <summary>체적 환산 계수(소수 5자리). ADR-0006: 계산은 VcfCalculator 내부 double, 결과는 decimal.</summary>
public readonly record struct Vcf
{
    public const int Decimals = 5;

    public decimal Value { get; }

    public Vcf(decimal value)
    {
        if (value is <= 0.8m or >= 1.2m)
        {
            throw new DomainException("BR-15", $"VCF {value}는 정상 범위(0.8~1.2)를 벗어났습니다.");
        }

        Value = Math.Round(value, Decimals, MidpointRounding.AwayFromZero);
    }

    public override string ToString() => Value.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
}
