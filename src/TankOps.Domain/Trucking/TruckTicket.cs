using TankOps.Domain.Common;
using TankOps.Domain.MasterData;
using TankOps.Domain.Orders;

namespace TankOps.Domain.Trucking;

public enum TicketStatus
{
    Arrived = 1,
    TareWeighed = 2,
    BayAssigned = 3,
    Loading = 4,
    Loaded = 5,
    GrossWeighed = 6,
    Verified = 7,
    Held = 8,
    Invoiced = 9,
    Departed = 10,
    Cancelled = 99,
}

public enum WeighSource
{
    Scale = 1,
    Manual = 2,
}

/// <summary>
/// 탱크로리 출하표(설계서 §5.3). 입문 → 공차 계근 → Bay 배정 → 적재 → 만차 계근 → 대조(확정/보류) → 송장 → 출문.
/// 허용되지 않은 전이는 DomainException.
/// </summary>
public sealed class TruckTicket
{
    public long Id { get; private set; }
    public string TicketNo { get; private set; } = null!;
    public long OrderId { get; private set; }
    public int OwnerId { get; private set; }
    public int ProductId { get; private set; }
    public int VehicleId { get; private set; }
    public int DriverId { get; private set; }
    public DateOnly BusinessDate { get; private set; }
    public TicketStatus Status { get; private set; }
    public DateTimeOffset ArrivedAt { get; private set; }
    public string ArrivedBy { get; private set; } = null!;

    public decimal? TareKg { get; private set; }
    public WeighSource? TareSource { get; private set; }
    public decimal? GrossKg { get; private set; }
    public WeighSource? GrossSource { get; private set; }

    public int? BayId { get; private set; }
    public int? TankId { get; private set; }
    public StandardVolume? PresetL15 { get; private set; }
    public string? BatchId { get; private set; }
    public DateTimeOffset? BayCommandSentAt { get; private set; }

    public decimal? BatchGovL { get; private set; }
    public decimal? BatchTemperatureC { get; private set; }
    public decimal? BatchDensity15 { get; private set; }
    public decimal? BatchVcf { get; private set; }
    public StandardVolume? LoadedL15 { get; private set; }
    public Mass? MeterMassAir { get; private set; }

    public decimal? WeighNetKg { get; private set; }
    public decimal? DiffPct { get; private set; }
    public string? VerifiedBy { get; private set; }
    public string? HoldReason { get; private set; }
    public string? ApprovedBy { get; private set; }
    public long? LedgerEntryId { get; private set; }
    public string? WaybillNo { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset? DepartedAt { get; private set; }
    public string? CancelReason { get; private set; }

    private TruckTicket() { }

    /// <summary>
    /// 입문(FR-30). BR-10 오더 유효기간, BR-11 차량 등록·검사·기사 자격·오더 상태·화주 허용 관계.
    /// </summary>
    public static TruckTicket Arrive(string ticketNo, Order order, Vehicle vehicle, Driver driver, DateOnly businessDate, DateTimeOffset now, string clerk)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(vehicle);
        ArgumentNullException.ThrowIfNull(driver);

        if (order.Mode != TransportMode.Truck || order.Direction != OrderDirection.Shipment)
        {
            throw new DomainException("BR-11", $"오더 {order.OrderNo}는 탱크로리 출고 오더가 아닙니다.");
        }

        if (order.Status is not (OrderStatus.Approved or OrderStatus.InProgress))
        {
            throw new DomainException("BR-11", $"오더 상태가 {order.Status}라 입문할 수 없습니다(승인·작업 중만 가능).");
        }

        order.EnsureCanStartWork(businessDate); // BR-10

        if (!vehicle.IsActive)
        {
            throw new DomainException("BR-11", $"차량 {vehicle.PlateNo}는 사용 중지 상태입니다.");
        }

        if (vehicle.InspectionValidTo < businessDate)
        {
            throw new DomainException("BR-11", $"차량 {vehicle.PlateNo} 검사 유효기간({vehicle.InspectionValidTo:yyyy-MM-dd})이 지났습니다.");
        }

        if (!driver.IsActive || driver.QualificationValidTo < businessDate)
        {
            throw new DomainException("BR-11", $"기사 {driver.Name}의 운송 자격({driver.QualificationValidTo:yyyy-MM-dd})이 유효하지 않습니다.");
        }

        if (vehicle.Permits.All(p => p.OwnerId != order.OwnerId))
        {
            throw new DomainException("BR-11", $"차량 {vehicle.PlateNo}는 이 화주의 화물을 운송하도록 허용되지 않았습니다.");
        }

        return new TruckTicket
        {
            TicketNo = Guard.NotBlank(ticketNo, "출하표 번호", 30),
            OrderId = order.Id,
            OwnerId = order.OwnerId,
            ProductId = order.ProductId,
            VehicleId = vehicle.Id,
            DriverId = driver.Id,
            BusinessDate = businessDate,
            Status = TicketStatus.Arrived,
            ArrivedAt = now,
            ArrivedBy = Guard.NotBlank(clerk, "계근원", 100),
        };
    }

    /// <summary>공차 계근(FR-31). 수기 입력은 사유와 Supervisor 승인 필요(BR-13, BR-16).</summary>
    public void RecordTare(decimal kg, WeighSource source, string clerk, string? manualReason = null, string? approvedBy = null)
    {
        EnsureStatus(TicketStatus.Arrived);
        EnsureWeighing(kg, source, clerk, manualReason, approvedBy);
        TareKg = kg;
        TareSource = source;
        Status = TicketStatus.TareWeighed;
    }

    /// <summary>Bay·탱크 배정과 프리셋 확정(BR-04 값은 <see cref="PresetCalculator"/> 로 계산해 넘긴다).</summary>
    public void AssignBay(LoadingBay bay, Tank tank, StandardVolume preset)
    {
        ArgumentNullException.ThrowIfNull(bay);
        ArgumentNullException.ThrowIfNull(tank);
        EnsureStatus(TicketStatus.TareWeighed);

        if (!bay.IsActive || (bay.ProductId is { } bp && bp != ProductId))
        {
            throw new DomainException("BR-02", $"Bay {bay.Code}는 이 제품을 출하할 수 없습니다.");
        }

        if (tank.ProductId != ProductId)
        {
            throw new DomainException("BR-02", $"탱크 {tank.Code}의 제품이 오더 제품과 다릅니다(혼유 금지).");
        }

        if (preset <= StandardVolume.Zero)
        {
            throw new DomainException("BR-04", "프리셋 수량은 0보다 커야 합니다.");
        }

        BayId = bay.Id;
        TankId = tank.Id;
        PresetL15 = preset;
        Status = TicketStatus.BayAssigned;
    }

    /// <summary>적재 시작: 중복 전기 방지 키로 쓰는 BatchId(16자 ASCII)를 정한다(BR-17).</summary>
    public void StartLoading(DateTimeOffset now)
    {
        EnsureStatus(TicketStatus.BayAssigned);
        BatchId = $"B{Id:D9}{now:HHmmss}";
        Status = TicketStatus.Loading;
    }

    /// <summary>Worker 가 Bay 제어기에 프리셋·시작 명령을 쓴 시각.</summary>
    public void MarkBayCommandSent(DateTimeOffset now)
    {
        EnsureStatus(TicketStatus.Loading);
        BayCommandSentAt = now;
    }

    /// <summary>
    /// 배치 결과 반영(FR-32). 같은 BatchId 를 다시 받으면 무시하고 false(BR-17, 통신 재연결 후 재조회 포함).
    /// </summary>
    public bool RecordBatch(string batchId, decimal govL, Temperature temperature, Density15 density, Vcf vcf, StandardVolume gsv, Mass massAir, DateTimeOffset now)
    {
        if (Status != TicketStatus.Loading)
        {
            if (BatchId == batchId && Status is not TicketStatus.Cancelled)
            {
                return false;
            }

            EnsureStatus(TicketStatus.Loading);
        }

        if (!string.Equals(batchId, BatchId, StringComparison.Ordinal))
        {
            throw new DomainException("BR-17", $"배치 ID 가 출하표와 다릅니다(기대 {BatchId}, 수신 {batchId}).");
        }

        if (gsv <= StandardVolume.Zero || govL <= 0)
        {
            throw new DomainException("VALIDATION", "배치 적재량이 0입니다.");
        }

        BatchGovL = govL;
        BatchTemperatureC = temperature.Celsius;
        BatchDensity15 = density.KgPerM3;
        BatchVcf = vcf.Value;
        LoadedL15 = gsv;
        MeterMassAir = massAir;
        CompletedAt = now;
        Status = TicketStatus.Loaded;
        return true;
    }

    public void RecordGross(decimal kg, WeighSource source, string clerk, string? manualReason = null, string? approvedBy = null)
    {
        EnsureStatus(TicketStatus.Loaded);
        EnsureWeighing(kg, source, clerk, manualReason, approvedBy);
        if (kg <= TareKg)
        {
            throw new DomainException("VALIDATION", $"만차 중량 {kg:N0} kg 이 공차 중량 {TareKg:N0} kg 이하입니다.");
        }

        GrossKg = kg;
        GrossSource = source;
        WeighNetKg = kg - TareKg!.Value;
        Status = TicketStatus.GrossWeighed;
    }

    /// <summary>
    /// BR-05 계근-미터 대조(FR-33): 차이율 = |계근 순중량 − 미터 공기중 질량| ÷ 미터 질량 × 100.
    /// 허용치 이내면 Verified(true), 초과면 Held(false) → Supervisor 승인 전 송장 발행 불가.
    /// </summary>
    public bool Verify(decimal tolerancePct, string verifiedBy)
    {
        EnsureStatus(TicketStatus.GrossWeighed);
        var meter = MeterMassAir!.Value.Kilograms;
        var diff = Math.Round(Math.Abs(WeighNetKg!.Value - meter) / meter * 100m, 3, MidpointRounding.AwayFromZero);
        DiffPct = diff;
        VerifiedBy = Guard.NotBlank(verifiedBy, "확인자", 100);

        if (diff > tolerancePct)
        {
            HoldReason = $"계근-미터 차이 {diff:0.000}% > 허용 {tolerancePct:0.00}%";
            Status = TicketStatus.Held;
            return false;
        }

        Status = TicketStatus.Verified;
        return true;
    }

    /// <summary>보류 건 승인(BR-16: 승인자 ≠ 대조 확인자).</summary>
    public void ApproveHeld(string approver, string note)
    {
        EnsureStatus(TicketStatus.Held);
        Approvals.TwoPersonRule.Ensure(VerifiedBy, approver);
        ApprovedBy = approver;
        HoldReason = $"{HoldReason} → 승인: {Guard.NotBlank(note, "승인 사유", 200)}";
        Status = TicketStatus.Verified;
    }

    /// <summary>원장 전기 결과 연결(출고 확정과 같은 트랜잭션).</summary>
    public void LinkLedger(long entryId)
    {
        EnsureStatus(TicketStatus.Verified);
        LedgerEntryId = entryId;
    }

    public void Invoice(string waybillNo)
    {
        EnsureStatus(TicketStatus.Verified);
        if (LedgerEntryId is null)
        {
            throw new DomainException("STATE", "원장 전기 전에는 송장을 발행할 수 없습니다.");
        }

        WaybillNo = Guard.NotBlank(waybillNo, "송장번호", 30);
        Status = TicketStatus.Invoiced;
    }

    public void Depart(DateTimeOffset now)
    {
        EnsureStatus(TicketStatus.Invoiced);
        DepartedAt = now;
        Status = TicketStatus.Departed;
    }

    /// <summary>BR-12: 적재 시작(Loading) 이전까지만 취소할 수 있다.</summary>
    public void Cancel(string reason)
    {
        if (Status is not (TicketStatus.Arrived or TicketStatus.TareWeighed or TicketStatus.BayAssigned))
        {
            throw new DomainException("BR-12", $"{Status} 상태의 출하표는 취소할 수 없습니다. 적재 이후는 배치 결과 반영 후 정정 절차로 처리합니다.");
        }

        CancelReason = Guard.NotBlank(reason, "취소 사유", 200);
        Status = TicketStatus.Cancelled;
    }

    public bool IsOpen => Status is not (TicketStatus.Departed or TicketStatus.Cancelled or TicketStatus.Invoiced);

    private static void EnsureWeighing(decimal kg, WeighSource source, string clerk, string? manualReason, string? approvedBy)
    {
        if (kg <= 0 || kg != decimal.Truncate(kg))
        {
            throw new DomainException("VALIDATION", "계근값은 0보다 큰 정수 kg 이어야 합니다.");
        }

        if (source == WeighSource.Manual)
        {
            if (string.IsNullOrWhiteSpace(manualReason))
            {
                throw new DomainException("BR-13", "수기 계근은 사유가 필요합니다.");
            }

            Approvals.TwoPersonRule.Ensure(clerk, approvedBy);
        }
    }

    private void EnsureStatus(TicketStatus expected)
    {
        if (Status != expected)
        {
            throw new DomainException("STATE", $"출하표 {TicketNo}: {expected} 상태에서만 가능한 작업입니다(현재 {Status}).");
        }
    }
}
