using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TankOps.Application.Abstractions;
using TankOps.Application.Closing;
using TankOps.Application.Gauging;
using TankOps.Domain.Gauging;
using TankOps.Application.Common;
using TankOps.Application.Inventory;
using TankOps.Application.Orders;
using TankOps.Domain.Common;
using TankOps.Domain.Orders;
using TankOps.Infrastructure.Persistence;

namespace TankOps.Integration.Tests;

public class InventoryFlowTests(SqlServerFixture fixture) : IntegrationTestBase(fixture)
{
    private DateOnly Today => Clock.BusinessDate;

    private async Task<string> CreateApprovedReceiptAsync(decimal qty, string tank = "T-101", string owner = "OWN-001")
    {
        var orderNo = await InScope<OrderService, string>(s => s.CreateAsync(new CreateOrderCommand(
            owner, "DSL", OrderDirection.Receipt, TransportMode.Vessel, qty, Today, Today.AddDays(3))));
        await InScope<OrderService>(s => s.AllocateTankAsync(orderNo, tank, qty));
        await InScope<OrderService>(s => s.SubmitAsync(orderNo));
        await InScope<OrderService>(s => s.ApproveAsync(orderNo));
        return orderNo;
    }

    private async Task StockAsync(decimal qty, string owner = "OWN-001", string sourceRef = "VSL-1")
    {
        var orderNo = await CreateApprovedReceiptAsync(qty, owner: owner);
        await InScope<InventoryService>(s => s.ConfirmReceiptAsync(new ConfirmWorkCommand(orderNo, "T-101", qty, qty * 0.833m, sourceRef)));
        Clock.Now = Clock.Now.AddHours(3); // 정치 시간(BR-02b) 경과
    }

    private async Task<string> CreateSubmittedShipmentAsync(decimal qty, string owner = "OWN-001") =>
        await InScope<OrderService, string>(async s =>
        {
            var no = await s.CreateAsync(new CreateOrderCommand(owner, "DSL", OrderDirection.Shipment, TransportMode.Truck, qty, Today, Today.AddDays(3)));
            await s.SubmitAsync(no);
            return no;
        });

    [Fact]
    public async Task BR14b_입고부터_출고까지_원장과_잔액이_일치하고_검산이_통과한다()
    {
        await SeedBasicsAsync();
        await StockAsync(500_000);

        var shipNo = await CreateSubmittedShipmentAsync(30_000);
        await InScope<OrderService>(s => s.AllocateTankAsync(shipNo, "T-101", 30_000));
        await InScope<OrderService>(s => s.ApproveAsync(shipNo));
        var posted = await InScope<InventoryService, PostingResult>(s =>
            s.ConfirmShipmentAsync(new ConfirmWorkCommand(shipNo, "T-101", 30_000, 24_990, "TT-0001")));

        posted.AlreadyPosted.ShouldBeFalse();
        var stock = (await InScope<InventoryService, IReadOnlyList<OwnerStockDto>>(s => s.GetOwnerStocksAsync())).Single();
        stock.BookL15.ShouldBe(470_000);
        stock.ReservedL15.ShouldBe(0);
        stock.AvailableL15.ShouldBe(470_000);

        var order = await InScope<OrderService, OrderDto>(s => s.GetAsync(shipNo));
        order.Status.ShouldBe(OrderStatus.InProgress);
        order.CompletedQtyL15.ShouldBe(30_000);

        (await InScope<ILedgerVerifier, IReadOnlyList<LedgerMismatch>>(v => v.VerifyAsync())).ShouldBeEmpty();
    }

    [Fact]
    public async Task BR17_같은_실적을_다시_확정해도_한번만_전기된다()
    {
        await SeedBasicsAsync();
        var orderNo = await CreateApprovedReceiptAsync(100_000);
        var cmd = new ConfirmWorkCommand(orderNo, "T-101", 100_000, 83_300, "VSL-77");

        var first = await InScope<InventoryService, PostingResult>(s => s.ConfirmReceiptAsync(cmd));
        var second = await InScope<InventoryService, PostingResult>(s => s.ConfirmReceiptAsync(cmd));

        second.AlreadyPosted.ShouldBeTrue();
        second.EntryId.ShouldBe(first.EntryId);
        (await InScope<IAppDbContext, int>(db => db.LedgerEntries.CountAsync())).ShouldBe(1);
    }

    [Fact]
    public async Task BR01b_동시_출고승인_경합에서도_과예약이_생기지_않는다()
    {
        await SeedBasicsAsync();
        await StockAsync(100_000);

        const int orders = 30;
        var orderNos = new List<string>();
        for (var i = 0; i < orders; i++)
        {
            orderNos.Add(await CreateSubmittedShipmentAsync(10_000));
        }

        var results = await Task.WhenAll(orderNos.Select(async no =>
        {
            try
            {
                await InScope<OrderService>(s => s.ApproveAsync(no));
                return "approved";
            }
            catch (DomainException ex) when (ex.Code == "BR-01")
            {
                return "insufficient";
            }
            catch (ConcurrencyConflictException)
            {
                return "conflict";
            }
        }));

        var approved = results.Count(r => r == "approved");
        var stock = (await InScope<InventoryService, IReadOnlyList<OwnerStockDto>>(s => s.GetOwnerStocksAsync())).Single();

        approved.ShouldBeGreaterThan(0);
        approved.ShouldBeLessThanOrEqualTo(10);
        stock.ReservedL15.ShouldBe(approved * 10_000m);
        stock.AvailableL15.ShouldBeGreaterThanOrEqualTo(0);
        (await InScope<IAppDbContext, int>(db => db.Reservations.CountAsync())).ShouldBe(approved);
        results.Count(r => r == "insufficient").ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task BR09_오더취소시_예약이_해제되어_가용재고가_돌아온다()
    {
        await SeedBasicsAsync();
        await StockAsync(100_000);
        var shipNo = await CreateSubmittedShipmentAsync(40_000);
        await InScope<OrderService>(s => s.ApproveAsync(shipNo));

        await InScope<OrderService>(s => s.CancelAsync(shipNo, "화주 요청"));

        var stock = (await InScope<InventoryService, IReadOnlyList<OwnerStockDto>>(s => s.GetOwnerStocksAsync())).Single();
        stock.ReservedL15.ShouldBe(0);
        stock.AvailableL15.ShouldBe(100_000);
    }

    [Fact]
    public async Task BR03_안전상한을_넘는_입고배정은_DB_재고를_기준으로_거절된다()
    {
        await SeedBasicsAsync();
        await StockAsync(900_000);
        var orderNo = await InScope<OrderService, string>(s => s.CreateAsync(new CreateOrderCommand(
            "OWN-002", "DSL", OrderDirection.Receipt, TransportMode.Truck, 60_000, Today, Today)));

        var ex = await Should.ThrowAsync<DomainException>(() => InScope<OrderService>(s => s.AllocateTankAsync(orderNo, "T-101", 60_000)));

        ex.Code.ShouldBe("BR-03"); // 900,000 + 60,000 > 950,000
    }

    [Fact]
    public async Task 원장은_DB에서_수정과_삭제가_차단된다()
    {
        await SeedBasicsAsync();
        await StockAsync(10_000);

        await using var connection = new SqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var update = new SqlCommand("UPDATE inv.LedgerEntry SET Qty = 1;", connection);
        await using var delete = new SqlCommand("DELETE FROM inv.LedgerEntry;", connection);

        (await Should.ThrowAsync<SqlException>(() => update.ExecuteNonQueryAsync())).Number.ShouldBe(51001);
        (await Should.ThrowAsync<SqlException>(() => delete.ExecuteNonQueryAsync())).Number.ShouldBe(51001);
    }

    [Fact]
    public async Task BR07_마감된_일자로는_DB_트리거가_전기를_막는다()
    {
        await SeedBasicsAsync();
        await StockAsync(10_000);
        await using var connection = new SqlConnection(Fixture.ConnectionString);
        await connection.OpenAsync();
        await using var close = new SqlCommand($"INSERT INTO stl.DailyClose (BusinessDate, Status, ClosedBy, ClosedAt) VALUES ('{Today:yyyy-MM-dd}', 'Closed', 'sv1', SYSDATETIMEOFFSET());", connection);
        await close.ExecuteNonQueryAsync();

        // 애플리케이션 검사를 우회해 직접 INSERT 해도 트리거가 막는다.
        await using var insert = new SqlCommand(
            $"""
            INSERT INTO inv.LedgerEntry (OwnerId, TankId, ProductId, TxnType, Qty, MassKg, BusinessDate, RefType, RefId, IdempotencyKey, PostedAt, PostedBy)
            SELECT TOP 1 OwnerId, TankId, ProductId, 'Receipt', 1, 1, '{Today:yyyy-MM-dd}', 'TEST', 0, 'BYPASS', SYSDATETIMEOFFSET(), 'x' FROM inv.LedgerEntry;
            """, connection);
        (await Should.ThrowAsync<SqlException>(() => insert.ExecuteNonQueryAsync())).Number.ShouldBe(51007);
    }

    [Fact]
    public async Task BR07_BR16_정정은_다른사람이_승인한_역분개로_잔액을_되돌린다()
    {
        await SeedBasicsAsync();
        var orderNo = await CreateApprovedReceiptAsync(50_000);
        var posted = await InScope<InventoryService, PostingResult>(s =>
            s.ConfirmReceiptAsync(new ConfirmWorkCommand(orderNo, "T-101", 50_000, 41_650, "VSL-9")));

        User.UserName = "sv1";
        User.Roles.Add(Roles.Supervisor);

        await Should.ThrowAsync<DomainException>(() => InScope<InventoryService>(s => s.ReverseAsync(posted.EntryId, "sv1", "오입력")));
        var reversed = await InScope<InventoryService, PostingResult>(s => s.ReverseAsync(posted.EntryId, "op1", "계측 오입력"));
        var again = await InScope<InventoryService, PostingResult>(s => s.ReverseAsync(posted.EntryId, "op1", "계측 오입력"));

        again.AlreadyPosted.ShouldBeTrue();
        again.EntryId.ShouldBe(reversed.EntryId);
        var stock = (await InScope<InventoryService, IReadOnlyList<OwnerStockDto>>(s => s.GetOwnerStocksAsync())).Single();
        stock.BookL15.ShouldBe(0);
        stock.BookMassKg.ShouldBe(0);
        (await InScope<ILedgerVerifier, IReadOnlyList<LedgerMismatch>>(v => v.VerifyAsync())).ShouldBeEmpty();
    }

    [Fact]
    public async Task BR07_일마감_후에는_마감일로_전기할_수_없고_다음날은_가능하다()
    {
        await SeedBasicsAsync();
        await StockAsync(100_000);
        var shipNo = await CreateSubmittedShipmentAsync(20_000);
        await InScope<OrderService>(s => s.AllocateTankAsync(shipNo, "T-101", 20_000));
        await InScope<OrderService>(s => s.ApproveAsync(shipNo));

        var day = Today;
        Clock.Now = Clock.Now.AddDays(1);
        User.Roles.Add(Roles.Supervisor);
        var csv = string.Join('\n', StrappingTable.CylindricalRows(1_000_000m, 20_000).Select(r => FormattableString.Invariant($"{r.LevelMm},{r.VolumeL}")));
        await InScope<GaugingService>(s => s.UploadStrappingCsvAsync("T-101", csv, "test"));
        await InScope<GaugingService>(s => s.RecordManualAsync(new ManualGaugeCommand("T-101", 2_000, 0, 15.0m, null, GaugePurpose.Closing, day, null))); // 100,000 L
        var result = await InScope<ClosingService, CloseResult>(s => s.CloseAsync(day));
        result.Closed.ShouldBeTrue(string.Join("; ", result.Problems));

        Clock.Now = Clock.Now.AddDays(-1); // 마감된 날짜로 되돌아가 전기 시도
        var ex = await Should.ThrowAsync<DomainException>(() => InScope<InventoryService>(s =>
            s.ConfirmShipmentAsync(new ConfirmWorkCommand(shipNo, "T-101", 10_000, 8_330, "TT-1"))));
        ex.Code.ShouldBe("BR-07");

        Clock.Now = Clock.Now.AddDays(1);
        await InScope<InventoryService>(s => s.ConfirmShipmentAsync(new ConfirmWorkCommand(shipNo, "T-101", 10_000, 8_330, "TT-1")));
    }

    [Fact]
    public async Task 화주조회자는_자기_화주_재고만_본다()
    {
        await SeedBasicsAsync();
        await StockAsync(10_000, "OWN-001", "VSL-A");
        await StockAsync(20_000, "OWN-002", "VSL-B");
        var own1 = await InScope<IAppDbContext, int>(db => db.Owners.Where(o => o.Code == "OWN-001").Select(o => o.Id).SingleAsync());

        User.Roles.Clear();
        User.Roles.Add(Roles.OwnerViewer);
        User.OwnerScopeId = own1;

        var stocks = await InScope<InventoryService, IReadOnlyList<OwnerStockDto>>(s => s.GetOwnerStocksAsync());
        stocks.Select(s => s.OwnerCode).ShouldBe(["OWN-001"]);
    }

    [Fact]
    public async Task 시드데이터는_원장검산을_통과하고_역할별_사용자를_만든다()
    {
        var settings = new Dictionary<string, string?> { ["Seed:UserPassword"] = "Test-Only-Pw-1234!" };
        await using var provider = Fixture.BuildProvider(User, Clock, settings);
        await using (var scope = provider.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<Infrastructure.Seeding.DevDataSeeder>().SeedAsync();
        }

        await using var verifyScope = provider.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<TankOpsDbContext>();
        (await db.Tanks.CountAsync()).ShouldBe(12);
        (await db.Users.CountAsync()).ShouldBe(6);
        (await verifyScope.ServiceProvider.GetRequiredService<ILedgerVerifier>().VerifyAsync()).ShouldBeEmpty();
    }
}
