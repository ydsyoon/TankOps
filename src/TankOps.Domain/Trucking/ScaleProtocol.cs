using System.Globalization;
using TankOps.Domain.Common;

namespace TankOps.Domain.Trucking;

public enum ScaleStatus
{
    Stable,
    Unstable,
    Overload,
}

/// <summary>계근 인디케이터 한 행(IF-12): <c>ST,GS,+0025260kg</c>.</summary>
public readonly record struct ScaleLine(ScaleStatus Status, bool IsGross, decimal Kilograms)
{
    public static bool TryParse(string? line, out ScaleLine result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var parts = line.Trim().Split(',');
        if (parts.Length != 3 || !parts[2].EndsWith("kg", StringComparison.Ordinal))
        {
            return false;
        }

        ScaleStatus? status = parts[0] switch
        {
            "ST" => ScaleStatus.Stable,
            "US" => ScaleStatus.Unstable,
            "OL" => ScaleStatus.Overload,
            _ => null,
        };
        if (status is null || parts[1] is not ("GS" or "NT"))
        {
            return false;
        }

        var number = parts[2][..^2];
        if (number.Length != 8 || number[0] is not ('+' or '-') ||
            !decimal.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var kg))
        {
            return false;
        }

        result = new ScaleLine(status.Value, parts[1] == "GS", kg);
        return true;
    }

    public string Format() =>
        string.Create(CultureInfo.InvariantCulture,
            $"{(Status == ScaleStatus.Stable ? "ST" : Status == ScaleStatus.Unstable ? "US" : "OL")},{(IsGross ? "GS" : "NT")},{(Kilograms < 0 ? '-' : '+')}{Math.Abs(Kilograms):0000000}kg");
}

/// <summary>
/// BR-13: 안정(ST) 총중량 행이 연속 N회(기본 3회) 같은 값일 때만 계근값을 확정한다.
/// 과부하·형식 오류 행은 버리고 오류 카운터만 올린다.
/// </summary>
public sealed class StableWeightDetector(int requiredCount = 3)
{
    private decimal? _candidate;
    private int _count;

    public int RequiredCount { get; } = requiredCount >= 2 ? requiredCount : throw new DomainException("BR-13", "안정 판정 횟수는 2 이상이어야 합니다.");

    public long ErrorCount { get; private set; }

    /// <summary>행을 넣고, 안정값이 확정되면 그 값을 돌려준다(같은 값이 계속되면 매번 돌려준다).</summary>
    public decimal? Push(string rawLine)
    {
        if (!ScaleLine.TryParse(rawLine, out var line) || line.Status == ScaleStatus.Overload)
        {
            ErrorCount++;
            Reset();
            return null;
        }

        return Push(line);
    }

    public decimal? Push(ScaleLine line)
    {
        if (line.Status != ScaleStatus.Stable || !line.IsGross)
        {
            Reset();
            return null;
        }

        if (_candidate == line.Kilograms)
        {
            _count++;
        }
        else
        {
            _candidate = line.Kilograms;
            _count = 1;
        }

        return _count >= RequiredCount ? _candidate : null;
    }

    private void Reset()
    {
        _candidate = null;
        _count = 0;
    }
}
