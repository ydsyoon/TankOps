namespace TankOps.Domain.Common;

/// <summary>
/// 15°C 표준체적(GSV, 리터). 관측체적과 섞이지 않도록 별도 타입으로 둔다(설계서 §5.2).
/// 원장·예약·오더 수량은 모두 이 타입이며 정수 리터만 허용한다(BR-06).
/// </summary>
public readonly record struct StandardVolume : IComparable<StandardVolume>
{
    public static readonly StandardVolume Zero = new(0m);

    public decimal Liters { get; }

    public StandardVolume(decimal liters)
    {
        if (!RoundingPolicy.IsWholeQuantity(liters))
        {
            throw new DomainException("BR-06", $"표준체적은 정수 리터여야 합니다: {liters}");
        }

        Liters = liters;
    }

    public static StandardVolume FromLiters(decimal liters) => new(liters);

    public bool IsNegative => Liters < 0;

    public static StandardVolume operator +(StandardVolume a, StandardVolume b) => new(a.Liters + b.Liters);
    public static StandardVolume operator -(StandardVolume a, StandardVolume b) => new(a.Liters - b.Liters);
    public static StandardVolume operator -(StandardVolume a) => new(-a.Liters);
    public static bool operator <(StandardVolume a, StandardVolume b) => a.Liters < b.Liters;
    public static bool operator >(StandardVolume a, StandardVolume b) => a.Liters > b.Liters;
    public static bool operator <=(StandardVolume a, StandardVolume b) => a.Liters <= b.Liters;
    public static bool operator >=(StandardVolume a, StandardVolume b) => a.Liters >= b.Liters;

    public static StandardVolume Min(StandardVolume a, StandardVolume b) => a <= b ? a : b;

    public int CompareTo(StandardVolume other) => Liters.CompareTo(other.Liters);

    public override string ToString() => $"{Liters:N0} L15";
}

/// <summary>질량(kg, 공기중). 정수 kg 만 허용(BR-06).</summary>
public readonly record struct Mass
{
    public static readonly Mass Zero = new(0m);

    public decimal Kilograms { get; }

    public Mass(decimal kilograms)
    {
        if (!RoundingPolicy.IsWholeQuantity(kilograms))
        {
            throw new DomainException("BR-06", $"질량은 정수 kg 이어야 합니다: {kilograms}");
        }

        Kilograms = kilograms;
    }

    public static Mass FromKilograms(decimal kilograms) => new(kilograms);

    public static Mass operator +(Mass a, Mass b) => new(a.Kilograms + b.Kilograms);
    public static Mass operator -(Mass a, Mass b) => new(a.Kilograms - b.Kilograms);
    public static Mass operator -(Mass a) => new(-a.Kilograms);

    public override string ToString() => $"{Kilograms:N0} kg";
}
