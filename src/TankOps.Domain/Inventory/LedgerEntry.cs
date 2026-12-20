using TankOps.Domain.Common;

namespace TankOps.Domain.Inventory;

public enum LedgerTxnType
{
    Receipt = 1,
    Shipment = 2,
    TransferIn = 3,
    TransferOut = 4,
    GainLoss = 5,
    Adjustment = 6,
    Reversal = 9,
}

/// <summary>
/// 재고 원장 한 줄. 추가만 가능하며(ADR-0004) 수정·삭제는 DB 트리거가 막는다.
/// 정정은 <see cref="Reverse"/> 로 역분개한다(BR-07, BR-16).
/// </summary>
public sealed class LedgerEntry
{
    public long Id { get; private set; }
    public int OwnerId { get; private set; }
    public int TankId { get; private set; }
    public int ProductId { get; private set; }
    public LedgerTxnType TxnType { get; private set; }
    public StandardVolume Qty { get; private set; }
    public Mass MassKg { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public string RefType { get; private set; } = null!;
    public long RefId { get; private set; }
    public long? ReversalOfEntryId { get; private set; }

    /// <summary>중복 전기 방지 키(BR-17). DB 유니크.</summary>
    public string IdempotencyKey { get; private set; } = null!;

    public DateTimeOffset PostedAt { get; private set; }
    public string PostedBy { get; private set; } = null!;
    public string? ApprovedBy { get; private set; }
    public string? Memo { get; private set; }

    private LedgerEntry() { }

    public static LedgerEntry Post(
        LedgerTxnType type,
        int ownerId,
        int tankId,
        int productId,
        StandardVolume qty,
        Mass mass,
        DateOnly businessDate,
        string refType,
        long refId,
        string idempotencyKey,
        string postedBy,
        DateTimeOffset postedAt,
        string? memo = null,
        string? approvedBy = null)
    {
        if (type == LedgerTxnType.Reversal)
        {
            throw new DomainException("STATE", "역분개는 Reverse 로만 만들 수 있습니다.");
        }

        if (qty == StandardVolume.Zero)
        {
            throw new DomainException("VALIDATION", "원장 수량은 0일 수 없습니다.");
        }

        var expectedSign = type switch
        {
            LedgerTxnType.Receipt or LedgerTxnType.TransferIn => 1,
            LedgerTxnType.Shipment or LedgerTxnType.TransferOut => -1,
            _ => 0, // GainLoss, Adjustment: 양방향
        };

        if (expectedSign != 0 && Math.Sign(qty.Liters) != expectedSign)
        {
            throw new DomainException("VALIDATION", $"{type} 거래의 수량 부호가 올바르지 않습니다({qty}).");
        }

        if (mass.Kilograms != 0 && Math.Sign(mass.Kilograms) != Math.Sign(qty.Liters))
        {
            throw new DomainException("VALIDATION", "체적과 질량의 부호가 다릅니다.");
        }

        if (type == LedgerTxnType.Adjustment)
        {
            Guard.NotBlank(memo, "조정 사유", 200);
            EnsureTwoPersonRule(postedBy, approvedBy);
        }

        return new LedgerEntry
        {
            TxnType = type,
            OwnerId = ownerId,
            TankId = tankId,
            ProductId = productId,
            Qty = qty,
            MassKg = mass,
            BusinessDate = businessDate,
            RefType = Guard.NotBlank(refType, "참조 유형", 30),
            RefId = refId,
            IdempotencyKey = Guard.NotBlank(idempotencyKey, "멱등 키", 80),
            PostedBy = Guard.NotBlank(postedBy, "전기자", 100),
            PostedAt = postedAt,
            ApprovedBy = approvedBy,
            Memo = memo?.Trim(),
        };
    }

    /// <summary>
    /// BR-07 정정: 원 거래와 반대 부호의 역분개를 만든다. BR-16 요청자 ≠ 승인자.
    /// 역분개를 다시 역분개하지 않는다(필요하면 올바른 거래를 새로 전기).
    /// </summary>
    public static LedgerEntry Reverse(
        LedgerEntry original,
        DateOnly businessDate,
        string requestedBy,
        string approvedBy,
        string reason,
        DateTimeOffset postedAt)
    {
        ArgumentNullException.ThrowIfNull(original);

        if (original.TxnType == LedgerTxnType.Reversal)
        {
            throw new DomainException("BR-07", "역분개 거래는 다시 역분개할 수 없습니다.");
        }

        EnsureTwoPersonRule(requestedBy, approvedBy);

        return new LedgerEntry
        {
            TxnType = LedgerTxnType.Reversal,
            OwnerId = original.OwnerId,
            TankId = original.TankId,
            ProductId = original.ProductId,
            Qty = -original.Qty,
            MassKg = -original.MassKg,
            BusinessDate = businessDate,
            RefType = original.RefType,
            RefId = original.RefId,
            ReversalOfEntryId = original.Id,
            IdempotencyKey = $"REV:{original.Id}",
            PostedBy = Guard.NotBlank(requestedBy, "요청자", 100),
            ApprovedBy = approvedBy,
            PostedAt = postedAt,
            Memo = Guard.NotBlank(reason, "정정 사유", 200),
        };
    }

    private static void EnsureTwoPersonRule(string requestedBy, string? approvedBy) =>
        Approvals.TwoPersonRule.Ensure(requestedBy, approvedBy);
}
