using TankOps.Application.Abstractions;

namespace TankOps.Infrastructure.Services;

/// <summary>운영일자는 한국 표준시(KST, UTC+9) 기준 날짜.</summary>
public sealed class SystemClock(TimeProvider timeProvider) : IClock
{
    private static readonly TimeSpan Kst = TimeSpan.FromHours(9);

    public DateTimeOffset Now => timeProvider.GetUtcNow().ToOffset(Kst);

    public DateOnly BusinessDate => DateOnly.FromDateTime(Now.DateTime);
}
