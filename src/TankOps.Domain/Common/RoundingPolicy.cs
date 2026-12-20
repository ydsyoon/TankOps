namespace TankOps.Domain.Common;

/// <summary>
/// BR-06 단위·자리수·반올림 규칙의 단일 진입점. 반올림은 계산 마지막 단계에서 한 번만 한다.
/// </summary>
public static class RoundingPolicy
{
    /// <summary>체적(L)과 질량(kg)은 정수, 사사오입.</summary>
    public static decimal Quantity(decimal value) => Math.Round(value, 0, MidpointRounding.AwayFromZero);

    /// <summary>온도 0.1 °C, 사사오입.</summary>
    public static decimal Temperature(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);

    /// <summary>밀도(15°C) 0.1 kg/m³, 사사오입.</summary>
    public static decimal Density(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);

    /// <summary>금액은 원 미만 절사(BR-21). 음수(정정 라인)도 0 방향으로 절사한다.</summary>
    public static decimal Money(decimal value) => Math.Truncate(value);

    /// <summary>값이 이미 정수 리터인지 확인한다(원장에는 반올림된 값만 들어간다).</summary>
    public static bool IsWholeQuantity(decimal value) => value == decimal.Truncate(value);
}
