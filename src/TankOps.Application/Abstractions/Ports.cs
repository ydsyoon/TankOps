namespace TankOps.Application.Abstractions;

/// <summary>원장 기준 장부 재고(화주 × 탱크, 기준일까지 누계).</summary>
public sealed record BookPosition(int OwnerId, int TankId, int ProductId, decimal QtyL15, decimal MassKg);

/// <summary>화주 수불부 한 줄(FR-21).</summary>
public sealed record StatementRow(int OwnerId, int ProductId, decimal OpeningL15, decimal ReceiptL15, decimal ShipmentL15, decimal TransferL15, decimal GainLossL15, decimal AdjustmentL15, decimal ClosingL15, decimal ClosingMassKg);

/// <summary>정산 저장 프로시저 계산 결과(검증용 대조, 설계서 §7.2).</summary>
public sealed record SettlementCalcRow(string FeeType, decimal BaseQty, decimal UnitPrice, decimal Amount);

/// <summary>집계 조회(ADR-0003: Dapper + SQL/저장 프로시저).</summary>
public interface IReportingQueries
{
    Task<IReadOnlyList<BookPosition>> BookAsOfAsync(DateOnly asOf, CancellationToken ct = default);

    Task<IReadOnlyList<StatementRow>> StatementAsync(DateOnly fromDate, DateOnly toDate, int? ownerId, CancellationToken ct = default);

    Task<IReadOnlyList<SettlementCalcRow>> SettlementBySpAsync(int ownerId, int year, int month, CancellationToken ct = default);

    /// <summary>탱크에 기준일 이후 원장이 있는지(마감 계측을 현재 ATG 값으로 대신할 수 있는지 판단).</summary>
    Task<bool> HasEntriesAfterAsync(int tankId, DateOnly afterDate, CancellationToken ct = default);
}

public enum ErpSendOutcome
{
    Success,
    Transient,
    Permanent,
}

public sealed record ErpSendResult(ErpSendOutcome Outcome, string? Error = null);

/// <summary>ERP 송신 포트(IF-02~04). Idempotency-Key = 메시지 ID.</summary>
public interface IErpClient
{
    Task<ErpSendResult> SendAsync(string messageType, Guid messageId, string payloadJson, CancellationToken ct = default);
}

/// <summary>송장·정산서 PDF, 일일 재고·오더 Excel(M8).</summary>
public interface IReportRenderer
{
    byte[] Waybill(Reports.WaybillData data);

    byte[] SettlementPdf(Reports.SettlementData data);

    byte[] DailyInventoryExcel(Reports.DailyInventoryData data);

    byte[] OrdersExcel(IReadOnlyList<Orders.OrderDto> orders);

    byte[] StatementExcel(Reports.StatementData data);
}
