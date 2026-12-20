using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.Orders;

namespace TankOps.Domain.Vessels;

public enum VesselCallStatus
{
    Scheduled = 1,
    Berthed = 2,
    Completed = 3,
    Cancelled = 9,
}

/// <summary>선석 일정(FR-40). 같은 선석의 작업 기간은 겹칠 수 없다.</summary>
public sealed class VesselCall
{
    public int Id { get; private set; }
    public string CallNo { get; private set; } = null!;
    public string VesselName { get; private set; } = null!;
    public string Berth { get; private set; } = null!;
    public DateTimeOffset Eta { get; private set; }
    public DateTimeOffset Etd { get; private set; }
    public VesselCallStatus Status { get; private set; }

    private VesselCall() { }

    public static VesselCall Schedule(string callNo, string vesselName, string berth, DateTimeOffset eta, DateTimeOffset etd, IEnumerable<VesselCall> sameBerthCalls)
    {
        ArgumentNullException.ThrowIfNull(sameBerthCalls);
        if (etd <= eta)
        {
            throw new DomainException("VALIDATION", "출항 예정은 입항 예정보다 늦어야 합니다.");
        }

        var berthCode = Guard.NotBlank(berth, "선석", 20).ToUpperInvariant();
        var clash = sameBerthCalls.FirstOrDefault(c => c.Status != VesselCallStatus.Cancelled && c.Berth == berthCode && c.Eta < etd && eta < c.Etd);
        if (clash is not null)
        {
            throw new DomainException("VALIDATION", $"선석 {berthCode} 일정이 {clash.CallNo}({clash.VesselName}, {clash.Eta:MM-dd HH:mm}~{clash.Etd:MM-dd HH:mm})와 겹칩니다.");
        }

        return new VesselCall
        {
            CallNo = Guard.NotBlank(callNo, "입항번호", 30),
            VesselName = Guard.NotBlank(vesselName, "선명", 100),
            Berth = berthCode,
            Eta = eta,
            Etd = etd,
            Status = VesselCallStatus.Scheduled,
        };
    }

    public void MarkBerthed() => Status = Status == VesselCallStatus.Scheduled ? VesselCallStatus.Berthed : throw new DomainException("STATE", $"{Status} 상태에서는 접안 처리할 수 없습니다.");

    public void Complete() => Status = Status == VesselCallStatus.Berthed ? VesselCallStatus.Completed : throw new DomainException("STATE", $"{Status} 상태에서는 완료할 수 없습니다.");

    public void Cancel() => Status = Status == VesselCallStatus.Scheduled ? VesselCallStatus.Cancelled : throw new DomainException("STATE", "접안 이후에는 취소할 수 없습니다.");
}

public enum VesselOpStatus
{
    Open = 1,
    Finalized = 2,
}

/// <summary>
/// 선박 입출하 작업 1건(오더 1건, 탱크 여러 기). 작업 전·후 계측 차이로 수량을 확정한다(BR-19).
/// </summary>
public sealed class VesselOperation
{
    private readonly List<VesselOpTank> _tanks = [];

    public long Id { get; private set; }
    public int VesselCallId { get; private set; }
    public long OrderId { get; private set; }
    public OrderDirection Direction { get; private set; }

    /// <summary>선적 서류(B/L) 수량.</summary>
    public StandardVolume DocumentQty { get; private set; }

    public VesselOpStatus Status { get; private set; }
    public StandardVolume? MeasuredQty { get; private set; }
    public Mass? MeasuredMass { get; private set; }
    public decimal? DiffPct { get; private set; }
    public bool ClaimFlag { get; private set; }
    public string? FinalizedBy { get; private set; }
    public DateTimeOffset? FinalizedAt { get; private set; }

    public IReadOnlyList<VesselOpTank> Tanks => _tanks;

    private VesselOperation() { }

    public static VesselOperation Open(VesselCall call, Order order, StandardVolume documentQty)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(order);

        if (order.Mode != TransportMode.Vessel)
        {
            throw new DomainException("VALIDATION", $"오더 {order.OrderNo}는 선박 오더가 아닙니다.");
        }

        if (call.Status is VesselCallStatus.Cancelled or VesselCallStatus.Completed)
        {
            throw new DomainException("STATE", $"입항 {call.CallNo}는 {call.Status} 상태입니다.");
        }

        if (documentQty <= StandardVolume.Zero)
        {
            throw new DomainException("VALIDATION", "선적 서류 수량은 0보다 커야 합니다.");
        }

        return new VesselOperation
        {
            VesselCallId = call.Id,
            OrderId = order.Id,
            Direction = order.Direction,
            DocumentQty = documentQty,
            Status = VesselOpStatus.Open,
        };
    }

    public void RecordBefore(int tankId, TankGauging gauging)
    {
        ArgumentNullException.ThrowIfNull(gauging);
        EnsureOpen();
        if (gauging.TankId != tankId || gauging.Purpose != GaugePurpose.VesselBefore)
        {
            throw new DomainException("VALIDATION", "작업 전 계측이 아닙니다.");
        }

        var line = _tanks.Find(t => t.TankId == tankId);
        if (line is null)
        {
            _tanks.Add(new VesselOpTank(tankId, gauging));
        }
        else
        {
            line.SetBefore(gauging);
        }
    }

    public void RecordAfter(int tankId, TankGauging gauging)
    {
        ArgumentNullException.ThrowIfNull(gauging);
        EnsureOpen();
        if (gauging.TankId != tankId || gauging.Purpose != GaugePurpose.VesselAfter)
        {
            throw new DomainException("VALIDATION", "작업 후 계측이 아닙니다.");
        }

        var line = _tanks.Find(t => t.TankId == tankId)
            ?? throw new DomainException("BR-19", "작업 전 계측이 없는 탱크입니다.");
        if (gauging.MeasuredAt <= line.BeforeMeasuredAt)
        {
            throw new DomainException("BR-19", "작업 후 계측은 작업 전 계측보다 나중이어야 합니다.");
        }

        line.SetAfter(gauging);
    }

    /// <summary>
    /// BR-19 수량 확정: 입고는 Σ(후 − 전), 출고는 Σ(전 − 후). 서류 수량과의 차이율이 허용치를 넘으면 클레임 대상 표시.
    /// 탱크별 확정 수량을 돌려주고, 호출자는 탱크별로 원장에 전기한다.
    /// </summary>
    public IReadOnlyList<(int TankId, StandardVolume Qty, Mass Mass)> Finalize(decimal claimTolerancePct, string by, DateTimeOffset now)
    {
        EnsureOpen();
        if (_tanks.Count == 0 || _tanks.Any(t => t.AfterGsv is null))
        {
            throw new DomainException("BR-19", "모든 탱크의 작업 전·후 계측이 있어야 수량을 확정할 수 있습니다.");
        }

        var sign = Direction == OrderDirection.Receipt ? 1 : -1;
        var perTank = _tanks.Select(t =>
        {
            var qty = sign > 0 ? t.AfterGsv!.Value - t.BeforeGsv : t.BeforeGsv - t.AfterGsv!.Value;
            var mass = sign > 0 ? t.AfterMass!.Value - t.BeforeMass : t.BeforeMass - t.AfterMass!.Value;
            if (qty <= StandardVolume.Zero)
            {
                throw new DomainException("BR-19", $"탱크 {t.TankId}의 전후 계측 차이가 작업 방향과 맞지 않습니다({qty}).");
            }

            return (t.TankId, qty, mass);
        }).ToList();

        var total = perTank.Aggregate(StandardVolume.Zero, (a, x) => a + x.qty);
        MeasuredQty = total;
        MeasuredMass = perTank.Aggregate(Mass.Zero, (a, x) => a + x.mass);
        DiffPct = Math.Round((total.Liters - DocumentQty.Liters) / DocumentQty.Liters * 100m, 3, MidpointRounding.AwayFromZero);
        ClaimFlag = Math.Abs(DiffPct.Value) > claimTolerancePct;
        FinalizedBy = Guard.NotBlank(by, "확정자", 100);
        FinalizedAt = now;
        Status = VesselOpStatus.Finalized;
        return perTank;
    }

    private void EnsureOpen()
    {
        if (Status != VesselOpStatus.Open)
        {
            throw new DomainException("STATE", "이미 확정된 선박 작업입니다.");
        }
    }
}

public sealed class VesselOpTank
{
    public int TankId { get; private set; }
    public long BeforeGaugingId { get; private set; }
    public DateTimeOffset BeforeMeasuredAt { get; private set; }
    public StandardVolume BeforeGsv { get; private set; }
    public Mass BeforeMass { get; private set; }
    public long? AfterGaugingId { get; private set; }
    public StandardVolume? AfterGsv { get; private set; }
    public Mass? AfterMass { get; private set; }

    private VesselOpTank() { }

    internal VesselOpTank(int tankId, TankGauging before)
    {
        TankId = tankId;
        SetBefore(before);
    }

    internal void SetBefore(TankGauging g)
    {
        BeforeGaugingId = g.Id;
        BeforeMeasuredAt = g.MeasuredAt;
        BeforeGsv = g.Gsv;
        BeforeMass = g.MassAir;
        AfterGaugingId = null;
        AfterGsv = null;
        AfterMass = null;
    }

    internal void SetAfter(TankGauging g)
    {
        AfterGaugingId = g.Id;
        AfterGsv = g.Gsv;
        AfterMass = g.MassAir;
    }
}
