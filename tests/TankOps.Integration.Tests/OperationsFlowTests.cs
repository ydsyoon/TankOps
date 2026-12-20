using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TankOps.Application.Abstractions;
using TankOps.Application.Approvals;
using TankOps.Application.Closing;
using TankOps.Application.Common;
using TankOps.Application.Gauging;
using TankOps.Application.Integration;
using TankOps.Application.Inventory;
using TankOps.Application.MasterData;
using TankOps.Application.Orders;
using TankOps.Application.Settlements;
using TankOps.Application.Trucking;
using TankOps.Domain.Approvals;
using TankOps.Domain.Closing;
using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.Inventory;
using TankOps.Domain.Integration;
using TankOps.Domain.Orders;
using TankOps.Domain.Settlements;
using TankOps.Domain.Trucking;
using TankOps.Infrastructure.Persistence;

namespace TankOps.Integration.Tests;

/// <summary>P2·P3 흐름을 실제 SQL Server 2025 에서 끝까지 확인한다.</summary>
public class OperationsFlowTests(SqlServerFixture fixture) : IntegrationTestBase(fixture)
{
    private DateOnly Today => Clock.BusinessDate;

    private async Task SeedAllAsync()
    {
        await SeedBasicsAsync();
        await InScope<MasterDataService>(async s =>
        {
            await s.CreateVehicleAsync("울산80아1001", "태화탱크로리(가상)", 40_000m, 15_000m, 30_000m, Today.AddYears(1), ["OWN-001", "OWN-002"]);
            await s.CreateDriverAsync("김운전(가상)", "HZ-0001", Today.AddYears(1));
            await s.CreateBayAsync("BAY-2", 2, "DSL");
        });
        var csv = string.Join('\n', StrappingTable.CylindricalRows(1_000_000m, 20_000).Select(r => $"{r.LevelMm},{r.VolumeL.ToString(CultureInfo.InvariantCulture)}"));
        await InScope<GaugingService>(s => s.UploadStrappingCsvAsync("T-101", csv, "test"));
    }

    private async Task<string> ApprovedOrderAsync(OrderDirection direction, TransportMode mode, decimal qty, string owner = "OWN-001")
    {
        var no = await InScope<OrderService, string>(s => s.CreateAsync(new CreateOrderCommand(owner, "DSL", direction, mode, qty, Today, Today.AddDays(5))));
        await InScope<OrderService>(s => s.AllocateTankAsync(no, "T-101", qty));
        await InScope<OrderService>(s => s.SubmitAsync(no));
        await InScope<OrderService>(s => s.ApproveAsync(no));
        return no;
    }

    private async Task ReceiveAsync(decimal qty, string owner, string sourceRef)
    {
        var no = await ApprovedOrderAsync(OrderDirection.Receipt, TransportMode.Vessel, qty, owner);
        await InScope<InventoryService>(s => s.ConfirmReceiptAsync(new ConfirmWorkCommand(no, "T-101", qty, Math.Round(qty * 0.8439m), sourceRef)));
        Clock.Now = Clock.Now.AddHours(3); // 정치 시간 경과(BR-02b)
    }

    /// <summary>입문 → 공차 → Bay → 적재 → 배치 결과 → 만차까지 진행하고 출하표를 돌려준다.</summary>
    private async Task<TicketDto> LoadTruckAsync(decimal grossNoiseKg)
    {
        ActAs("op1", Roles.Operator);
        var orderNo = await ApprovedOrderAsync(OrderDirection.Shipment, TransportMode.Truck, 30_000);
        ActAs("wc1", Roles.WeighClerk);
        var driverId = (await InScope<MasterDataService, IReadOnlyList<DriverDto>>(s => s.GetDriversAsync())).Single().Id;
        var ticketNo = await InScope<TruckingService, string>(s => s.ArriveAsync(new ArriveCommand(orderNo, "울산80아1001", driverId)));

        await InScope<TruckingService>(s => s.ObserveScaleAsync(15_020m, 15_020m, 0));
        await InScope<TruckingService>(s => s.WeighFromScaleAsync(ticketNo));
        await InScope<TruckingService>(s => s.AssignBayAsync(ticketNo, "BAY-2", "T-101"));
        await InScope<TruckingService>(s => s.StartLoadingAsync(ticketNo));

        var pending = await InScope<TruckingService, IReadOnlyList<BayCommand>>(s => s.GetPendingBayCommandsAsync());
        var cmd = pending.Single();
        cmd.UnitId.ShouldBe((byte)2);
        cmd.TankNo.ShouldBe(1);
        await InScope<TruckingService>(s => s.MarkBayCommandSentAsync(cmd.TicketId));

        var result = new BatchResult(cmd.BatchId, Math.Round(cmd.PresetL15 / 0.99581m), 20.0m, 845.0m);
        (await InScope<TruckingService, bool>(s => s.RecordBatchResultAsync(cmd.TicketId, result))).ShouldBeTrue();
        (await InScope<TruckingService, bool>(s => s.RecordBatchResultAsync(cmd.TicketId, result))).ShouldBeFalse(); // BR-17

        var loaded = await InScope<TruckingService, TicketDto>(s => s.GetAsync(ticketNo));
        await InScope<TruckingService>(s => s.ObserveScaleAsync(15_020m + loaded.MeterMassKg!.Value + grossNoiseKg, 15_020m + loaded.MeterMassKg!.Value + grossNoiseKg, 0));
        await InScope<TruckingService>(s => s.WeighFromScaleAsync(ticketNo));
        return await InScope<TruckingService, TicketDto>(s => s.GetAsync(ticketNo));
    }

    [Fact]
    public async Task BR05_탱크로리_출하_전과정이_원장_ERP_Outbox_송장까지_반영된다()
    {
        await SeedAllAsync();
        await ReceiveAsync(500_000, "OWN-001", "VSL-1");

        var ticket = await LoadTruckAsync(grossNoiseKg: 20m);
        ticket.Status.ShouldBe(TicketStatus.GrossWeighed);
        ticket.PresetL15.ShouldBe(29_600m); // 적재 가능 질량 40,000 − 공차 실측 15,020 = 24,980 kg → 기준밀도 환산 후 100 L 단위 내림(BR-11)
        (await InScope<TruckingService, bool>(s => s.VerifyAsync(ticket.TicketNo))).ShouldBeTrue();

        var waybill = await InScope<TruckingService, string>(s => s.InvoiceAsync(ticket.TicketNo));
        waybill.ShouldStartWith("WB-");
        (await InScope<TruckingService, string>(s => s.InvoiceAsync(ticket.TicketNo))).ShouldBe(waybill); // 재발행은 같은 번호
        await InScope<TruckingService>(s => s.DepartAsync(ticket.TicketNo));

        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TankOpsDbContext>();
        var entry = await db.LedgerEntries.SingleAsync(e => e.IdempotencyKey == $"BATCH:{ticket.BatchId}");
        entry.Qty.Liters.ShouldBe(-ticket.LoadedL15!.Value);
        (await db.OutboxMessages.SingleAsync(m => m.MessageType == ErpMessageTypes.Shipment)).BusinessKey.ShouldBe($"Shipment:{ticket.TicketNo}");
        (await scope.ServiceProvider.GetRequiredService<ILedgerVerifier>().VerifyAsync()).ShouldBeEmpty();
        (await db.AuditLogs.CountAsync(a => a.EntityType == "TruckTicket")).ShouldBeGreaterThan(5); // FR-71
    }

    [Fact]
    public async Task BR16_허용치를_넘은_출하는_보류되고_대조자가_아닌_책임자가_승인해야_전기된다()
    {
        await SeedAllAsync();
        await ReceiveAsync(500_000, "OWN-001", "VSL-1");
        var ticket = await LoadTruckAsync(grossNoiseKg: 200m); // ≈ 0.8%

        (await InScope<TruckingService, bool>(s => s.VerifyAsync(ticket.TicketNo))).ShouldBeFalse();
        var approval = (await InScope<ApprovalService, IReadOnlyList<ApprovalDto>>(s =>
        {
            ActAs("sv1", Roles.Supervisor);
            return s.ListAsync(ApprovalStatus.Pending);
        })).Single();
        approval.Kind.ShouldBe(ApprovalKind.HeldShipment);

        ActAs("wc1", Roles.Supervisor); // 대조한 사람이 승인 시도
        var ex = await Should.ThrowAsync<DomainException>(() => InScope<ApprovalService>(s => s.ApproveAsync(approval.Id, "확인")));
        ex.Code.ShouldBe("BR-16");

        ActAs("sv1", Roles.Supervisor);
        await InScope<ApprovalService>(s => s.ApproveAsync(approval.Id, "계근대 영점 재조정 후 재계근 일치"));
        (await InScope<TruckingService, TicketDto>(s => s.GetAsync(ticket.TicketNo))).LedgerEntryId.ShouldNotBeNull();
    }

    [Fact]
    public async Task BR14_일마감_대사_차이를_화주_장부비율로_배분하고_일별잔액과_ERP_메시지를_남긴다()
    {
        await SeedAllAsync();
        await ReceiveAsync(600_000, "OWN-001", "VSL-1");
        await ReceiveAsync(300_000, "OWN-002", "VSL-2");
        var day = Today;
        Clock.Now = Clock.Now.AddDays(1);

        // 장부 900,000 L. 실물 액위 17,982 mm × 50 L/mm = 899,100 L(−0.1%, 허용 0.2% 이내)
        await InScope<GaugingService>(s => s.RecordManualAsync(new ManualGaugeCommand("T-101", 17_982, 0, 15.0m, null, GaugePurpose.Closing, day, null)));
        var result = await InScope<ClosingService, CloseResult>(s => s.CloseAsync(day));

        result.Outcome.ShouldBe(CloseOutcome.Closed, string.Join("; ", result.Problems));
        result.Lines.Single().DiffL15.ShouldBe(-900m);

        await using var scope = Provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TankOpsDbContext>();
        var gl = await db.LedgerEntries.Where(e => e.TxnType == LedgerTxnType.GainLoss).OrderBy(e => e.OwnerId).Select(e => e.Qty).ToListAsync();
        gl.Select(q => q.Liters).ShouldBe([-600m, -300m]); // 2:1
        (await db.DailyBalances.Where(b => b.BusinessDate == day).Select(b => b.ClosingQty).ToListAsync()).Sum(q => q.Liters).ShouldBe(899_100m);
        (await db.OutboxMessages.CountAsync(m => m.MessageType == ErpMessageTypes.DailyInventory)).ShouldBe(1);
        (await scope.ServiceProvider.GetRequiredService<ILedgerVerifier>().VerifyAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task BR14_허용치를_넘으면_보류되고_실행자가_아닌_책임자_승인_후에_마감된다()
    {
        await SeedAllAsync();
        await ReceiveAsync(600_000, "OWN-001", "VSL-1");
        var day = Today;
        Clock.Now = Clock.Now.AddDays(1);
        await InScope<GaugingService>(s => s.RecordManualAsync(new ManualGaugeCommand("T-101", 11_940, 0, 15.0m, null, GaugePurpose.Closing, day, null))); // 597,000 (−0.5%)

        (await InScope<ClosingService, CloseResult>(s => s.CloseAsync(day))).Outcome.ShouldBe(CloseOutcome.Held);
        ActAs("sv1", Roles.Supervisor);
        var approval = (await InScope<ApprovalService, IReadOnlyList<ApprovalDto>>(s => s.ListAsync(ApprovalStatus.Pending))).Single();
        approval.Kind.ShouldBe(ApprovalKind.CloseOverTolerance);
        await InScope<ApprovalService>(s => s.ApproveAsync(approval.Id, "드레인 밸브 누유 확인, 수리 완료"));

        ActAs("op1", Roles.Operator);
        (await InScope<ClosingService, CloseResult>(s => s.CloseAsync(day))).Outcome.ShouldBe(CloseOutcome.Closed);
        var close = (await InScope<ClosingService, IReadOnlyList<DailyCloseDto>>(s => s.ListAsync())).Single();
        close.Status.ShouldBe(DailyCloseStatus.Closed);
        close.ApprovedBy.ShouldBe("sv1");
    }

    [Fact]
    public async Task BR18_ATG_값이_멈추면_마감계측으로_쓰지_않는다()
    {
        await SeedAllAsync();
        await InScope<GaugingService>(s => s.UpsertAtgAsync([(1, 10_000, 15.0m, 0, 1, 100)]));
        Clock.Now = Clock.Now.AddSeconds(90); // 갱신 없음
        var ex = await Should.ThrowAsync<DomainException>(() => InScope<GaugingService>(s => s.CaptureFromAtgAsync("T-101", GaugePurpose.Closing, null)));
        ex.Code.ShouldBe("BR-18");

        await InScope<GaugingService>(s => s.UpsertAtgAsync([(1, 10_000, 15.0m, 0, 1, 101)]));
        var g = await InScope<GaugingService, GaugingDto>(s => s.CaptureFromAtgAsync("T-101", GaugePurpose.Closing, null));
        g.GsvL15.ShouldBe(500_000m);
        g.Source.ShouldBe(GaugeSource.Atg);
    }

    [Fact]
    public async Task BR20_BR21_정산_C샵_계산과_저장프로시저_결과가_같고_BR22_확정후_재계산은_정정정산서다()
    {
        await SeedAllAsync();
        Clock.Now = new DateTimeOffset(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(9));
        await ReceiveAsync(400_000, "OWN-001", "VSL-11");
        var ship = await ApprovedOrderAsync(OrderDirection.Shipment, TransportMode.Truck, 30_289);
        await InScope<InventoryService>(s => s.ConfirmShipmentAsync(new ConfirmWorkCommand(ship, "T-101", 30_289, 25_561, "TT-NOV-1")));

        // 11월 일별 마감 잔액(가상): 1~9일 0, 10일 400,000, 11일 이후 369,711
        await using (var scope = Provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TankOpsDbContext>();
            var ownerId = await db.Owners.Where(o => o.Code == "OWN-001").Select(o => o.Id).SingleAsync();
            var productId = await db.Products.Select(p => p.Id).SingleAsync();
            DateOnly? last = null;
            for (var d = new DateOnly(2026, 11, 1); d.Month == 11; d = d.AddDays(1))
            {
                var qty = d.Day < 10 ? 0m : d.Day == 10 ? 400_000m : 369_711m;
                if (qty > 0)
                {
                    db.DailyBalances.Add(DailyBalance.Snapshot(d, ownerId, productId, StandardVolume.FromLiters(qty), Mass.FromKilograms(Math.Round(qty * 0.8439m))));
                }

                var close = DailyClose.Start(d, last);
                close.Close("test", Clock.Now);
                db.DailyCloses.Add(close);
                last = d;
            }

            await db.SaveChangesAsync();
        }

        Clock.Now = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.FromHours(9));
        ActAs("ac1", Roles.Accountant);
        await InScope<SettlementService>(s => s.CreateContractAsync("CT-T-1", "OWN-001", new DateOnly(2026, 1, 1), new DateOnly(2027, 12, 31), 3_100m, 5_000_000m, 1_250m, 850m, 600m));
        var no = await InScope<SettlementService, string>(s => s.CalculateAsync("OWN-001", 2026, 11));

        var checks = await InScope<SettlementService, IReadOnlyList<SettlementCheck>>(s => s.CrossCheckAsync("OWN-001", 2026, 11));
        checks.ShouldAllBe(c => c.Match);
        var s1 = (await InScope<SettlementService, IReadOnlyList<SettlementDto>>(s => s.ListAsync("2026-11"))).Single();
        // 보관료 = (400 + 369.711 × 20) kL·일 × 3,100 ÷ 30 = 805,402.6… → 805,402 / 최소 5,000,000 차액 4,194,598
        s1.Lines.Single(l => l.FeeType == FeeType.Storage).Amount.ShouldBe(805_402m);
        s1.Lines.Single(l => l.FeeType == FeeType.StorageMinimum).Amount.ShouldBe(4_194_598m);
        // 작업료: 입고(Vessel) 400 kL × 850 = 340,000 / 출고(Truck) 30.289 kL × 1,250 = 37,861.25 → 37,861
        s1.Lines.Single(l => l.FeeType == FeeType.HandlingVessel).Amount.ShouldBe(340_000m);
        s1.Lines.Single(l => l.FeeType == FeeType.HandlingTruck).Amount.ShouldBe(37_861m);
        s1.Vat.ShouldBe(Math.Truncate(s1.Supply * 0.1m));

        await InScope<SettlementService>(s => s.ConfirmAsync(no));
        var correctionNo = await InScope<SettlementService, string>(s => s.CalculateAsync("OWN-001", 2026, 11));
        correctionNo.ShouldNotBe(no);
        var correction = (await InScope<SettlementService, IReadOnlyList<SettlementDto>>(s => s.ListAsync("2026-11"))).Single(x => x.SettlementNo == correctionNo);
        correction.CorrectsSettlementNo.ShouldBe(no);
        correction.Supply.ShouldBe(0m); // 같은 데이터로 재계산 → 음수 라인 + 새 라인 = 0
    }

    [Fact]
    public async Task Outbox_일시오류는_재시도하고_영구오류는_DeadLetter_후_재송신된다()
    {
        await SeedAllAsync();
        await InScope<OutboxWriter>(async w =>
        {
            w.Add("Shipment", "A", new { n = 1 });
            w.Add("Shipment", "B", new { n = 2 });
            await Task.CompletedTask;
        });
        await using (var scope = Provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
            scope.ServiceProvider.GetRequiredService<OutboxWriter>().Add("Shipment", "A", new { n = 1 });
            scope.ServiceProvider.GetRequiredService<OutboxWriter>().Add("Shipment", "B", new { n = 2 });
            await db.SaveChangesAsync();
        }

        Erp.Outcomes.Enqueue(new ErpSendResult(ErpSendOutcome.Transient, "503"));
        Erp.Outcomes.Enqueue(new ErpSendResult(ErpSendOutcome.Permanent, "422"));
        var first = await InScope<OutboxService, OutboxDispatchResult>(s => s.DispatchAsync(10));
        first.Retrying.ShouldBe(1);
        first.DeadLettered.ShouldBe(1);

        Clock.Now = Clock.Now.AddSeconds(6); // 첫 백오프 5초 경과
        (await InScope<OutboxService, OutboxDispatchResult>(s => s.DispatchAsync(10))).Sent.ShouldBe(1);

        ActAs("admin", Roles.Admin);
        var dead = (await InScope<OutboxService, IReadOnlyList<OutboxDto>>(s => s.ListAsync(OutboxStatus.DeadLetter))).Single();
        await InScope<OutboxService>(s => s.ResendAsync(dead.Id));
        (await InScope<OutboxService, OutboxDispatchResult>(s => s.DispatchAsync(10))).Sent.ShouldBe(1);
        Erp.Sent.Select(x => x.Id).ShouldContain(dead.Id); // 같은 메시지 ID = Idempotency-Key
    }

    [Fact]
    public async Task ERP_오더_수신은_서명을_검사하고_같은번호는_중복_다른내용은_충돌로_처리한다()
    {
        await SeedAllAsync();
        var body = $$"""{"erpOrderNo":"SO-1001","ownerCode":"OWN-001","productCode":"DSL","direction":"Shipment","mode":"Truck","plannedQtyL15":60000,"validFrom":"{{Today:yyyy-MM-dd}}","validTo":"{{Today.AddDays(3):yyyy-MM-dd}}"}""";
        var ts = Clock.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        await InScope<ErpInboundService>(s =>
        {
            s.Authenticate(SqlServerFixture.TestApiKey, ts, ErpInboundService.Sign(SqlServerFixture.TestHmacSecret, ts, body), body).ShouldBeNull();
            s.Authenticate(SqlServerFixture.TestApiKey, ts, ErpInboundService.Sign("wrong", ts, body), body)!.Outcome.ShouldBe(InboundOutcome.Unauthorized);
            s.Authenticate("wrong-key", ts, ErpInboundService.Sign(SqlServerFixture.TestHmacSecret, ts, body), body)!.Outcome.ShouldBe(InboundOutcome.Unauthorized);
            var old = (Clock.Now.ToUnixTimeSeconds() - 600).ToString(CultureInfo.InvariantCulture);
            s.Authenticate(SqlServerFixture.TestApiKey, old, ErpInboundService.Sign(SqlServerFixture.TestHmacSecret, old, body), body)!.Outcome.ShouldBe(InboundOutcome.Unauthorized);
            return Task.CompletedTask;
        });

        ActAs("integration:erp", Roles.Operator);
        var created = await InScope<ErpInboundService, InboundResult>(s => s.ReceiveOrderAsync(body));
        created.Outcome.ShouldBe(InboundOutcome.Created);
        (await InScope<ErpInboundService, InboundResult>(s => s.ReceiveOrderAsync(body))).Outcome.ShouldBe(InboundOutcome.Duplicate);
        (await InScope<ErpInboundService, InboundResult>(s => s.ReceiveOrderAsync(body.Replace("60000", "70000", StringComparison.Ordinal)))).Outcome.ShouldBe(InboundOutcome.Conflict);
        (await InScope<ErpInboundService, InboundResult>(s => s.ReceiveOrderAsync(body.Replace("SO-1001", "SO-1002", StringComparison.Ordinal).Replace("OWN-001", "OWN-999", StringComparison.Ordinal)))).Outcome.ShouldBe(InboundOutcome.Invalid);

        var order = await InScope<OrderService, OrderDto>(s => s.GetAsync(created.OrderNo!));
        order.ErpOrderNo.ShouldBe("SO-1001");
        order.Status.ShouldBe(OrderStatus.Submitted);
    }

    [Fact]
    public async Task BR17_파이프라인_배치_실적은_VCF_환산_후_한번만_전기된다()
    {
        await SeedAllAsync();
        var no = await ApprovedOrderAsync(OrderDirection.Receipt, TransportMode.Pipeline, 200_000);
        var request = new PipelineBatchRequest("PAX-B-0001", no, "T-101", 100_000m, 25.0m, 845.0m, Clock.Now);

        var first = await InScope<PipelineReceiptService, PipelineBatchResult>(s => s.ReceiveAsync(request));
        var again = await InScope<PipelineReceiptService, PipelineBatchResult>(s => s.ReceiveAsync(request));

        first.Vcf.ShouldBe(0.99161m);
        first.GsvL15.ShouldBe(99_161m);
        again.AlreadyPosted.ShouldBeTrue();
        again.LedgerEntryId.ShouldBe(first.LedgerEntryId);
    }

    [Fact]
    public async Task BR16_명의변경은_즉시_전기되고_재고조정은_다른사람_승인후_전기된다()
    {
        await SeedAllAsync();
        await ReceiveAsync(500_000, "OWN-001", "VSL-1");

        var t = await InScope<InventoryService, PostingResult>(s => s.TransferAsync(new TransferCommand("OWN-001", "T-101", "OWN-002", "T-101", 100_000, "TRF-1", null)));
        (await InScope<InventoryService, PostingResult>(s => s.TransferAsync(new TransferCommand("OWN-001", "T-101", "OWN-002", "T-101", 100_000, "TRF-1", null)))).AlreadyPosted.ShouldBeTrue();
        t.AlreadyPosted.ShouldBeFalse();

        var approvalId = await InScope<InventoryService, long>(s => s.RequestAdjustmentAsync(new AdjustmentRequest("OWN-002", "T-101", -150, -127, "CALIBRATION", "검정 오차 보정")));
        ActAs("op1", Roles.Supervisor, Roles.Operator);
        (await Should.ThrowAsync<DomainException>(() => InScope<ApprovalService>(s => s.ApproveAsync(approvalId, "확인")))).Code.ShouldBe("BR-16");
        ActAs("sv1", Roles.Supervisor);
        await InScope<ApprovalService>(s => s.ApproveAsync(approvalId, "검정 성적서 확인"));

        var stocks = await InScope<InventoryService, IReadOnlyList<OwnerStockDto>>(s => s.GetOwnerStocksAsync());
        stocks.Single(x => x.OwnerCode == "OWN-001").BookL15.ShouldBe(400_000);
        stocks.Single(x => x.OwnerCode == "OWN-002").BookL15.ShouldBe(99_850);

        var statement = await InScope<InventoryService, IReadOnlyList<StatementLineDto>>(s => s.GetStatementAsync(Today, Today, null));
        var own2 = statement.Single(r => r.OwnerCode == "OWN-002");
        own2.TransferL15.ShouldBe(100_000);
        own2.AdjustmentL15.ShouldBe(-150);
        own2.ClosingL15.ShouldBe(99_850);
    }
}
