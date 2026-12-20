using TankOps.Domain.Common;

namespace TankOps.Domain.Closing;

public enum DailyCloseStatus
{
    Open = 0,
    Held = 1,
    Closed = 2,
}

/// <summary>
/// 운영일자 마감(설계서 §7.1): 실물 대사 결과(<see cref="Lines"/>)를 담고,
/// 허용치 초과 탱크가 있으면 보류(Held) → Supervisor 승인 후 배분, 마지막으로 일자 잠금(BR-07).
/// </summary>
public sealed class DailyClose
{
    private readonly List<CloseLine> _lines = [];

    public DateOnly BusinessDate { get; private set; }
    public DailyCloseStatus Status { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? ClosedBy { get; private set; }
    public string? HeldReason { get; private set; }
    public string? RequestedBy { get; private set; }
    public string? ApprovedBy { get; private set; }

    public IReadOnlyList<CloseLine> Lines => _lines;

    private DailyClose() { }

    public static DailyClose Start(DateOnly businessDate, DateOnly? lastClosedDate)
    {
        if (lastClosedDate is { } last && businessDate != last.AddDays(1))
        {
            throw new DomainException("BR-07", $"마감은 순서대로 해야 합니다. 다음 마감 대상은 {last.AddDays(1):yyyy-MM-dd}입니다.");
        }

        return new DailyClose { BusinessDate = businessDate, Status = DailyCloseStatus.Open };
    }

    /// <summary>실물 대사 결과를 넣는다(다시 실행하면 교체). 허용치 초과가 있으면 Held 로 바꾸고 false.</summary>
    public bool Reconcile(IEnumerable<CloseLine> lines, string requestedBy)
    {
        ArgumentNullException.ThrowIfNull(lines);
        EnsureNotClosed();
        _lines.Clear();
        _lines.AddRange(lines);
        RequestedBy = Guard.NotBlank(requestedBy, "마감 실행자", 100);
        ApprovedBy = null;

        var over = _lines.Where(l => !l.WithinTolerance).ToList();
        if (over.Count == 0)
        {
            Status = DailyCloseStatus.Open;
            HeldReason = null;
            return true;
        }

        Status = DailyCloseStatus.Held;
        HeldReason = "허용치 초과 탱크: " + string.Join(", ", over.Select(l => $"#{l.TankId} {l.DiffPct:0.000}%"));
        return false;
    }

    /// <summary>BR-14 허용치 초과 보류 승인(BR-16: 승인자 ≠ 마감 실행자).</summary>
    public void ApproveOverTolerance(string approver, string memo)
    {
        if (Status != DailyCloseStatus.Held)
        {
            throw new DomainException("STATE", "보류된 마감만 승인할 수 있습니다.");
        }

        Approvals.TwoPersonRule.Ensure(RequestedBy, approver);
        ApprovedBy = approver;
        HeldReason = $"{HeldReason} → 승인({approver}): {Guard.NotBlank(memo, "원인 메모", 200)}";
        Status = DailyCloseStatus.Open;
    }

    public void Close(string closedBy, DateTimeOffset now)
    {
        EnsureNotClosed();
        if (Status == DailyCloseStatus.Held)
        {
            throw new DomainException("BR-14", "허용치 초과로 보류된 마감입니다. 운영 책임자 승인 후 마감하세요.");
        }

        ClosedBy = Guard.NotBlank(closedBy, "마감자", 100);
        ClosedAt = now;
        Status = DailyCloseStatus.Closed;
    }

    private void EnsureNotClosed()
    {
        if (Status == DailyCloseStatus.Closed)
        {
            throw new DomainException("STATE", "이미 마감된 일자입니다.");
        }
    }
}
