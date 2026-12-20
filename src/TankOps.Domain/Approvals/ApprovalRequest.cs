using TankOps.Domain.Common;

namespace TankOps.Domain.Approvals;

/// <summary>BR-16 2인 승인 규칙: 승인자가 있어야 하고 요청자와 달라야 한다.</summary>
public static class TwoPersonRule
{
    public static void Ensure(string? requestedBy, string? approvedBy)
    {
        if (string.IsNullOrWhiteSpace(approvedBy))
        {
            throw new DomainException("BR-16", "2인 승인 대상입니다. 승인자가 필요합니다.");
        }

        if (string.Equals(requestedBy?.Trim(), approvedBy.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("BR-16", "요청자와 승인자는 달라야 합니다.");
        }
    }
}

public enum ApprovalKind
{
    HeldShipment = 1,
    StockAdjustment = 2,
    LedgerCorrection = 3,
    CloseOverTolerance = 4,
    ManualWeighing = 5,
}

public enum ApprovalStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
}

/// <summary>
/// 2인 승인 요청함(FR-72). 요청 내용은 <see cref="Payload"/>(JSON)에 담고,
/// 승인 시 Application 이 종류별 처리를 같은 트랜잭션에서 실행한다.
/// </summary>
public sealed class ApprovalRequest
{
    public long Id { get; private set; }
    public ApprovalKind Kind { get; private set; }
    public string RefKey { get; private set; } = null!;
    public string Summary { get; private set; } = null!;
    public string Payload { get; private set; } = null!;
    public string RequestedBy { get; private set; } = null!;
    public DateTimeOffset RequestedAt { get; private set; }
    public ApprovalStatus Status { get; private set; }
    public string? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? DecisionNote { get; private set; }

    private ApprovalRequest() { }

    public static ApprovalRequest Create(ApprovalKind kind, string refKey, string summary, string payload, string requestedBy, DateTimeOffset now) => new()
    {
        Kind = kind,
        RefKey = Guard.NotBlank(refKey, "참조", 80),
        Summary = Guard.NotBlank(summary, "요약", 300),
        Payload = string.IsNullOrWhiteSpace(payload) ? "{}" : payload,
        RequestedBy = Guard.NotBlank(requestedBy, "요청자", 100),
        RequestedAt = now,
        Status = ApprovalStatus.Pending,
    };

    public void Approve(string approver, string note, DateTimeOffset now)
    {
        EnsurePending();
        TwoPersonRule.Ensure(RequestedBy, approver);
        DecidedBy = approver;
        DecidedAt = now;
        DecisionNote = Guard.NotBlank(note, "승인 의견", 200);
        Status = ApprovalStatus.Approved;
    }

    public void Reject(string approver, string note, DateTimeOffset now)
    {
        EnsurePending();
        DecidedBy = Guard.NotBlank(approver, "처리자", 100);
        DecidedAt = now;
        DecisionNote = Guard.NotBlank(note, "반려 사유", 200);
        Status = ApprovalStatus.Rejected;
    }

    private void EnsurePending()
    {
        if (Status != ApprovalStatus.Pending)
        {
            throw new DomainException("STATE", $"이미 처리된 승인 요청입니다({Status}).");
        }
    }
}
