using TankOps.Domain.Common;

namespace TankOps.Domain.Trucking;

/// <summary>
/// BR-04 프리셋 수량 = min(오더 잔량, (최대 총중량 − 공차) 를 체적 환산한 값, 구획 용량 합).
/// 출하 제어기는 온도 보정 체적(L@15°C) 프리셋을 지원한다고 가정한다(interface-spec IF-11).
/// </summary>
public static class PresetCalculator
{
    public static StandardVolume Calculate(StandardVolume orderRemaining, decimal maxGrossKg, decimal tareKg, decimal compartmentCapacityL, Density15 density)
    {
        if (tareKg <= 0 || tareKg >= maxGrossKg)
        {
            throw new DomainException("BR-04", $"공차 중량 {tareKg:N0} kg 이 올바르지 않습니다(최대 총중량 {maxGrossKg:N0} kg).");
        }

        var byWeight = decimal.Floor((maxGrossKg - tareKg) * 1000m / density.InAir);
        var byCompartment = decimal.Floor(compartmentCapacityL);
        var preset = Math.Min(orderRemaining.Liters, Math.Min(byWeight, byCompartment));
        if (preset <= 0)
        {
            throw new DomainException("BR-04", "적재 가능한 수량이 없습니다(오더 잔량·적재 한도 확인).");
        }

        return StandardVolume.FromLiters(preset);
    }
}
