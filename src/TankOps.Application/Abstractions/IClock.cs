namespace TankOps.Application.Abstractions;

public interface IClock
{
    DateTimeOffset Now { get; }

    /// <summary>운영일자(한국 표준시 기준 날짜).</summary>
    DateOnly BusinessDate { get; }
}
