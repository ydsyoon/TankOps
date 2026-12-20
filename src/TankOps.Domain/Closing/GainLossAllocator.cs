using TankOps.Domain.Common;

namespace TankOps.Domain.Closing;

/// <summary>
/// BR-14 손실/이득 배분: 탱크의 (실물 − 장부) 차이를 화주별 장부 비율로 나누고,
/// 각 몫은 0 방향으로 절사한 뒤 끝수는 보유량이 가장 큰 화주(같으면 화주 ID 가 작은 쪽)에 귀속한다.
/// </summary>
public static class GainLossAllocator
{
    public static IReadOnlyList<(int OwnerId, decimal Share)> Allocate(decimal difference, IReadOnlyList<(int OwnerId, decimal Holding)> holdings)
    {
        ArgumentNullException.ThrowIfNull(holdings);
        if (!RoundingPolicy.IsWholeQuantity(difference))
        {
            throw new DomainException("BR-06", "배분할 차이는 정수여야 합니다.");
        }

        var positive = holdings.Where(h => h.Holding > 0).ToList();
        if (difference == 0 || positive.Count == 0)
        {
            return [];
        }

        var total = positive.Sum(h => h.Holding);
        var shares = positive.Select(h => (h.OwnerId, Share: decimal.Truncate(difference * h.Holding / total))).ToList();
        var remainder = difference - shares.Sum(s => s.Share);
        if (remainder != 0)
        {
            var largest = positive.OrderByDescending(h => h.Holding).ThenBy(h => h.OwnerId).First().OwnerId;
            var index = shares.FindIndex(s => s.OwnerId == largest);
            shares[index] = (largest, shares[index].Share + remainder);
        }

        return shares.Where(s => s.Share != 0).ToList();
    }
}

/// <summary>마감 대사 결과 한 줄(탱크 단위).</summary>
public sealed class CloseLine
{
    public int TankId { get; private set; }
    public int ProductId { get; private set; }
    public long GaugingId { get; private set; }
    public StandardVolume BookQty { get; private set; }
    public StandardVolume PhysicalQty { get; private set; }
    public StandardVolume DiffQty { get; private set; }
    public Mass BookMass { get; private set; }
    public Mass PhysicalMass { get; private set; }
    public decimal DiffPct { get; private set; }
    public decimal TolerancePct { get; private set; }

    public bool WithinTolerance => Math.Abs(DiffPct) <= TolerancePct;

    private CloseLine() { }

    public static CloseLine Reconcile(int tankId, int productId, long gaugingId, StandardVolume book, Mass bookMass, StandardVolume physical, Mass physicalMass, decimal tolerancePct)
    {
        var diff = physical - book;
        decimal pct;
        if (book == StandardVolume.Zero)
        {
            pct = physical == StandardVolume.Zero ? 0m : 100m;
        }
        else
        {
            pct = Math.Round(diff.Liters / book.Liters * 100m, 3, MidpointRounding.AwayFromZero);
        }

        return new CloseLine
        {
            TankId = tankId,
            ProductId = productId,
            GaugingId = gaugingId,
            BookQty = book,
            PhysicalQty = physical,
            DiffQty = diff,
            BookMass = bookMass,
            PhysicalMass = physicalMass,
            DiffPct = pct,
            TolerancePct = tolerancePct,
        };
    }
}

/// <summary>마감 시점 화주 × 제품 기말 재고(월 보관료 계산 기준, BR-20).</summary>
public sealed class DailyBalance
{
    public DateOnly BusinessDate { get; private set; }
    public int OwnerId { get; private set; }
    public int ProductId { get; private set; }
    public StandardVolume ClosingQty { get; private set; }
    public Mass ClosingMass { get; private set; }

    private DailyBalance() { }

    public static DailyBalance Snapshot(DateOnly date, int ownerId, int productId, StandardVolume qty, Mass mass) => new()
    {
        BusinessDate = date,
        OwnerId = ownerId,
        ProductId = productId,
        ClosingQty = qty,
        ClosingMass = mass,
    };
}
