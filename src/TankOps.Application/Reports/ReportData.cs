namespace TankOps.Application.Reports;

public sealed record WaybillData(
    string WaybillNo, string TicketNo, string OrderNo, string? ErpOrderNo, DateOnly BusinessDate,
    string OwnerCode, string OwnerName, string ProductCode, string ProductName, string TankCode, string BayCode,
    string VehiclePlate, string Carrier, string DriverName,
    decimal GovL, decimal TemperatureC, decimal Density15, decimal Vcf, decimal GsvL15, decimal MassAirKg,
    decimal TareKg, decimal GrossKg, decimal NetKg, decimal DiffPct, string? HoldNote,
    DateTimeOffset IssuedAt, string IssuedBy, bool Reissue);

public sealed record SettlementLineData(int LineNo, string FeeType, string Description, decimal BaseQty, decimal UnitPrice, decimal Amount);

public sealed record SettlementData(
    string SettlementNo, string OwnerCode, string OwnerName, string BizRegNo, string YearMonth, string Status,
    string? CorrectsSettlementNo, IReadOnlyList<SettlementLineData> Lines, decimal Supply, decimal Vat, decimal Total,
    DateTimeOffset? ConfirmedAt, string? ConfirmedBy);

public sealed record DailyInventoryRow(string OwnerCode, string ProductCode, decimal OpeningL15, decimal ReceiptL15, decimal ShipmentL15, decimal TransferL15, decimal GainLossL15, decimal AdjustmentL15, decimal ClosingL15, decimal ClosingMassKg);

public sealed record DailyTankRow(string TankCode, string ProductCode, decimal BookL15, decimal PhysicalL15, decimal DiffL15, decimal DiffPct);

public sealed record DailyInventoryData(DateOnly BusinessDate, IReadOnlyList<DailyInventoryRow> Owners, IReadOnlyList<DailyTankRow> Tanks, DateTimeOffset GeneratedAt);

public sealed record StatementData(DateOnly From, DateOnly To, IReadOnlyList<DailyInventoryRow> Rows);
