using System.Security.Claims;
using System.Text;
using TankOps.Application.Abstractions;
using TankOps.Application.Approvals;
using TankOps.Application.Audit;
using TankOps.Application.Closing;
using TankOps.Application.Common;
using TankOps.Application.Gauging;
using TankOps.Application.Integration;
using TankOps.Application.Inventory;
using TankOps.Application.Orders;
using TankOps.Application.Reports;
using TankOps.Application.Settlements;
using TankOps.Application.Trucking;
using TankOps.Application.Vessels;
using TankOps.Domain.Approvals;
using TankOps.Domain.Gauging;
using TankOps.Domain.Integration;

namespace TankOps.Web.Endpoints;

/// <summary>P2~P4 API(docs/interface-spec.md §4) + 외부 연계 수신(IF-01, IF-05) + 보고서 내려받기.</summary>
public static class OperationsEndpoints
{
    private const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public sealed record NoteRequest(string Note);

    public sealed record BayRequest(string BayCode, string TankCode);

    public sealed record ManualWeighRequest(decimal Kg, string Reason);

    public sealed record OpenOperationRequest(string OrderNo, decimal DocumentQtyL15);

    public sealed record VesselGaugeRequest(string TankCode, bool After, ManualGaugeCommand? Manual);

    public sealed record CalculateRequest(string OwnerCode, int Year, int Month);

    public static IEndpointRouteBuilder MapTankOpsOperationsApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization().DisableAntiforgery();

        // ── 탱크로리 출하(FR-30~35)
        var trucks = api.MapGroup("/truck-tickets").WithTags("Trucking");
        trucks.MapGet("/", (DateOnly? date, bool? openOnly, TruckingService s, CancellationToken ct) => s.ListAsync(date, openOnly ?? false, ct));
        trucks.MapGet("/{ticketNo}", (string ticketNo, TruckingService s, CancellationToken ct) => s.GetAsync(ticketNo, ct));
        trucks.MapPost("/", async (ArriveCommand cmd, TruckingService s, CancellationToken ct) =>
        {
            var no = await s.ArriveAsync(cmd, ct).ConfigureAwait(false);
            return Results.Created($"/api/v1/truck-tickets/{no}", new { ticketNo = no });
        });
        trucks.MapPost("/{ticketNo}/weigh", async (string ticketNo, TruckingService s, CancellationToken ct) =>
        {
            await s.WeighFromScaleAsync(ticketNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        trucks.MapPost("/{ticketNo}/manual-weigh", async (string ticketNo, ManualWeighRequest body, TruckingService s, CancellationToken ct) =>
            Results.Accepted(value: new { approvalId = await s.RequestManualWeighingAsync(ticketNo, body.Kg, body.Reason, ct).ConfigureAwait(false) }));
        trucks.MapPost("/{ticketNo}/bay", async (string ticketNo, BayRequest body, TruckingService s, CancellationToken ct) =>
        {
            await s.AssignBayAsync(ticketNo, body.BayCode, body.TankCode, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        trucks.MapPost("/{ticketNo}/start", async (string ticketNo, TruckingService s, CancellationToken ct) =>
        {
            await s.StartLoadingAsync(ticketNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        trucks.MapPost("/{ticketNo}/verify", async (string ticketNo, TruckingService s, CancellationToken ct) =>
            Results.Ok(new { verified = await s.VerifyAsync(ticketNo, ct).ConfigureAwait(false) }));
        trucks.MapPost("/{ticketNo}/invoice", async (string ticketNo, TruckingService s, CancellationToken ct) =>
            Results.Ok(new { waybillNo = await s.InvoiceAsync(ticketNo, ct).ConfigureAwait(false) }));
        trucks.MapPost("/{ticketNo}/depart", async (string ticketNo, TruckingService s, CancellationToken ct) =>
        {
            await s.DepartAsync(ticketNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        trucks.MapPost("/{ticketNo}/cancel", async (string ticketNo, ApiEndpoints.ReasonRequest body, TruckingService s, CancellationToken ct) =>
        {
            await s.CancelAsync(ticketNo, body.Reason, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        trucks.MapGet("/{ticketNo}/waybill.pdf", async (string ticketNo, TruckingService s, IReportRenderer r, CancellationToken ct) =>
        {
            var data = await s.GetWaybillAsync(ticketNo, ct).ConfigureAwait(false);
            return Results.File(r.Waybill(data), "application/pdf", $"{data.WaybillNo}.pdf");
        });
        api.MapGet("/scale", (TruckingService s, CancellationToken ct) => s.GetScaleAsync(ct)).WithTags("Trucking");

        // ── 계측(FR-22, FR-03)
        var gauging = api.MapGroup("/gaugings").WithTags("Gauging");
        gauging.MapGet("/", (DateOnly from, DateOnly to, GaugingService s, CancellationToken ct) => s.ListAsync(from, to, ct));
        gauging.MapPost("/manual", (ManualGaugeCommand cmd, GaugingService s, CancellationToken ct) => s.RecordManualAsync(cmd, ct));
        gauging.MapPost("/atg/{tankCode}", (string tankCode, GaugePurpose purpose, DateOnly? businessDate, GaugingService s, CancellationToken ct) =>
            s.CaptureFromAtgAsync(tankCode, purpose, businessDate, ct));
        gauging.MapPost("/closing/{businessDate}", (DateOnly businessDate, GaugingService s, CancellationToken ct) => s.CaptureClosingForAllAsync(businessDate, ct));
        api.MapGet("/atg", (GaugingService s, CancellationToken ct) => s.GetAtgStatusAsync(ct)).WithTags("Gauging");
        api.MapGet("/strapping-tables", (GaugingService s, CancellationToken ct) => s.GetStrappingTablesAsync(ct)).WithTags("Gauging");
        api.MapPost("/strapping-tables/{tankCode}", async (string tankCode, HttpRequest request, GaugingService s, CancellationToken ct) =>
        {
            using var reader = new StreamReader(request.Body, Encoding.UTF8);
            var csv = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            return Results.Ok(new { version = await s.UploadStrappingCsvAsync(tankCode, csv, request.Query["source"], ct).ConfigureAwait(false) });
        }).Accepts<string>("text/csv").WithTags("Gauging");

        // ── 선박(FR-40~42)
        var vessels = api.MapGroup("/vessel-calls").WithTags("Vessels");
        vessels.MapGet("/", (VesselService s, CancellationToken ct) => s.ListAsync(ct));
        vessels.MapPost("/", async (ScheduleCallCommand cmd, VesselService s, CancellationToken ct) =>
            Results.Ok(new { callNo = await s.ScheduleAsync(cmd, ct).ConfigureAwait(false) }));
        vessels.MapPost("/{callNo}/berth", async (string callNo, VesselService s, CancellationToken ct) =>
        {
            await s.BerthAsync(callNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        vessels.MapPost("/{callNo}/complete", async (string callNo, VesselService s, CancellationToken ct) =>
        {
            await s.CompleteAsync(callNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        vessels.MapPost("/{callNo}/operations", async (string callNo, OpenOperationRequest body, VesselService s, CancellationToken ct) =>
            Results.Ok(new { operationId = await s.OpenOperationAsync(callNo, body.OrderNo, body.DocumentQtyL15, ct).ConfigureAwait(false) }));
        api.MapPost("/vessel-operations/{id:long}/gaugings", async (long id, VesselGaugeRequest body, VesselService s, CancellationToken ct) =>
        {
            await s.RecordGaugeAsync(id, body.TankCode, body.After, body.Manual, ct).ConfigureAwait(false);
            return Results.NoContent();
        }).WithTags("Vessels");
        api.MapPost("/vessel-operations/{id:long}/finalize", (long id, VesselService s, CancellationToken ct) => s.FinalizeAsync(id, ct)).WithTags("Vessels");

        // ── 재고 이송·조정·정정·수불부(FR-21, 23, 24, 51)
        var inventory = api.MapGroup("/inventory").WithTags("Inventory");
        inventory.MapPost("/transfers", (TransferCommand cmd, InventoryService s, CancellationToken ct) => s.TransferAsync(cmd, ct));
        inventory.MapPost("/adjustments", async (AdjustmentRequest cmd, InventoryService s, CancellationToken ct) =>
            Results.Accepted(value: new { approvalId = await s.RequestAdjustmentAsync(cmd, ct).ConfigureAwait(false) }));
        inventory.MapPost("/ledger/{entryId:long}/correction", async (long entryId, ApiEndpoints.ReasonRequest body, InventoryService s, CancellationToken ct) =>
            Results.Accepted(value: new { approvalId = await s.RequestCorrectionAsync(entryId, body.Reason, ct).ConfigureAwait(false) }));
        inventory.MapGet("/statement", (DateOnly from, DateOnly to, string? ownerCode, InventoryService s, CancellationToken ct) => s.GetStatementAsync(from, to, ownerCode, ct));

        // ── 승인함(FR-72)
        var approvals = api.MapGroup("/approvals").WithTags("Approvals");
        approvals.MapGet("/", (ApprovalStatus? status, ApprovalService s, CancellationToken ct) => s.ListAsync(status, ct));
        approvals.MapPost("/{id:long}/approve", async (long id, NoteRequest body, ApprovalService s, CancellationToken ct) =>
        {
            await s.ApproveAsync(id, body.Note, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        approvals.MapPost("/{id:long}/reject", async (long id, NoteRequest body, ApprovalService s, CancellationToken ct) =>
        {
            await s.RejectAsync(id, body.Note, ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        // ── 일마감(FR-50)
        var closing = api.MapGroup("/closing").WithTags("Closing");
        closing.MapGet("/", (ClosingService s, CancellationToken ct) => s.ListAsync(31, ct));
        closing.MapPost("/{businessDate}", (DateOnly businessDate, ClosingService s, CancellationToken ct) => s.CloseAsync(businessDate, ct));

        // ── 정산(FR-61)
        var settlements = api.MapGroup("/settlements").WithTags("Settlements");
        settlements.MapGet("/", (string? yearMonth, SettlementService s, CancellationToken ct) => s.ListAsync(yearMonth, ct));
        settlements.MapGet("/contracts", (SettlementService s, CancellationToken ct) => s.GetContractsAsync(ct));
        settlements.MapPost("/calculate", async (CalculateRequest body, SettlementService s, CancellationToken ct) =>
            Results.Ok(new { settlementNo = await s.CalculateAsync(body.OwnerCode, body.Year, body.Month, ct).ConfigureAwait(false) }));
        settlements.MapPost("/cross-check", (CalculateRequest body, SettlementService s, CancellationToken ct) => s.CrossCheckAsync(body.OwnerCode, body.Year, body.Month, ct));
        settlements.MapPost("/{settlementNo}/confirm", async (string settlementNo, SettlementService s, CancellationToken ct) =>
        {
            await s.ConfirmAsync(settlementNo, ct).ConfigureAwait(false);
            return Results.NoContent();
        });
        settlements.MapGet("/{settlementNo}/pdf", async (string settlementNo, SettlementService s, IReportRenderer r, CancellationToken ct) =>
            Results.File(r.SettlementPdf(await s.GetPrintDataAsync(settlementNo, ct).ConfigureAwait(false)), "application/pdf", $"{settlementNo}.pdf"));

        // ── 연계 모니터(FR-63)·감사 로그(FR-71)
        api.MapGet("/outbox", (OutboxStatus? status, OutboxService s, CancellationToken ct) => s.ListAsync(status, ct)).WithTags("Integration");
        api.MapPost("/outbox/{id:guid}/resend", async (Guid id, OutboxService s, CancellationToken ct) =>
        {
            await s.ResendAsync(id, ct).ConfigureAwait(false);
            return Results.NoContent();
        }).WithTags("Integration");
        api.MapGet("/audit-logs", (DateOnly from, DateOnly to, string? entityType, string? userName, AuditService s, CancellationToken ct) =>
            s.SearchAsync(from, to, entityType, userName, ct)).WithTags("Audit");

        // ── 보고서(M8)
        var reports = api.MapGroup("/reports").WithTags("Reports");
        reports.MapGet("/daily-inventory.xlsx", async (DateOnly date, ReportService s, IReportRenderer r, CancellationToken ct) =>
            Results.File(r.DailyInventoryExcel(await s.DailyInventoryAsync(date, ct).ConfigureAwait(false)), Xlsx, $"daily-inventory-{date:yyyyMMdd}.xlsx"));
        reports.MapGet("/statement.xlsx", async (DateOnly from, DateOnly to, string? ownerCode, ReportService s, IReportRenderer r, CancellationToken ct) =>
            Results.File(r.StatementExcel(await s.StatementAsync(from, to, ownerCode, ct).ConfigureAwait(false)), Xlsx, $"statement-{from:yyyyMMdd}-{to:yyyyMMdd}.xlsx"));
        reports.MapGet("/orders.xlsx", async (Domain.Orders.OrderStatus? status, string? ownerCode, DateOnly? from, DateOnly? to, OrderService s, IReportRenderer r, CancellationToken ct) =>
            Results.File(r.OrdersExcel(await s.SearchAsync(new OrderFilter(status, ownerCode, from, to), ct).ConfigureAwait(false)), Xlsx, "orders.xlsx"));

        MapIntegrationInbound(app);
        return app;
    }

    /// <summary>
    /// 외부 시스템 수신(쿠키 인증 없음): API 키 + HMAC 서명 + 시각(±5분). 인증되면 연계 전용 사용자(Operator 역할)로 처리한다.
    /// IF-01 ERP 오더, IF-05 파이프라인 배치 실적(정유 공정 시스템).
    /// </summary>
    private static void MapIntegrationInbound(IEndpointRouteBuilder app)
    {
        var inbound = app.MapGroup("/api/v1/integration").AllowAnonymous().DisableAntiforgery().WithTags("Integration (inbound)");

        inbound.MapPost("/erp/orders", async (HttpContext http, ErpInboundService s, CancellationToken ct) =>
        {
            var (body, denied) = await AuthenticateAsync(http, s, "erp", ct).ConfigureAwait(false);
            if (denied is not null)
            {
                return denied;
            }

            var result = await s.ReceiveOrderAsync(body, ct).ConfigureAwait(false);
            return result.Outcome switch
            {
                InboundOutcome.Created => Results.Created($"/api/v1/orders/{result.OrderNo}", new { orderNo = result.OrderNo }),
                InboundOutcome.Duplicate => Results.Ok(new { orderNo = result.OrderNo, duplicate = true }),
                InboundOutcome.Conflict => Results.Problem(result.Error, statusCode: StatusCodes.Status409Conflict, title: "중복 오더번호"),
                _ => Results.Problem(result.Error, statusCode: StatusCodes.Status422UnprocessableEntity, title: "검증 실패"),
            };
        }).Accepts<ErpOrderRequest>("application/json");

        inbound.MapPost("/pipeline/batches", async (HttpContext http, ErpInboundService auth, PipelineReceiptService s, CancellationToken ct) =>
        {
            var (body, denied) = await AuthenticateAsync(http, auth, "pipeline", ct).ConfigureAwait(false);
            if (denied is not null)
            {
                return denied;
            }

            PipelineBatchRequest? request;
            try
            {
                request = System.Text.Json.JsonSerializer.Deserialize<PipelineBatchRequest>(body, System.Text.Json.JsonSerializerOptions.Web);
            }
            catch (System.Text.Json.JsonException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status422UnprocessableEntity, title: "JSON 형식 오류");
            }

            if (request is null)
            {
                return Results.Problem("본문이 비었습니다.", statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            var result = await s.ReceiveAsync(request, ct).ConfigureAwait(false);
            return result.AlreadyPosted ? Results.Ok(result) : Results.Created($"/api/v1/inventory/ledger?entry={result.LedgerEntryId}", result);
        }).Accepts<PipelineBatchRequest>("application/json");
    }

    private static async Task<(string Body, IResult? Denied)> AuthenticateAsync(HttpContext http, ErpInboundService s, string system, CancellationToken ct)
    {
        http.Request.EnableBuffering();
        using var reader = new StreamReader(http.Request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        var failure = s.Authenticate(http.Request.Headers["X-Api-Key"], http.Request.Headers["X-Timestamp"], http.Request.Headers["X-Signature"], body);
        if (failure is not null)
        {
            return (body, Results.Problem(failure.Error, statusCode: StatusCodes.Status401Unauthorized, title: "연계 인증 실패"));
        }

        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, $"integration:{system}"), new Claim(ClaimTypes.Role, Roles.Operator)], "Integration"));
        return (body, null);
    }
}
