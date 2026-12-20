using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Application.Integration;
using TankOps.Application.Inventory;
using TankOps.Domain.Approvals;
using TankOps.Domain.Common;
using TankOps.Domain.Field;
using TankOps.Domain.Gauging;
using TankOps.Domain.MasterData;
using TankOps.Domain.Trucking;

namespace TankOps.Application.Trucking;

public sealed record ArriveCommand(string OrderNo, string VehiclePlate, int DriverId);

public sealed record TicketDto(
    long Id, string TicketNo, string OrderNo, string OwnerCode, string ProductCode, string VehiclePlate, string DriverName, DateOnly BusinessDate,
    TicketStatus Status, DateTimeOffset ArrivedAt, decimal? TareKg, WeighSource? TareSource, string? BayCode, string? TankCode, decimal? PresetL15,
    string? BatchId, decimal? BatchGovL, decimal? BatchTemperatureC, decimal? BatchDensity15, decimal? BatchVcf, decimal? LoadedL15, decimal? MeterMassKg,
    decimal? GrossKg, decimal? WeighNetKg, decimal? DiffPct, string? HoldReason, string? WaybillNo, long? LedgerEntryId, DateTimeOffset? DepartedAt, string? CancelReason);

public sealed record BayCommand(long TicketId, string TicketNo, byte UnitId, int TankNo, decimal PresetL15, string BatchId);

public sealed record BatchResult(string BatchId, decimal GovL, decimal TemperatureC, decimal Density15);

public sealed record ScaleDto(string ScaleId, decimal? StableKg, DateTimeOffset? StableAt, decimal LastKg, DateTimeOffset LastAt, long ErrorCount, bool IsFresh);

/// <summary>
/// 탱크로리 출하(FR-30~35). 입문 → 공차 → Bay·프리셋 → 적재(Worker 가 Bay 제어) → 만차 → 대조 → 원장 전기·Outbox → 송장 → 출문.
/// </summary>
public sealed class TruckingService(IAppDbContext db, IClock clock, ICurrentUser user, OperationsOptions options, InventoryService inventory, OutboxWriter outbox)
{
    private static readonly string[] ClerkRoles = [Roles.WeighClerk, Roles.Operator, Roles.Admin];

    public async Task<string> ArriveAsync(ArriveCommand cmd, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        user.EnsureRole("입문 등록 권한이 없습니다.", ClerkRoles);

        return await db.ExecuteInTransactionAsync(async token =>
        {
            var order = await db.OrderByNoAsync(cmd.OrderNo, token).ConfigureAwait(false);
            var plate = cmd.VehiclePlate.Replace(" ", "", StringComparison.Ordinal);
            var vehicle = await db.Vehicles.Include(v => v.Permits).SingleOrDefaultAsync(v => v.PlateNo == plate, token).ConfigureAwait(false)
                ?? throw new DomainException("BR-11", $"등록되지 않은 차량입니다: {cmd.VehiclePlate}");
            var driver = await db.Drivers.SingleOrDefaultAsync(d => d.Id == cmd.DriverId, token).ConfigureAwait(false)
                ?? throw new DomainException("BR-11", "등록되지 않은 기사입니다.");

            if (await db.TruckTickets.AnyAsync(t => t.VehicleId == vehicle.Id && t.Status != TicketStatus.Departed && t.Status != TicketStatus.Cancelled, token).ConfigureAwait(false))
            {
                throw new DomainException("BR-11", $"차량 {vehicle.PlateNo}는 이미 진행 중인 출하표가 있습니다.");
            }

            var seq = await db.NextSequenceAsync(SequenceName.TicketNo, token).ConfigureAwait(false);
            var ticket = TruckTicket.Arrive($"TT-{clock.BusinessDate:yyyyMMdd}-{seq:D4}", order, vehicle, driver, clock.BusinessDate, clock.Now, user.UserName);
            db.TruckTickets.Add(ticket);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return ticket.TicketNo;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>계근대 안정값으로 공차/만차 확정(BR-13).</summary>
    public Task WeighFromScaleAsync(string ticketNo, CancellationToken ct = default) =>
        MutateAsync(ticketNo, ClerkRoles, async (ticket, token) =>
        {
            var scale = await db.ScaleStates.AsNoTracking().SingleOrDefaultAsync(s => s.ScaleId == options.ScaleId, token).ConfigureAwait(false)
                ?? throw new DomainException("BR-13", "계근대가 연결되지 않았습니다(수기 입력은 승인 필요).");
            var kg = scale.RequireStable(clock.Now, options.ScaleStableMaxAge);
            ApplyWeighing(ticket, kg, WeighSource.Scale, user.UserName, null, null);
        }, ct);

    /// <summary>수기 계근 요청(BR-13): 사유와 함께 2인 승인 요청을 만든다. 승인되면 계근값이 반영된다.</summary>
    public async Task<long> RequestManualWeighingAsync(string ticketNo, decimal kg, string reason, CancellationToken ct = default)
    {
        user.EnsureRole("계근 권한이 없습니다.", ClerkRoles);
        var ticket = await db.TicketByNoAsync(ticketNo, ct).ConfigureAwait(false);
        if (ticket.Status is not (TicketStatus.Arrived or TicketStatus.Loaded))
        {
            throw new DomainException("STATE", $"{ticket.Status} 상태에서는 계근할 수 없습니다.");
        }

        var request = ApprovalRequest.Create(ApprovalKind.ManualWeighing, $"WGH:{ticket.TicketNo}",
            $"수기 계근 {ticket.TicketNo} {(ticket.Status == TicketStatus.Arrived ? "공차" : "만차")} {kg:N0} kg — {reason}",
            Lookups.Json(new ManualWeighingPayload(ticket.TicketNo, kg, Guard2.NotBlank(reason, "수기 계근 사유"))), user.UserName, clock.Now);
        db.ApprovalRequests.Add(request);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return request.Id;
    }

    internal sealed record ManualWeighingPayload(string TicketNo, decimal Kg, string Reason);

    internal async Task ApplyManualWeighingAsync(ManualWeighingPayload payload, string requestedBy, string approver, CancellationToken token)
    {
        var ticket = await db.TicketByNoAsync(payload.TicketNo, token).ConfigureAwait(false);
        ApplyWeighing(ticket, payload.Kg, WeighSource.Manual, requestedBy, payload.Reason, approver);
    }

    private static void ApplyWeighing(TruckTicket ticket, decimal kg, WeighSource source, string clerk, string? reason, string? approver)
    {
        switch (ticket.Status)
        {
            case TicketStatus.Arrived:
                ticket.RecordTare(kg, source, clerk, reason, approver);
                break;
            case TicketStatus.Loaded:
                ticket.RecordGross(kg, source, clerk, reason, approver);
                break;
            default:
                throw new DomainException("STATE", $"{ticket.Status} 상태에서는 계근할 수 없습니다.");
        }
    }

    /// <summary>Bay·탱크 배정과 프리셋 계산(BR-04). 탱크는 오더에 배정된 탱크여야 한다.</summary>
    public Task AssignBayAsync(string ticketNo, string bayCode, string tankCode, CancellationToken ct = default) =>
        MutateAsync(ticketNo, ClerkRoles, async (ticket, token) =>
        {
            var order = await db.Orders.SingleAsync(o => o.Id == ticket.OrderId, token).ConfigureAwait(false);
            var bay = await db.LoadingBays.SingleOrDefaultAsync(b => b.Code == Lookups.NormalizeCode(bayCode), token).ConfigureAwait(false)
                ?? throw new NotFoundException("Bay", bayCode);
            var tank = await db.TankByCodeAsync(tankCode, token).ConfigureAwait(false);
            if (order.Allocations.All(a => a.TankId != tank.Id))
            {
                throw new DomainException("BR-02", $"탱크 {tank.Code}는 오더 {order.OrderNo}에 배정되지 않았습니다.");
            }

            if (await db.TruckTickets.AnyAsync(t => t.BayId == bay.Id && (t.Status == TicketStatus.BayAssigned || t.Status == TicketStatus.Loading), token).ConfigureAwait(false))
            {
                throw new DomainException("STATE", $"Bay {bay.Code}는 다른 차량이 사용 중입니다.");
            }

            var vehicle = await db.Vehicles.SingleAsync(v => v.Id == ticket.VehicleId, token).ConfigureAwait(false);
            var product = await db.Products.SingleAsync(p => p.Id == ticket.ProductId, token).ConfigureAwait(false);

            // 남은 수량 = 오더 잔량 − 다른 진행 중 출하표 프리셋(같은 오더로 여러 대가 동시에 들어오는 경우)
            var inFlight = await db.TruckTickets.AsNoTracking()
                .Where(t => t.OrderId == order.Id && t.Id != ticket.Id && (t.Status == TicketStatus.BayAssigned || t.Status == TicketStatus.Loading))
                .Select(t => t.PresetL15).ToListAsync(token).ConfigureAwait(false);
            var remaining = order.RemainingQty - inFlight.Aggregate(StandardVolume.Zero, (a, p) => a + (p ?? StandardVolume.Zero));

            var preset = PresetCalculator.Calculate(remaining, vehicle.MaxGrossKg, ticket.TareKg ?? vehicle.NominalTareKg, vehicle.CompartmentCapacityL, new Density15(product.RefDensity15));
            ticket.AssignBay(bay, tank, preset);
        }, ct);

    /// <summary>적재 시작 지시: BatchId 생성, 탱크 출고 작업 시작(BR-02b). Worker 가 Bay 제어기에 명령을 쓴다.</summary>
    public Task StartLoadingAsync(string ticketNo, CancellationToken ct = default) =>
        MutateAsync(ticketNo, ClerkRoles, async (ticket, token) =>
        {
            var tank = await db.Tanks.SingleAsync(t => t.Id == ticket.TankId, token).ConfigureAwait(false);
            var order = await db.Orders.SingleAsync(o => o.Id == ticket.OrderId, token).ConfigureAwait(false);
            order.EnsureCanStartWork(clock.BusinessDate);
            tank.StartOperation(TankOperationKind.Shipment, clock.Now);
            ticket.StartLoading(clock.Now);
        }, ct);

    public Task CancelAsync(string ticketNo, string reason, CancellationToken ct = default) =>
        MutateAsync(ticketNo, ClerkRoles, (ticket, _) =>
        {
            ticket.Cancel(reason);
            return Task.CompletedTask;
        }, ct);

    /// <summary>
    /// 계근-미터 대조(BR-05). 이내면 원장 출고 전기 + ERP 출하 실적 Outbox(같은 트랜잭션),
    /// 초과면 보류하고 2인 승인 요청을 만든다.
    /// </summary>
    public async Task<bool> VerifyAsync(string ticketNo, CancellationToken ct = default)
    {
        user.EnsureRole("대조 권한이 없습니다.", ClerkRoles);
        return await db.ExecuteInTransactionAsync(async token =>
        {
            var ticket = await db.TicketByNoAsync(ticketNo, token).ConfigureAwait(false);
            var ok = ticket.Verify(options.ShipmentTolerancePct, user.UserName);
            if (ok)
            {
                await PostShipmentAsync(ticket, token).ConfigureAwait(false);
            }
            else
            {
                db.ApprovalRequests.Add(ApprovalRequest.Create(ApprovalKind.HeldShipment, $"HOLD:{ticket.TicketNo}",
                    $"출하 보류 {ticket.TicketNo}: {ticket.HoldReason}", Lookups.Json(new { ticket.TicketNo }), user.UserName, clock.Now));
            }

            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return ok;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>보류 승인 처리(ApprovalService 가 호출, BR-16).</summary>
    internal async Task ApproveHeldAsync(string ticketNo, string approver, string note, CancellationToken token)
    {
        var ticket = await db.TicketByNoAsync(ticketNo, token).ConfigureAwait(false);
        ticket.ApproveHeld(approver, note);
        await PostShipmentAsync(ticket, token).ConfigureAwait(false);
    }

    private async Task PostShipmentAsync(TruckTicket ticket, CancellationToken token)
    {
        var key = $"BATCH:{ticket.BatchId}";
        if (await db.LedgerEntries.AsNoTracking().SingleOrDefaultAsync(e => e.IdempotencyKey == key, token).ConfigureAwait(false) is { } done)
        {
            ticket.LinkLedger(done.Id);
            return;
        }

        var order = await db.Orders.SingleAsync(o => o.Id == ticket.OrderId, token).ConfigureAwait(false);
        var tank = await db.Tanks.SingleAsync(t => t.Id == ticket.TankId, token).ConfigureAwait(false);
        var entry = await inventory.PostWorkAsync(order, tank, ticket.LoadedL15!.Value, ticket.MeterMassAir!.Value, key, ticket.TicketNo, token).ConfigureAwait(false);
        await db.SaveChangesAsync(token).ConfigureAwait(false);
        ticket.LinkLedger(entry.Id);

        var owner = await db.Owners.AsNoTracking().SingleAsync(o => o.Id == ticket.OwnerId, token).ConfigureAwait(false);
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == ticket.ProductId, token).ConfigureAwait(false);
        var vehicle = await db.Vehicles.AsNoTracking().SingleAsync(v => v.Id == ticket.VehicleId, token).ConfigureAwait(false);
        outbox.Add(ErpMessageTypes.Shipment, ticket.TicketNo, new ShipmentMessage(
            ticket.TicketNo, order.OrderNo, order.ErpOrderNo, clock.BusinessDate, owner.Code, product.Code, tank.Code, vehicle.PlateNo, "TRUCK",
            ticket.BatchGovL, ticket.BatchTemperatureC, ticket.BatchDensity15, ticket.BatchVcf, ticket.LoadedL15!.Value.Liters, ticket.MeterMassAir!.Value.Kilograms,
            ticket.WeighNetKg, null, ticket.CompletedAt ?? clock.Now));
    }

    /// <summary>송장 발행(FR-34). 이미 발행했으면 같은 번호(재발행).</summary>
    public async Task<string> InvoiceAsync(string ticketNo, CancellationToken ct = default)
    {
        user.EnsureRole("송장 발행 권한이 없습니다.", ClerkRoles);
        return await db.ExecuteInTransactionAsync(async token =>
        {
            var ticket = await db.TicketByNoAsync(ticketNo, token).ConfigureAwait(false);
            if (ticket.WaybillNo is { } existing)
            {
                return existing;
            }

            var seq = await db.NextSequenceAsync(SequenceName.WaybillNo, token).ConfigureAwait(false);
            ticket.Invoice($"WB-{clock.BusinessDate:yyyyMMdd}-{seq:D4}");
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return ticket.WaybillNo!;
        }, ct).ConfigureAwait(false);
    }

    public Task DepartAsync(string ticketNo, CancellationToken ct = default) =>
        MutateAsync(ticketNo, ClerkRoles, (ticket, _) =>
        {
            ticket.Depart(clock.Now);
            return Task.CompletedTask;
        }, ct);

    // ── Worker(현장 어댑터) 용 ─────────────────────────────────────────────

    /// <summary>Bay 제어기에 아직 명령을 보내지 않은 적재 건.</summary>
    public async Task<IReadOnlyList<BayCommand>> GetPendingBayCommandsAsync(CancellationToken ct = default)
    {
        var tankNos = await TankNumbersAsync(ct).ConfigureAwait(false);
        var bays = await db.LoadingBays.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.UnitId, ct).ConfigureAwait(false);
        var tickets = await db.TruckTickets.AsNoTracking().Where(t => t.Status == TicketStatus.Loading && t.BayCommandSentAt == null).ToListAsync(ct).ConfigureAwait(false);
        return tickets.Select(t => new BayCommand(t.Id, t.TicketNo, bays[t.BayId!.Value], tankNos[t.TankId!.Value], t.PresetL15!.Value.Liters, t.BatchId!)).ToList();
    }

    /// <summary>적재 중인 건(Bay 완료 폴링 대상).</summary>
    public async Task<IReadOnlyList<BayCommand>> GetLoadingAsync(CancellationToken ct = default)
    {
        var tankNos = await TankNumbersAsync(ct).ConfigureAwait(false);
        var bays = await db.LoadingBays.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.UnitId, ct).ConfigureAwait(false);
        var tickets = await db.TruckTickets.AsNoTracking().Where(t => t.Status == TicketStatus.Loading && t.BayCommandSentAt != null).ToListAsync(ct).ConfigureAwait(false);
        return tickets.Select(t => new BayCommand(t.Id, t.TicketNo, bays[t.BayId!.Value], tankNos[t.TankId!.Value], t.PresetL15!.Value.Liters, t.BatchId!)).ToList();
    }

    public async Task MarkBayCommandSentAsync(long ticketId, CancellationToken ct = default)
    {
        var ticket = await db.TruckTickets.SingleAsync(t => t.Id == ticketId, ct).ConfigureAwait(false);
        ticket.MarkBayCommandSent(clock.Now);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>배치 결과 반영(FR-32, BR-17 멱등). VCF·GSV·질량은 여기서 계산한다(제어기 값은 GOV·온도·밀도).</summary>
    public async Task<bool> RecordBatchResultAsync(long ticketId, BatchResult result, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        return await db.ExecuteInTransactionAsync(async token =>
        {
            var ticket = await db.TruckTickets.SingleAsync(t => t.Id == ticketId, token).ConfigureAwait(false);
            var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == ticket.ProductId, token).ConfigureAwait(false);
            var temperature = new Temperature(result.TemperatureC);
            var density = new Density15(result.Density15);
            var (gsv, mass, vcf) = VolumeConversion.FromObserved(result.GovL, product.VcfGroup, density, temperature);
            var applied = ticket.RecordBatch(result.BatchId, result.GovL, temperature, density, vcf, gsv, mass, clock.Now);
            if (applied)
            {
                var otherLoading = await db.TruckTickets.AnyAsync(t => t.TankId == ticket.TankId && t.Id != ticket.Id && t.Status == TicketStatus.Loading, token).ConfigureAwait(false);
                if (!otherLoading)
                {
                    var tank = await db.Tanks.SingleAsync(t => t.Id == ticket.TankId, token).ConfigureAwait(false);
                    tank.CompleteOperation(clock.Now, options.SettlingTime);
                }

                await db.SaveChangesAsync(token).ConfigureAwait(false);
            }

            return applied;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Worker(WeighbridgeReader) 가 계근대 상태를 기록한다.</summary>
    public async Task ObserveScaleAsync(decimal lastKg, decimal? stableKg, long errorCount, CancellationToken ct = default)
    {
        var state = await db.ScaleStates.SingleOrDefaultAsync(s => s.ScaleId == options.ScaleId, ct).ConfigureAwait(false);
        if (state is null)
        {
            state = ScaleState.Create(options.ScaleId);
            db.ScaleStates.Add(state);
        }

        state.Observe(lastKg, stableKg, errorCount, clock.Now);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    // ── 조회 ─────────────────────────────────────────────────────────────

    public async Task<ScaleDto?> GetScaleAsync(CancellationToken ct = default)
    {
        var s = await db.ScaleStates.AsNoTracking().SingleOrDefaultAsync(x => x.ScaleId == options.ScaleId, ct).ConfigureAwait(false);
        return s is null ? null : new ScaleDto(s.ScaleId, s.StableKg, s.StableAt, s.LastKg, s.LastAt, s.ErrorCount,
            s.StableAt is { } at && clock.Now - at <= options.ScaleStableMaxAge && s.StableKg is not null);
    }

    /// <summary>출하 현황판(FR-35) 및 출하표 목록.</summary>
    public async Task<IReadOnlyList<TicketDto>> ListAsync(DateOnly? date = null, bool openOnly = false, CancellationToken ct = default)
    {
        var query = db.TruckTickets.AsNoTracking().AsQueryable();
        if (openOnly)
        {
            query = query.Where(t => t.Status != TicketStatus.Departed && t.Status != TicketStatus.Cancelled);
        }
        else
        {
            var d = date ?? clock.BusinessDate;
            query = query.Where(t => t.BusinessDate == d);
        }

        if (user.OwnerScopeId is { } scope)
        {
            query = query.Where(t => t.OwnerId == scope);
        }

        var tickets = await query.OrderByDescending(t => t.Id).Take(500).ToListAsync(ct).ConfigureAwait(false);
        return await ToDtosAsync(tickets, ct).ConfigureAwait(false);
    }

    public async Task<TicketDto> GetAsync(string ticketNo, CancellationToken ct = default)
    {
        var ticket = await db.TruckTickets.AsNoTracking().SingleOrDefaultAsync(t => t.TicketNo == ticketNo, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("출하표", ticketNo);
        if (user.OwnerScopeId is { } scope && ticket.OwnerId != scope)
        {
            throw new NotFoundException("출하표", ticketNo);
        }

        return (await ToDtosAsync([ticket], ct).ConfigureAwait(false))[0];
    }

    /// <summary>송장 데이터(PDF 렌더링용).</summary>
    public async Task<Reports.WaybillData> GetWaybillAsync(string ticketNo, CancellationToken ct = default)
    {
        var t = await db.TruckTickets.AsNoTracking().SingleOrDefaultAsync(x => x.TicketNo == ticketNo, ct).ConfigureAwait(false)
            ?? throw new NotFoundException("출하표", ticketNo);
        if (user.OwnerScopeId is { } scope && t.OwnerId != scope)
        {
            throw new NotFoundException("출하표", ticketNo);
        }

        if (t.WaybillNo is null)
        {
            throw new DomainException("STATE", "송장이 아직 발행되지 않았습니다.");
        }

        var order = await db.Orders.AsNoTracking().SingleAsync(o => o.Id == t.OrderId, ct).ConfigureAwait(false);
        var owner = await db.Owners.AsNoTracking().SingleAsync(o => o.Id == t.OwnerId, ct).ConfigureAwait(false);
        var product = await db.Products.AsNoTracking().SingleAsync(p => p.Id == t.ProductId, ct).ConfigureAwait(false);
        var vehicle = await db.Vehicles.AsNoTracking().SingleAsync(v => v.Id == t.VehicleId, ct).ConfigureAwait(false);
        var driver = await db.Drivers.AsNoTracking().SingleAsync(d => d.Id == t.DriverId, ct).ConfigureAwait(false);
        var tank = await db.Tanks.AsNoTracking().SingleAsync(x => x.Id == t.TankId, ct).ConfigureAwait(false);
        var bay = await db.LoadingBays.AsNoTracking().SingleAsync(b => b.Id == t.BayId, ct).ConfigureAwait(false);
        return new Reports.WaybillData(t.WaybillNo, t.TicketNo, order.OrderNo, order.ErpOrderNo, t.BusinessDate, owner.Code, owner.Name, product.Code, product.Name,
            tank.Code, bay.Code, vehicle.PlateNo, vehicle.Carrier, driver.Name, t.BatchGovL ?? 0, t.BatchTemperatureC ?? 0, t.BatchDensity15 ?? 0, t.BatchVcf ?? 0,
            t.LoadedL15?.Liters ?? 0, t.MeterMassAir?.Kilograms ?? 0, t.TareKg ?? 0, t.GrossKg ?? 0, t.WeighNetKg ?? 0, t.DiffPct ?? 0,
            t.ApprovedBy is null ? null : t.HoldReason, clock.Now, user.UserName, t.Status == TicketStatus.Departed);
    }

    private async Task<List<TicketDto>> ToDtosAsync(List<TruckTicket> tickets, CancellationToken ct)
    {
        var orderIds = tickets.Select(t => t.OrderId).Distinct().ToList();
        var orders = await db.Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.OrderNo, ct).ConfigureAwait(false);
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var vehicles = await db.Vehicles.AsNoTracking().ToDictionaryAsync(v => v.Id, v => v.PlateNo, ct).ConfigureAwait(false);
        var drivers = await db.Drivers.AsNoTracking().ToDictionaryAsync(d => d.Id, d => d.Name, ct).ConfigureAwait(false);
        var bays = await db.LoadingBays.AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Code, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code, ct).ConfigureAwait(false);

        return tickets.Select(t => new TicketDto(t.Id, t.TicketNo, orders[t.OrderId], owners[t.OwnerId], products[t.ProductId], vehicles[t.VehicleId], drivers[t.DriverId],
            t.BusinessDate, t.Status, t.ArrivedAt, t.TareKg, t.TareSource, t.BayId is { } b ? bays[b] : null, t.TankId is { } k ? tanks[k] : null, t.PresetL15?.Liters,
            t.BatchId, t.BatchGovL, t.BatchTemperatureC, t.BatchDensity15, t.BatchVcf, t.LoadedL15?.Liters, t.MeterMassAir?.Kilograms,
            t.GrossKg, t.WeighNetKg, t.DiffPct, t.HoldReason, t.WaybillNo, t.LedgerEntryId, t.DepartedAt, t.CancelReason)).ToList();
    }

    /// <summary>탱크 번호(코드 순서 1..n) — 현장 레지스터 맵(IF-10/11)의 탱크 번호와 같다.</summary>
    private async Task<Dictionary<int, int>> TankNumbersAsync(CancellationToken ct)
    {
        var ids = await db.Tanks.AsNoTracking().OrderBy(t => t.Code).Select(t => t.Id).ToListAsync(ct).ConfigureAwait(false);
        return ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i + 1);
    }

    private async Task MutateAsync(string ticketNo, string[] roles, Func<TruckTicket, CancellationToken, Task> action, CancellationToken ct)
    {
        user.EnsureRole("출하 처리 권한이 없습니다.", roles);
        await db.ExecuteInTransactionAsync(async token =>
        {
            var ticket = await db.TicketByNoAsync(ticketNo, token).ConfigureAwait(false);
            await action(ticket, token).ConfigureAwait(false);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }
}
