using Dapper;
using Microsoft.Data.SqlClient;
using TankOps.Domain.Gauging;
using TankOps.Domain.MasterData;

namespace TankOps.FieldSim;

/// <summary>
/// 시작 시 TankOps DB 에서 탱크·제품·검정표·장부 재고를 읽어 현장 값을 맞춘다(읽기 전용).
/// 연결 문자열이 없으면 기본 탱크 12기로 시작한다. 탱크 번호 = 탱크 코드 순서(1..n) = 레지스터 맵 번호.
/// </summary>
public sealed partial class TankLoader(IConfiguration configuration, SimState state, ILogger<TankLoader> logger)
{
    private sealed record TankRow(int Id, string Code, decimal CapacityL, string? VcfGroup, decimal? RefDensity15, decimal Book);

    private sealed record StrapRow(int TankId, int LevelMm, decimal VolumeL);

    public async Task LoadAsync(CancellationToken ct)
    {
        var cs = configuration.GetConnectionString("tankops");
        List<SimTank> tanks = [];
        if (!string.IsNullOrWhiteSpace(cs))
        {
            for (var attempt = 1; attempt <= 30 && tanks.Count == 0; attempt++)
            {
                try
                {
                    tanks = await ReadAsync(cs, ct).ConfigureAwait(false);
                }
                catch (SqlException ex)
                {
                    LogRetry(logger, attempt, ex.Message);
                    await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                }
            }
        }

        lock (state.Sync)
        {
            state.Tanks.Clear();
            if (tanks.Count > 0)
            {
                state.Tanks.AddRange(tanks);
                state.Source = "TankOps DB 장부";
            }
            else
            {
                for (var i = 1; i <= 12; i++)
                {
                    state.Tanks.Add(new SimTank
                    {
                        No = i, Code = $"T-{100 + i}", Group = VcfGroup.FuelOil, Density15 = 845m,
                        Table = StrappingTable.Create(i, 1, DateOnly.FromDateTime(DateTime.Today), StrappingTable.CylindricalRows(5_000_000m, 20_000)),
                        GsvL = 2_000_000m,
                    });
                }

                state.Source = "기본값(DB 미연결)";
            }
        }

        LogLoaded(logger, state.Tanks.Count, state.Source);
    }

    private static async Task<List<SimTank>> ReadAsync(string cs, CancellationToken ct)
    {
        await using var conn = new SqlConnection(cs);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        var tanks = (await conn.QueryAsync<TankRow>(new CommandDefinition("""
            SELECT t.Id, t.Code, t.CapacityL, p.VcfGroup, p.RefDensity15, COALESCE(SUM(b.Qty), 0) AS Book
            FROM md.Tank t
            LEFT JOIN md.Product p ON p.Id = t.ProductId
            LEFT JOIN inv.InventoryBalance b ON b.TankId = t.Id
            GROUP BY t.Id, t.Code, t.CapacityL, p.VcfGroup, p.RefDensity15
            ORDER BY t.Code
            """, cancellationToken: ct)).ConfigureAwait(false)).ToList();
        var straps = (await conn.QueryAsync<StrapRow>(new CommandDefinition("""
            SELECT s.TankId, r.LevelMm, r.VolumeL
            FROM md.StrappingTable s JOIN md.StrappingRow r ON r.StrappingTableId = s.Id
            WHERE s.IsActive = 1
            ORDER BY s.TankId, r.LevelMm
            """, cancellationToken: ct)).ConfigureAwait(false)).ToLookup(r => r.TankId);

        var random = new Random(20261220);
        return tanks.Select((t, i) =>
        {
            var rows = straps[t.Id].Select(r => (r.LevelMm, r.VolumeL)).ToList();
            var table = rows.Count >= 2
                ? StrappingTable.Create(t.Id, 1, DateOnly.FromDateTime(DateTime.Today), rows)
                : StrappingTable.Create(t.Id, 1, DateOnly.FromDateTime(DateTime.Today), StrappingTable.CylindricalRows(t.CapacityL, 20_000));
            var baseTemp = 15m + Math.Round((decimal)random.NextDouble() * 4m, 1);
            return new SimTank
            {
                No = i + 1, Code = t.Code,
                Group = Enum.TryParse<VcfGroup>(t.VcfGroup, out var g) ? g : VcfGroup.FuelOil,
                Density15 = t.RefDensity15 ?? 845m, Table = table, GsvL = t.Book,
                BaseTemperatureC = baseTemp, TemperatureC = baseTemp,
            };
        }).ToList();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "DB 연결 대기 {Attempt}: {Message}")]
    private static partial void LogRetry(ILogger logger, int attempt, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "현장 탱크 {Count}기 초기화({Source})")]
    private static partial void LogLoaded(ILogger logger, int count, string source);
}
