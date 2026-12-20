using Quartz;
using TankOps.Application.Integration;

namespace TankOps.Worker.Jobs;

/// <summary>Outbox 송신(FR-63): 몇 초마다 송신 대상을 잠그고(UPDLOCK·READPAST) 보낸다. Worker 를 여러 개 띄워도 같은 메시지를 동시에 보내지 않는다.</summary>
[DisallowConcurrentExecution]
public sealed partial class OutboxDispatchJob(OutboxService outbox, ILogger<OutboxDispatchJob> logger) : IJob
{
    public static readonly JobKey Key = new("outbox-dispatch", "integration");

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var result = await outbox.DispatchAsync(50, cancellationToken).ConfigureAwait(false);
        if (result.Sent + result.Retrying + result.DeadLettered > 0)
        {
            LogResult(logger, result.Sent, result.Retrying, result.DeadLettered);
        }

        if (result.DeadLettered > 0)
        {
            LogDeadLetter(logger, result.DeadLettered);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox 송신: 성공 {Sent}, 재시도 {Retrying}, DeadLetter {Dead}")]
    private static partial void LogResult(ILogger logger, int sent, int retrying, int dead);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox DeadLetter {Count}건 — ERP 연계 화면에서 확인·재송신 필요")]
    private static partial void LogDeadLetter(ILogger logger, int count);
}
