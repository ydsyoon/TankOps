using Quartz;
using TankOps.Application.Abstractions;

namespace TankOps.Worker.Jobs;

/// <summary>
/// 원장 검산(BR-14b)을 주기적으로 실행해 불일치를 마감 전에 조기 발견한다.
/// 불일치는 Error 로그(→ OpenTelemetry → 대시보드 알람)로 남긴다.
/// </summary>
[DisallowConcurrentExecution]
public sealed partial class LedgerVerificationJob(ILedgerVerifier verifier, ILogger<LedgerVerificationJob> logger) : IJob
{
    public static readonly JobKey Key = new("ledger-verification", "inventory");

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        var mismatches = await verifier.VerifyAsync(cancellationToken).ConfigureAwait(false);
        if (mismatches.Count == 0)
        {
            LogOk(logger);
            return;
        }

        foreach (var m in mismatches)
        {
            LogMismatch(logger, m.Scope, m.OwnerId, m.KeyId, m.LedgerQty, m.BalanceQty);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "원장 검산 정상")]
    private static partial void LogOk(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "원장 검산 불일치: {Scope} 화주 {OwnerId} 키 {KeyId} 원장 {LedgerQty} 잔액 {BalanceQty}")]
    private static partial void LogMismatch(ILogger logger, string scope, int ownerId, int keyId, decimal ledgerQty, decimal balanceQty);
}
