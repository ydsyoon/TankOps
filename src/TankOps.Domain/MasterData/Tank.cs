using TankOps.Domain.Common;

namespace TankOps.Domain.MasterData;

public enum TankOpState
{
    Idle = 0,
    Receiving = 1,
    Shipping = 2,
    Maintenance = 9,
}

public enum TankOperationKind
{
    Receipt,
    Shipment,
}

/// <summary>
/// 저장 탱크. 한 탱크에는 한 제품만(혼유 금지, BR-02), 입고와 출고 동시 진행 금지·정치 시간(BR-02b),
/// 안전 상한(BR-03)을 책임진다. 여러 화주 재고가 섞여 보관될 수 있다(공동 보관).
/// </summary>
public sealed class Tank
{
    public int Id { get; private set; }
    public string Code { get; private set; } = null!;
    public int? ProductId { get; private set; }

    /// <summary>공칭 용량(L).</summary>
    public decimal CapacityL { get; private set; }

    /// <summary>안전 상한 비율(%), 기본 95.</summary>
    public decimal SafeFillPct { get; private set; }

    public TankOpState OpState { get; private set; }

    /// <summary>입고 후 정치 종료 시각. 이 시각 전에는 출고 불가(BR-02b).</summary>
    public DateTimeOffset? SettleUntil { get; private set; }

    private Tank() { }

    public static Tank Create(string code, decimal capacityL, decimal safeFillPct = 95m, int? productId = null)
    {
        if (safeFillPct is <= 0m or > 100m)
        {
            throw new DomainException("VALIDATION", "안전 상한 비율은 0% 초과 100% 이하여야 합니다.");
        }

        return new Tank
        {
            Code = Guard.NotBlank(code, "탱크 코드", 20).ToUpperInvariant(),
            CapacityL = Guard.Positive(capacityL, "탱크 용량"),
            SafeFillPct = safeFillPct,
            ProductId = productId,
            OpState = TankOpState.Idle,
        };
    }

    /// <summary>안전 상한 체적(L, 정수 절사).</summary>
    public StandardVolume SafeFillLimit => new(decimal.Truncate(CapacityL * SafeFillPct / 100m));

    /// <summary>
    /// BR-02 혼유 금지: 탱크 제품과 다른 제품은 받을 수 없다.
    /// 재고가 0이고 작업이 없는 빈 탱크는 제품을 바꿀 수 있다.
    /// </summary>
    public void EnsureCanStore(int productId, StandardVolume currentStock)
    {
        if (ProductId == productId)
        {
            return;
        }

        if (ProductId is null || (currentStock == StandardVolume.Zero && OpState == TankOpState.Idle))
        {
            ProductId = productId;
            return;
        }

        throw new DomainException("BR-02", $"탱크 {Code}에는 다른 제품이 보관되어 있어 배정할 수 없습니다(혼유 금지).");
    }

    /// <summary>BR-03 안전 상한: 현재 재고 + 입고 예정량 ≤ 용량 × 안전율.</summary>
    public void EnsureCanReceive(StandardVolume currentStock, StandardVolume incoming)
    {
        var after = currentStock + incoming;
        if (after > SafeFillLimit)
        {
            throw new DomainException(
                "BR-03",
                $"탱크 {Code} 안전 상한 초과: 현재 {currentStock} + 입고 {incoming} > 상한 {SafeFillLimit}.");
        }
    }

    /// <summary>BR-02b: 입고·출고 동시 진행 금지, 정치 시간 중 출고 금지, 정비 중 작업 금지.</summary>
    public void StartOperation(TankOperationKind kind, DateTimeOffset now)
    {
        if (OpState == TankOpState.Maintenance)
        {
            throw new DomainException("BR-02b", $"탱크 {Code}는 정비 중입니다.");
        }

        var requested = kind == TankOperationKind.Receipt ? TankOpState.Receiving : TankOpState.Shipping;
        if (OpState != TankOpState.Idle && OpState != requested)
        {
            throw new DomainException("BR-02b", $"탱크 {Code}는 {OpState} 작업 중이라 {kind} 작업을 시작할 수 없습니다.");
        }

        if (kind == TankOperationKind.Shipment && SettleUntil is { } until && now < until)
        {
            throw new DomainException("BR-02b", $"탱크 {Code}는 정치 중입니다({until:yyyy-MM-dd HH:mm}까지 출고 불가).");
        }

        OpState = requested;
    }

    /// <summary>작업 종료. 입고 종료 시 정치 시간을 설정한다.</summary>
    public void CompleteOperation(DateTimeOffset now, TimeSpan settlingTime)
    {
        if (OpState == TankOpState.Receiving)
        {
            SettleUntil = now + settlingTime;
        }

        if (OpState is TankOpState.Receiving or TankOpState.Shipping)
        {
            OpState = TankOpState.Idle;
        }
    }

    public void SetMaintenance(bool on)
    {
        if (on && OpState is TankOpState.Receiving or TankOpState.Shipping)
        {
            throw new DomainException("STATE", $"탱크 {Code}는 작업 중이라 정비 상태로 바꿀 수 없습니다.");
        }

        OpState = on ? TankOpState.Maintenance : TankOpState.Idle;
    }
}
