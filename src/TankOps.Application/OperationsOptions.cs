namespace TankOps.Application;

/// <summary>운영 설정(가정값, docs/business-rules.md). 설정 섹션 "Operations" 에서 바꿀 수 있다.</summary>
public sealed class OperationsOptions
{
    /// <summary>입고 후 정치 시간(BR-02b).</summary>
    public TimeSpan SettlingTime { get; set; } = TimeSpan.FromHours(2);

    /// <summary>계근-미터 대조 허용치 %(BR-05).</summary>
    public decimal ShipmentTolerancePct { get; set; } = 0.30m;

    /// <summary>선박 서류 수량 대비 클레임 허용치 %(BR-19).</summary>
    public decimal VesselClaimTolerancePct { get; set; } = 0.50m;

    /// <summary>ATG Stale 판정 시간(BR-18).</summary>
    public TimeSpan AtgStaleAfter { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>계근 안정값 유효 시간(BR-13).</summary>
    public TimeSpan ScaleStableMaxAge { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>계근대 ID(현장 1대 가정).</summary>
    public string ScaleId { get; set; } = "WB-1";
}
