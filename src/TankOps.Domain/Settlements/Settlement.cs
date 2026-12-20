using System.Globalization;
using TankOps.Domain.Common;
using TankOps.Domain.Orders;

namespace TankOps.Domain.Settlements;

public enum FeeType
{
    Storage = 1,
    StorageMinimum = 2,
    HandlingTruck = 3,
    HandlingVessel = 4,
    HandlingPipeline = 5,
}

public enum SettlementStatus
{
    Draft = 0,
    Confirmed = 1,
    SentToErp = 2,
}

/// <summary>금액 계산(BR-20, BR-21). 라인 금액은 원 미만 절사, 부가세 10% 도 절사, 합계는 절사된 라인 합.</summary>
public static class FeeCalculator
{
    public const decimal VatRate = 0.10m;

    /// <summary>
    /// BR-20 보관료 = Σ(일별 마감 잔액 kL × 월 단가 ÷ 해당 월 일수). 마감 잔액이 없는 날은 0.
    /// 결과(절사)가 최소 보관료보다 작으면 최소 보관료를 적용하고 그 차액을 별도 라인으로 둔다.
    /// </summary>
    public static (decimal Storage, decimal MinimumTopUp, decimal KlDays) StorageFee(int year, int month, IEnumerable<StandardVolume> dailyClosingQty, decimal pricePerKlMonth, decimal minFee)
    {
        ArgumentNullException.ThrowIfNull(dailyClosingQty);
        var days = DateTime.DaysInMonth(year, month);
        var klDays = dailyClosingQty.Sum(q => q.Liters) / 1000m;
        var storage = RoundingPolicy.Money(klDays * pricePerKlMonth / days);
        var topUp = storage < minFee ? RoundingPolicy.Money(minFee) - storage : 0m;
        return (storage, topUp, klDays);
    }

    /// <summary>작업료 = 처리량 kL × 단가(절사).</summary>
    public static decimal HandlingFee(StandardVolume throughput, decimal pricePerKl) =>
        RoundingPolicy.Money(throughput.Liters / 1000m * pricePerKl);

    public static decimal Vat(decimal supply) => RoundingPolicy.Money(supply * VatRate);

    public static FeeType HandlingType(TransportMode mode) => mode switch
    {
        TransportMode.Truck => FeeType.HandlingTruck,
        TransportMode.Vessel => FeeType.HandlingVessel,
        _ => FeeType.HandlingPipeline,
    };
}

/// <summary>
/// 월 정산서(FR-52). Draft 에서만 라인을 바꿀 수 있고, 확정 이후 변경은 정정 정산서로만(BR-22).
/// </summary>
public sealed class Settlement
{
    private readonly List<SettlementLine> _lines = [];

    public long Id { get; private set; }
    public string SettlementNo { get; private set; } = null!;
    public int OwnerId { get; private set; }
    public string YearMonth { get; private set; } = null!;
    public SettlementStatus Status { get; private set; }
    public long? CorrectsSettlementId { get; private set; }
    public decimal SupplyAmount { get; private set; }
    public decimal VatAmount { get; private set; }
    public decimal TotalAmount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public string CreatedBy { get; private set; } = null!;
    public DateTimeOffset? ConfirmedAt { get; private set; }
    public string? ConfirmedBy { get; private set; }

    public IReadOnlyList<SettlementLine> Lines => _lines;

    private Settlement() { }

    public static Settlement Draft(string settlementNo, int ownerId, int year, int month, string by, DateTimeOffset now) => new()
    {
        SettlementNo = Guard.NotBlank(settlementNo, "정산서 번호", 30),
        OwnerId = ownerId,
        YearMonth = string.Create(CultureInfo.InvariantCulture, $"{year:0000}-{month:00}"),
        Status = SettlementStatus.Draft,
        CreatedAt = now,
        CreatedBy = Guard.NotBlank(by, "작성자", 100),
    };

    /// <summary>BR-22: 확정 정산서를 바로잡는 정정 정산서. 원 정산서 라인을 음수로 되돌리고 새 라인을 더한다.</summary>
    public static Settlement Correction(string settlementNo, Settlement original, string by, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Status == SettlementStatus.Draft)
        {
            throw new DomainException("BR-22", "확정되지 않은 정산서는 정정 대상이 아닙니다(그대로 수정하세요).");
        }

        var parts = original.YearMonth.Split('-');
        var correction = Draft(settlementNo, original.OwnerId, int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), by, now);
        correction.CorrectsSettlementId = original.Id;
        foreach (var line in original.Lines)
        {
            correction.AddLine(line.FeeType, $"[정정 취소] {line.Description}", -line.BaseQty, line.UnitPrice, -line.Amount);
        }

        return correction;
    }

    public void ReplaceLines(IEnumerable<(FeeType Type, string Description, decimal BaseQty, decimal UnitPrice, decimal Amount)> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        EnsureDraft();
        _lines.RemoveAll(l => CorrectsSettlementId is null || l.Amount >= 0 || !l.Description.StartsWith("[정정 취소]", StringComparison.Ordinal));
        foreach (var l in lines)
        {
            AddLine(l.Type, l.Description, l.BaseQty, l.UnitPrice, l.Amount);
        }
    }

    public void Confirm(string by, DateTimeOffset now)
    {
        EnsureDraft();
        if (_lines.Count == 0)
        {
            throw new DomainException("VALIDATION", "라인이 없는 정산서는 확정할 수 없습니다.");
        }

        ConfirmedBy = Guard.NotBlank(by, "확정자", 100);
        ConfirmedAt = now;
        Status = SettlementStatus.Confirmed;
    }

    public void MarkSent()
    {
        if (Status != SettlementStatus.Confirmed)
        {
            throw new DomainException("STATE", "확정된 정산서만 송신 완료로 표시할 수 있습니다.");
        }

        Status = SettlementStatus.SentToErp;
    }

    private void AddLine(FeeType type, string description, decimal baseQty, decimal unitPrice, decimal amount)
    {
        EnsureDraft();
        if (amount != RoundingPolicy.Money(amount))
        {
            throw new DomainException("BR-21", "정산 라인 금액은 원 단위여야 합니다.");
        }

        _lines.Add(new SettlementLine(_lines.Count + 1, type, description, baseQty, unitPrice, amount));
        SupplyAmount = _lines.Sum(l => l.Amount);
        VatAmount = FeeCalculator.Vat(SupplyAmount);
        TotalAmount = SupplyAmount + VatAmount;
    }

    private void EnsureDraft()
    {
        if (Status != SettlementStatus.Draft)
        {
            throw new DomainException("BR-22", $"확정된 정산서({SettlementNo})는 수정할 수 없습니다. 정정 정산서를 만드세요.");
        }
    }
}

public sealed class SettlementLine
{
    public int LineNo { get; private set; }
    public FeeType FeeType { get; private set; }
    public string Description { get; private set; } = null!;
    public decimal BaseQty { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal Amount { get; private set; }

    private SettlementLine() { }

    internal SettlementLine(int lineNo, FeeType type, string description, decimal baseQty, decimal unitPrice, decimal amount)
    {
        LineNo = lineNo;
        FeeType = type;
        Description = description;
        BaseQty = baseQty;
        UnitPrice = unitPrice;
        Amount = amount;
    }
}
