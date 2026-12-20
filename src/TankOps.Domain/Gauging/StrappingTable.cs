using TankOps.Domain.Common;

namespace TankOps.Domain.Gauging;

/// <summary>
/// 탱크 검정표(스트래핑 테이블): 액위(mm) → 체적(L). 버전 관리하며 탱크당 사용 중인 표는 하나다(FR-03).
/// 액위 사이 값은 선형 보간하고, 범위 밖은 환산하지 않는다(BR-15).
/// </summary>
public sealed class StrappingTable
{
    private readonly List<StrappingRow> _rows = [];

    public int Id { get; private set; }
    public int TankId { get; private set; }
    public int Version { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public bool IsActive { get; private set; }
    public string? Source { get; private set; }

    public IReadOnlyList<StrappingRow> Rows => _rows;

    public int MinLevelMm => _rows[0].LevelMm;
    public int MaxLevelMm => _rows[^1].LevelMm;

    private StrappingTable() { }

    public static StrappingTable Create(int tankId, int version, DateOnly effectiveFrom, IEnumerable<(int LevelMm, decimal VolumeL)> rows, string? source = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var sorted = rows.OrderBy(r => r.LevelMm).ToList();
        if (sorted.Count < 2)
        {
            throw new DomainException("VALIDATION", "검정표는 2행 이상이어야 합니다.");
        }

        for (var i = 0; i < sorted.Count; i++)
        {
            if (sorted[i].LevelMm < 0 || sorted[i].VolumeL < 0)
            {
                throw new DomainException("VALIDATION", "검정표 액위·체적은 음수일 수 없습니다.");
            }

            if (i > 0 && (sorted[i].LevelMm == sorted[i - 1].LevelMm || sorted[i].VolumeL <= sorted[i - 1].VolumeL))
            {
                throw new DomainException("VALIDATION", $"검정표는 액위·체적이 모두 증가해야 합니다({sorted[i].LevelMm} mm).");
            }
        }

        var table = new StrappingTable
        {
            TankId = tankId,
            Version = version,
            EffectiveFrom = effectiveFrom,
            IsActive = true,
            Source = source,
        };
        table._rows.AddRange(sorted.Select(r => new StrappingRow(r.LevelMm, r.VolumeL)));
        return table;
    }

    public void Deactivate() => IsActive = false;

    /// <summary>액위의 체적(반올림 전 값). BR-15: 표 범위 밖이면 거절.</summary>
    public decimal VolumeAt(int levelMm)
    {
        if (levelMm < MinLevelMm || levelMm > MaxLevelMm)
        {
            throw new DomainException("BR-15", $"액위 {levelMm} mm는 검정표 범위({MinLevelMm}~{MaxLevelMm} mm) 밖입니다.");
        }

        var upperIndex = _rows.FindIndex(r => r.LevelMm >= levelMm);
        var upper = _rows[upperIndex];
        if (upper.LevelMm == levelMm)
        {
            return upper.VolumeL;
        }

        var lower = _rows[upperIndex - 1];
        return lower.VolumeL + ((upper.VolumeL - lower.VolumeL) * (levelMm - lower.LevelMm) / (upper.LevelMm - lower.LevelMm));
    }

    /// <summary>체적에 해당하는 액위(mm, 정수 내림). 시뮬레이터 초기화·검증용 역변환.</summary>
    public int LevelFor(decimal volumeL)
    {
        if (volumeL < _rows[0].VolumeL || volumeL > _rows[^1].VolumeL)
        {
            throw new DomainException("BR-15", $"체적 {volumeL:N0} L는 검정표 범위 밖입니다.");
        }

        var upperIndex = _rows.FindIndex(r => r.VolumeL >= volumeL);
        var upper = _rows[upperIndex];
        if (upper.VolumeL == volumeL)
        {
            return upper.LevelMm;
        }

        var lower = _rows[upperIndex - 1];
        var level = lower.LevelMm + ((upper.LevelMm - lower.LevelMm) * (volumeL - lower.VolumeL) / (upper.VolumeL - lower.VolumeL));
        return (int)decimal.Floor(level);
    }

    /// <summary>
    /// 시연용 원통형 탱크 검정표: 높이 <paramref name="heightMm"/>, 용량 <paramref name="capacityL"/>.
    /// 바닥 50 mm 는 데드 스톡으로 비선형 구간을 두어 보간 경계 테스트가 의미 있게 한다.
    /// </summary>
    public static IEnumerable<(int LevelMm, decimal VolumeL)> CylindricalRows(decimal capacityL, int heightMm, int stepMm = 100)
    {
        var perMm = capacityL / heightMm;
        yield return (0, 0m);
        yield return (50, decimal.Round(perMm * 40m, 0));
        for (var level = stepMm; level < heightMm; level += stepMm)
        {
            yield return (level, decimal.Round(perMm * level, 0));
        }

        yield return (heightMm, capacityL);
    }
}

public sealed class StrappingRow
{
    public int LevelMm { get; private set; }
    public decimal VolumeL { get; private set; }

    private StrappingRow() { }

    internal StrappingRow(int levelMm, decimal volumeL)
    {
        LevelMm = levelMm;
        VolumeL = volumeL;
    }
}
