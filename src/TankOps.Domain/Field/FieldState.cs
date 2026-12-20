using TankOps.Domain.Common;

namespace TankOps.Domain.Field;

/// <summary>
/// ATG 최신값(탱크당 1행, Worker 의 AtgPoller 가 갱신). BR-18: 설정 시간 동안 갱신 카운터가 바뀌지 않으면 Stale.
/// </summary>
public sealed class AtgSnapshot
{
    public int TankId { get; private set; }
    public int LevelMm { get; private set; }
    public decimal TemperatureC { get; private set; }
    public int WaterMm { get; private set; }
    public int StatusBits { get; private set; }
    public long Counter { get; private set; }
    public DateTimeOffset ReadAt { get; private set; }

    /// <summary>갱신 카운터가 마지막으로 바뀐 시각.</summary>
    public DateTimeOffset CounterChangedAt { get; private set; }

    private AtgSnapshot() { }

    public static AtgSnapshot First(int tankId, int levelMm, decimal temperatureC, int waterMm, int statusBits, long counter, DateTimeOffset now) => new()
    {
        TankId = tankId,
        LevelMm = levelMm,
        TemperatureC = temperatureC,
        WaterMm = waterMm,
        StatusBits = statusBits,
        Counter = counter,
        ReadAt = now,
        CounterChangedAt = now,
    };

    public void Update(int levelMm, decimal temperatureC, int waterMm, int statusBits, long counter, DateTimeOffset now)
    {
        if (counter != Counter)
        {
            CounterChangedAt = now;
        }

        LevelMm = levelMm;
        TemperatureC = temperatureC;
        WaterMm = waterMm;
        StatusBits = statusBits;
        Counter = counter;
        ReadAt = now;
    }

    public bool SensorError => (StatusBits & 0b1000) != 0;

    /// <summary>BR-18 Stale 판정: 읽기 자체가 끊겼거나(ReadAt) 값이 동결(CounterChangedAt)되었거나 센서 오류.</summary>
    public bool IsStale(DateTimeOffset now, TimeSpan staleAfter) =>
        SensorError || now - ReadAt > staleAfter || now - CounterChangedAt > staleAfter;

    public void EnsureUsable(DateTimeOffset now, TimeSpan staleAfter)
    {
        if (IsStale(now, staleAfter))
        {
            throw new DomainException("BR-18", $"탱크 #{TankId} ATG 값이 Stale 입니다(마지막 갱신 {CounterChangedAt:HH:mm:ss}). 수기 계측을 입력하세요.");
        }
    }
}

/// <summary>계근대 최신 안정값(Worker 의 WeighbridgeReader 가 갱신, BR-13 확정값만 기록).</summary>
public sealed class ScaleState
{
    public string ScaleId { get; private set; } = null!;
    public decimal? StableKg { get; private set; }
    public DateTimeOffset? StableAt { get; private set; }
    public decimal LastKg { get; private set; }
    public DateTimeOffset LastAt { get; private set; }
    public long ErrorCount { get; private set; }

    private ScaleState() { }

    public static ScaleState Create(string scaleId) => new() { ScaleId = scaleId };

    public void Observe(decimal lastKg, decimal? stableKg, long errorCount, DateTimeOffset now)
    {
        LastKg = lastKg;
        LastAt = now;
        ErrorCount = errorCount;
        if (stableKg is not null)
        {
            StableKg = stableKg;
            StableAt = now;
        }
        else
        {
            StableKg = null;
        }
    }

    /// <summary>BR-13: 최근(기본 10초 이내) 확정된 안정값만 계근값으로 쓸 수 있다.</summary>
    public decimal RequireStable(DateTimeOffset now, TimeSpan maxAge)
    {
        if (StableKg is not { } kg || StableAt is not { } at || now - at > maxAge)
        {
            throw new DomainException("BR-13", "계근대 안정값이 없습니다. 차량이 정지했는지 확인하세요(수기 입력은 승인 필요).");
        }

        return kg;
    }
}
