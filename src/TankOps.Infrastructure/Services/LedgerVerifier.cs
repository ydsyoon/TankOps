using System.Data;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TankOps.Application.Abstractions;
using TankOps.Infrastructure.Persistence;

namespace TankOps.Infrastructure.Services;

/// <summary>BR-14b 검산 저장 프로시저를 Dapper 로 호출한다(ADR-0003: 집계는 SP + Dapper).</summary>
internal sealed class LedgerVerifier(TankOpsDbContext db) : ILedgerVerifier
{
    public async Task<IReadOnlyList<LedgerMismatch>> VerifyAsync(CancellationToken cancellationToken = default)
    {
        var connection = db.Database.GetDbConnection();
        var command = new CommandDefinition(
            "inv.usp_Ledger_Verify",
            commandType: CommandType.StoredProcedure,
            transaction: db.Database.CurrentTransaction?.GetDbTransaction(),
            cancellationToken: cancellationToken);
        var rows = await connection.QueryAsync<LedgerMismatch>(command).ConfigureAwait(false);
        return rows.ToList();
    }
}
