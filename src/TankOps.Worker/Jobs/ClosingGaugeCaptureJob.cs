using Quartz;
using TankOps.Application.Abstractions;
using TankOps.Application.Gauging;

namespace TankOps.Worker.Jobs;

/// <summary>
/// 자정 직후 전 운영일자의 마감 계측을 ATG 값으로 확정한다(새 운영일자 거래가 생기기 전 값 = 전일 마감 시점 값).
/// Stale 이거나 이미 당일 거래가 있는 탱크는 건너뛰고 로그로 남긴다(수기 계측 대상).
/// </summary>
[DisallowConcurrentExecution]
public sealed partial class ClosingGaugeCaptureJob(GaugingService gauging, IClock clock, ILogger<ClosingGaugeCaptureJob> logger) : IJob
{
    public static readonly JobKey Key = new("closing-gauge-capture", "closing");

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var date = clock.BusinessDate.AddDays(-1);
        foreach (var message in await gauging.CaptureClosingForAllAsync(date, cancellationToken).ConfigureAwait(false))
        {
            LogResult(logger, date, message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "마감 계측 {Date}: {Message}")]
    private static partial void LogResult(ILogger logger, DateOnly date, string message);
}
