namespace TankOps.Application.Abstractions;

public sealed record LedgerMismatch(string Scope, int OwnerId, int KeyId, decimal LedgerQty, decimal BalanceQty);

/// <summary>BR-14b 원장 합 = 잔액 검산(저장 프로시저 inv.usp_Ledger_Verify).</summary>
public interface ILedgerVerifier
{
    Task<IReadOnlyList<LedgerMismatch>> VerifyAsync(CancellationToken cancellationToken = default);
}
