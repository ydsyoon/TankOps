using System.Globalization;
using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Common;
using TankOps.Domain.Field;
using TankOps.Domain.Gauging;

namespace TankOps.Application.Gauging;

public sealed record ManualGaugeCommand(string TankCode, int LevelMm, int WaterMm, decimal TemperatureC, decimal? Density15, GaugePurpose Purpose, DateOnly? BusinessDate, string? Memo);

public sealed record GaugingDto(long Id, string TankCode, string ProductCode, DateOnly BusinessDate, DateTimeOffset MeasuredAt, GaugeSource Source, GaugePurpose Purpose,
    int LevelMm, int WaterMm, decimal TemperatureC, decimal Density15, decimal TovL, decimal FreeWaterL, decimal GovL, decimal Vcf, decimal GsvL15, decimal MassAirKg, string MeasuredBy);

public sealed record AtgStatusDto(int TankId, string TankCode, string? ProductCode, int LevelMm, decimal TemperatureC, int WaterMm, int StatusBits, long Counter, DateTimeOffset ReadAt, DateTimeOffset CounterChangedAt, bool IsStale, decimal? GsvL15, decimal BookL15);

public sealed record StrappingDto(int Id, string TankCode, int Version, DateOnly EffectiveFrom, bool IsActive, int RowCount, int MaxLevelMm, decimal MaxVolumeL, string? Source);

/// <summary>탱크 계측·환산(FR-22), 검정표 관리(FR-03), ATG 상태(BR-18).</summary>
public sealed class GaugingService(IAppDbContext db, IClock clock, ICurrentUser user, OperationsOptions options, IReportingQueries reporting)
{
    /// <summary>수기 계측 입력. 밀도를 비우면 제품 기준 밀도를 쓴다.</summary>
    public async Task<GaugingDto> RecordManualAsync(ManualGaugeCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        user.EnsureRole("계측을 입력할 권한이 없습니다.", Roles.Operator, Roles.Admin, Roles.Supervisor);
        var gauging = await MeasureAsync(cmd.TankCode, cmd.LevelMm, cmd.WaterMm, cmd.TemperatureC, cmd.Density15, GaugeSource.Manual, cmd.Purpose,
            cmd.BusinessDate ?? clock.BusinessDate, cmd.Memo, ct).ConfigureAwait(false);
        db.TankGaugings.Add(gauging);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return (await ListAsync(gauging.BusinessDate, gauging.BusinessDate, ct).ConfigureAwait(false)).Single(g => g.Id == gauging.Id);
    }

    /// <summary>
    /// ATG 최신값으로 계측 기록(BR-18: Stale 이면 거절). 마감 계측(Closing)을 과거 일자로 남길 때는
    /// 그 일자 이후 원장이 없는 탱크만 허용한다(지금 값 = 그 일자 마감 시점 값이어야 하므로).
    /// </summary>
    public async Task<GaugingDto> CaptureFromAtgAsync(string tankCode, GaugePurpose purpose, DateOnly? businessDate, CancellationToken ct = default)
    {
        user.EnsureRole("계측을 확정할 권한이 없습니다.", Roles.Operator, Roles.Admin, Roles.Supervisor);
        var gauging = await CaptureCoreAsync(tankCode, purpose, businessDate ?? clock.BusinessDate, ct).ConfigureAwait(false);
        db.TankGaugings.Add(gauging);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return (await ListAsync(gauging.BusinessDate, gauging.BusinessDate, ct).ConfigureAwait(false)).Single(g => g.Id == gauging.Id);
    }

    /// <summary>모든 탱크의 마감 계측을 ATG 값으로 확정(Stale·검정표 없음·이후 원장 있음은 건너뛰고 사유를 돌려준다).</summary>
    public async Task<IReadOnlyList<string>> CaptureClosingForAllAsync(DateOnly businessDate, CancellationToken ct = default)
    {
        user.EnsureRole("마감 계측을 확정할 권한이 없습니다.", Roles.Operator, Roles.Admin, Roles.Supervisor);
        var messages = new List<string>();
        var tanks = await db.Tanks.AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct).ConfigureAwait(false);
        foreach (var tank in tanks.Where(t => t.ProductId is not null))
        {
            try
            {
                db.TankGaugings.Add(await CaptureCoreAsync(tank.Code, GaugePurpose.Closing, businessDate, ct).ConfigureAwait(false));
                messages.Add($"{tank.Code}: 확정");
            }
            catch (DomainException ex)
            {
                messages.Add($"{tank.Code}: [{ex.Code}] {ex.Message}");
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return messages;
    }

    internal Task<TankGauging> ManualCoreAsync(ManualGaugeCommand cmd, CancellationToken ct) =>
        MeasureAsync(cmd.TankCode, cmd.LevelMm, cmd.WaterMm, cmd.TemperatureC, cmd.Density15, GaugeSource.Manual, cmd.Purpose, cmd.BusinessDate ?? clock.BusinessDate, cmd.Memo, ct);

    internal async Task<TankGauging> CaptureCoreAsync(string tankCode, GaugePurpose purpose, DateOnly businessDate, CancellationToken ct)
    {
        var tank = await db.TankByCodeAsync(tankCode, ct).ConfigureAwait(false);
        var snapshot = await db.AtgSnapshots.AsNoTracking().SingleOrDefaultAsync(s => s.TankId == tank.Id, ct).ConfigureAwait(false)
            ?? throw new DomainException("BR-18", $"탱크 {tank.Code}의 ATG 값이 없습니다. 수기 계측을 입력하세요.");
        snapshot.EnsureUsable(clock.Now, options.AtgStaleAfter);

        if (businessDate < clock.BusinessDate && await reporting.HasEntriesAfterAsync(tank.Id, businessDate, ct).ConfigureAwait(false))
        {
            throw new DomainException("BR-18", $"탱크 {tank.Code}에는 {businessDate:yyyy-MM-dd} 이후 거래가 있어 현재 ATG 값을 그 일자 마감 계측으로 쓸 수 없습니다. 수기 계측을 입력하세요.");
        }

        return await MeasureAsync(tank.Code, snapshot.LevelMm, snapshot.WaterMm, snapshot.TemperatureC, null, GaugeSource.Atg, purpose, businessDate, $"ATG #{snapshot.Counter}", ct).ConfigureAwait(false);
    }

    private async Task<TankGauging> MeasureAsync(string tankCode, int levelMm, int waterMm, decimal temperatureC, decimal? density15, GaugeSource source, GaugePurpose purpose, DateOnly businessDate, string? memo, CancellationToken ct)
    {
        var tank = await db.TankByCodeAsync(tankCode, ct).ConfigureAwait(false);
        var productId = tank.ProductId ?? throw new DomainException("VALIDATION", $"탱크 {tank.Code}에 제품이 지정되지 않았습니다.");
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == productId, ct).ConfigureAwait(false);
        var table = await db.ActiveStrappingAsync(tank.Id, ct).ConfigureAwait(false);
        return TankGauging.Measure(tank, product, table, levelMm, waterMm, new Temperature(temperatureC), new Density15(density15 ?? product.RefDensity15),
            source, purpose, businessDate, clock.Now, user.UserName, memo);
    }

    public async Task<IReadOnlyList<GaugingDto>> ListAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var list = await db.TankGaugings.AsNoTracking().Where(g => g.BusinessDate >= from && g.BusinessDate <= to)
            .OrderByDescending(g => g.MeasuredAt).Take(1_000).ToListAsync(ct).ConfigureAwait(false);
        return list.Select(g => new GaugingDto(g.Id, tanks[g.TankId], products[g.ProductId], g.BusinessDate, g.MeasuredAt, g.Source, g.Purpose,
            g.LevelMm, g.WaterMm, g.TemperatureC, g.Density15, g.Tov.Liters, g.FreeWater.Liters, g.Gov.Liters, g.Vcf, g.Gsv.Liters, g.MassAir.Kilograms, g.MeasuredBy)).ToList();
    }

    /// <summary>ATG 현황판: 최신값·Stale 여부·ATG 기준 GSV(제품 기준 밀도) vs 장부.</summary>
    public async Task<IReadOnlyList<AtgStatusDto>> GetAtgStatusAsync(CancellationToken ct = default)
    {
        user.EnsureRole("ATG 현황을 볼 권한이 없습니다.", Roles.Operator, Roles.Admin, Roles.Supervisor, Roles.WeighClerk);
        var tanks = await db.Tanks.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, ct).ConfigureAwait(false);
        var snapshots = await db.AtgSnapshots.AsNoTracking().ToDictionaryAsync(s => s.TankId, ct).ConfigureAwait(false);
        var tables = await db.StrappingTables.AsNoTracking().Include(s => s.Rows).Where(s => s.IsActive).ToDictionaryAsync(s => s.TankId, ct).ConfigureAwait(false);
        var book = (await db.InventoryBalances.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            .GroupBy(b => b.TankId).ToDictionary(g => g.Key, g => g.Sum(b => b.Qty.Liters));

        var result = new List<AtgStatusDto>();
        foreach (var tank in tanks.OrderBy(t => t.Code))
        {
            if (!snapshots.TryGetValue(tank.Id, out var s))
            {
                continue;
            }

            decimal? gsv = null;
            if (tank.ProductId is { } pid && tables.TryGetValue(tank.Id, out var table))
            {
                try
                {
                    var product = products[pid];
                    var g = TankGauging.Measure(tank, product, table, s.LevelMm, s.WaterMm, new Temperature(s.TemperatureC), new Density15(product.RefDensity15),
                        GaugeSource.Atg, GaugePurpose.Routine, clock.BusinessDate, clock.Now, "view");
                    gsv = g.Gsv.Liters;
                }
                catch (DomainException)
                {
                    gsv = null;
                }
            }

            result.Add(new AtgStatusDto(tank.Id, tank.Code, tank.ProductId is { } p ? products[p].Code : null, s.LevelMm, s.TemperatureC, s.WaterMm, s.StatusBits, s.Counter,
                s.ReadAt, s.CounterChangedAt, s.IsStale(clock.Now, options.AtgStaleAfter), gsv, book.GetValueOrDefault(tank.Id)));
        }

        return result;
    }

    /// <summary>Worker(AtgPoller) 가 읽은 값을 반영한다.</summary>
    public async Task UpsertAtgAsync(IReadOnlyList<(int TankNo, int LevelMm, decimal TemperatureC, int WaterMm, int StatusBits, long Counter)> readings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(readings);
        var tanks = await db.Tanks.AsNoTracking().OrderBy(t => t.Code).Select(t => t.Id).ToListAsync(ct).ConfigureAwait(false);
        var snapshots = await db.AtgSnapshots.ToDictionaryAsync(s => s.TankId, ct).ConfigureAwait(false);
        foreach (var r in readings)
        {
            if (r.TankNo < 1 || r.TankNo > tanks.Count)
            {
                continue;
            }

            var tankId = tanks[r.TankNo - 1];
            if (snapshots.TryGetValue(tankId, out var s))
            {
                s.Update(r.LevelMm, r.TemperatureC, r.WaterMm, r.StatusBits, r.Counter, clock.Now);
            }
            else
            {
                db.AtgSnapshots.Add(AtgSnapshot.First(tankId, r.LevelMm, r.TemperatureC, r.WaterMm, r.StatusBits, r.Counter, clock.Now));
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<StrappingDto>> GetStrappingTablesAsync(CancellationToken ct = default)
    {
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);
        var tables = await db.StrappingTables.AsNoTracking().Include(s => s.Rows).OrderBy(s => s.TankId).ThenByDescending(s => s.Version).ToListAsync(ct).ConfigureAwait(false);
        return tables.Select(s => new StrappingDto(s.Id, tanks[s.TankId], s.Version, s.EffectiveFrom, s.IsActive, s.Rows.Count, s.MaxLevelMm, s.Rows[^1].VolumeL, s.Source)).ToList();
    }

    /// <summary>
    /// 검정표 CSV 업로드(FR-03): 각 행 "액위mm,체적L"(머리글 허용). 새 버전을 사용 중으로 하고 이전 버전은 사용 중지.
    /// </summary>
    public async Task<int> UploadStrappingCsvAsync(string tankCode, string csv, string? source, CancellationToken ct = default)
    {
        user.EnsureRole("검정표를 등록할 권한이 없습니다.", Roles.Admin, Roles.Operator);
        ArgumentNullException.ThrowIfNull(csv);
        var rows = new List<(int, decimal)>();
        foreach (var raw in csv.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || char.IsLetter(line[0]))
            {
                continue;
            }

            var parts = line.Split(',', ';', '\t');
            if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var level)
                || !decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var volume))
            {
                throw new DomainException("VALIDATION", $"검정표 CSV 형식 오류: '{line}' (액위mm,체적L)");
            }

            rows.Add((level, volume));
        }

        return await db.ExecuteInTransactionAsync(async token =>
        {
            var tank = await db.TankByCodeAsync(tankCode, token).ConfigureAwait(false);
            var existing = await db.StrappingTables.Where(s => s.TankId == tank.Id).ToListAsync(token).ConfigureAwait(false);
            var table = StrappingTable.Create(tank.Id, existing.Count == 0 ? 1 : existing.Max(s => s.Version) + 1, clock.BusinessDate, rows, source);
            existing.ForEach(s => s.Deactivate());
            db.StrappingTables.Add(table);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return table.Version;
        }, ct).ConfigureAwait(false);
    }
}
