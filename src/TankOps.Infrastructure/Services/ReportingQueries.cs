using System.Data;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using TankOps.Application.Abstractions;
using TankOps.Infrastructure.Persistence;

namespace TankOps.Infrastructure.Services;

/// <summary>집계 조회(ADR-0003). EF 연결·트랜잭션을 그대로 써서 같은 트랜잭션 안에서도 일관되게 읽는다.</summary>
internal sealed class ReportingQueries(TankOpsDbContext db) : IReportingQueries
{
    public async Task<IReadOnlyList<BookPosition>> BookAsOfAsync(DateOnly asOf, CancellationToken ct = default)
    {
        const string sql = """
            SELECT OwnerId, TankId, ProductId, SUM(Qty) AS QtyL15, SUM(MassKg) AS MassKg
            FROM inv.LedgerEntry
            WHERE BusinessDate <= @asOf
            GROUP BY OwnerId, TankId, ProductId
            HAVING SUM(Qty) <> 0 OR SUM(MassKg) <> 0
            """;
        return await QueryAsync<BookPosition>(sql, new { asOf = asOf.ToDateTime(TimeOnly.MinValue) }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 수불부: 역분개는 원거래 유형 칸에 음수로 넣는다(입고 정정은 입고 칸에서 빠짐).
    /// </summary>
    public async Task<IReadOnlyList<StatementRow>> StatementAsync(DateOnly fromDate, DateOnly toDate, int? ownerId, CancellationToken ct = default)
    {
        const string sql = """
            WITH E AS (
                SELECT e.OwnerId, e.ProductId, e.BusinessDate, e.Qty, e.MassKg,
                       CASE WHEN e.TxnType = 'Reversal' THEN o.TxnType ELSE e.TxnType END AS Kind
                FROM inv.LedgerEntry AS e
                LEFT JOIN inv.LedgerEntry AS o ON o.Id = e.ReversalOfEntryId
                WHERE e.BusinessDate <= @to AND (@ownerId IS NULL OR e.OwnerId = @ownerId)
            )
            SELECT OwnerId, ProductId,
                   SUM(CASE WHEN BusinessDate < @from THEN Qty ELSE 0 END) AS OpeningL15,
                   SUM(CASE WHEN BusinessDate >= @from AND Kind = 'Receipt' THEN Qty ELSE 0 END) AS ReceiptL15,
                   SUM(CASE WHEN BusinessDate >= @from AND Kind = 'Shipment' THEN Qty ELSE 0 END) AS ShipmentL15,
                   SUM(CASE WHEN BusinessDate >= @from AND Kind IN ('TransferIn', 'TransferOut') THEN Qty ELSE 0 END) AS TransferL15,
                   SUM(CASE WHEN BusinessDate >= @from AND Kind = 'GainLoss' THEN Qty ELSE 0 END) AS GainLossL15,
                   SUM(CASE WHEN BusinessDate >= @from AND Kind = 'Adjustment' THEN Qty ELSE 0 END) AS AdjustmentL15,
                   SUM(Qty) AS ClosingL15,
                   SUM(MassKg) AS ClosingMassKg
            FROM E
            GROUP BY OwnerId, ProductId
            HAVING SUM(Qty) <> 0 OR SUM(CASE WHEN BusinessDate >= @from THEN 1 ELSE 0 END) > 0
            """;
        return await QueryAsync<StatementRow>(sql, new
        {
            from = fromDate.ToDateTime(TimeOnly.MinValue),
            to = toDate.ToDateTime(TimeOnly.MinValue),
            ownerId,
        }, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SettlementCalcRow>> SettlementBySpAsync(int ownerId, int year, int month, CancellationToken ct = default)
    {
        var connection = db.Database.GetDbConnection();
        var command = new CommandDefinition("stl.usp_Settlement_Calculate", new { OwnerId = ownerId, Year = year, Month = month },
            transaction: db.Database.CurrentTransaction?.GetDbTransaction(), commandType: CommandType.StoredProcedure, cancellationToken: ct);
        return (await connection.QueryAsync<SettlementCalcRow>(command).ConfigureAwait(false)).ToList();
    }

    public async Task<bool> HasEntriesAfterAsync(int tankId, DateOnly afterDate, CancellationToken ct = default)
    {
        var connection = db.Database.GetDbConnection();
        var command = new CommandDefinition(
            "SELECT CASE WHEN EXISTS (SELECT 1 FROM inv.LedgerEntry WHERE TankId = @tankId AND BusinessDate > @d) THEN 1 ELSE 0 END",
            new { tankId, d = afterDate.ToDateTime(TimeOnly.MinValue) },
            transaction: db.Database.CurrentTransaction?.GetDbTransaction(), cancellationToken: ct);
        return await connection.ExecuteScalarAsync<int>(command).ConfigureAwait(false) == 1;
    }

    private async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object args, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        var command = new CommandDefinition(sql, args, transaction: db.Database.CurrentTransaction?.GetDbTransaction(), cancellationToken: ct);
        return (await connection.QueryAsync<T>(command).ConfigureAwait(false)).ToList();
    }
}
