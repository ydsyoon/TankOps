using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TankOps.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261220130119_OperationsAndSettlement : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "ops");

        migrationBuilder.EnsureSchema(
            name: "fld");

        migrationBuilder.EnsureSchema(
            name: "itf");

        migrationBuilder.EnsureSchema(
            name: "trk");

        migrationBuilder.EnsureSchema(
            name: "vsl");

        migrationBuilder.CreateSequence(
            name: "SettlementNoSeq",
            schema: "ops");

        migrationBuilder.CreateSequence(
            name: "TicketNoSeq",
            schema: "ops");

        migrationBuilder.CreateSequence(
            name: "VesselCallNoSeq",
            schema: "ops");

        migrationBuilder.CreateSequence(
            name: "WaybillNoSeq",
            schema: "ops");

        migrationBuilder.AddColumn<string>(
            name: "ApprovedBy",
            schema: "stl",
            table: "DailyClose",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "HeldReason",
            schema: "stl",
            table: "DailyClose",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RequestedBy",
            schema: "stl",
            table: "DailyClose",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "ApprovalRequest",
            schema: "ops",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Kind = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                RefKey = table.Column<string>(type: "varchar(60)", unicode: false, maxLength: 60, nullable: false),
                Summary = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                Payload = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                RequestedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                DecidedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                DecidedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                DecisionNote = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ApprovalRequest", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AtgSnapshot",
            schema: "fld",
            columns: table => new
            {
                TankId = table.Column<int>(type: "int", nullable: false),
                LevelMm = table.Column<int>(type: "int", nullable: false),
                TemperatureC = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                WaterMm = table.Column<int>(type: "int", nullable: false),
                StatusBits = table.Column<int>(type: "int", nullable: false),
                Counter = table.Column<long>(type: "bigint", nullable: false),
                ReadAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CounterChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AtgSnapshot", x => x.TankId);
                table.ForeignKey(
                    name: "FK_AtgSnapshot_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AuditLog",
            schema: "sec",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                UserName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                EntityType = table.Column<string>(type: "varchar(50)", unicode: false, maxLength: 50, nullable: false),
                EntityKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Action = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                Changes = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditLog", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CloseLine",
            schema: "stl",
            columns: table => new
            {
                TankId = table.Column<int>(type: "int", nullable: false),
                BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                GaugingId = table.Column<long>(type: "bigint", nullable: false),
                BookQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                PhysicalQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                DiffQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                BookMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                PhysicalMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                DiffPct = table.Column<decimal>(type: "decimal(7,3)", precision: 7, scale: 3, nullable: false),
                TolerancePct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CloseLine", x => new { x.BusinessDate, x.TankId });
                table.ForeignKey(
                    name: "FK_CloseLine_DailyClose_BusinessDate",
                    column: x => x.BusinessDate,
                    principalSchema: "stl",
                    principalTable: "DailyClose",
                    principalColumn: "BusinessDate",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_CloseLine_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_CloseLine_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Contract",
            schema: "stl",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                ContractNo = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                ValidTo = table.Column<DateOnly>(type: "date", nullable: false),
                StoragePricePerKlMonth = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                MinStorageFee = table.Column<decimal>(type: "decimal(14,0)", precision: 14, scale: 0, nullable: false),
                HandlingPriceTruck = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                HandlingPriceVessel = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                HandlingPricePipeline = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Contract", x => x.Id);
                table.CheckConstraint("CK_Contract_Period", "[ValidTo] >= [ValidFrom]");
                table.ForeignKey(
                    name: "FK_Contract_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DailyBalance",
            schema: "stl",
            columns: table => new
            {
                BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                ClosingQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                ClosingMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DailyBalance", x => new { x.BusinessDate, x.OwnerId, x.ProductId });
                table.ForeignKey(
                    name: "FK_DailyBalance_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DailyBalance_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Driver",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                LicenseNo = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                QualificationValidTo = table.Column<DateOnly>(type: "date", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Driver", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "InboundMessage",
            schema: "itf",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Source = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                ExternalKey = table.Column<string>(type: "varchar(60)", unicode: false, maxLength: 60, nullable: false),
                BodyHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false),
                Body = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                ReceivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Result = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                ResultRef = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InboundMessage", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "LoadingBay",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                UnitId = table.Column<byte>(type: "tinyint", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: true),
                IsActive = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LoadingBay", x => x.Id);
                table.ForeignKey(
                    name: "FK_LoadingBay_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OutboxMessage",
            schema: "itf",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                MessageType = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                BusinessKey = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                Payload = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                Attempts = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxMessage", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ScaleState",
            schema: "fld",
            columns: table => new
            {
                ScaleId = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                StableKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: true),
                StableAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LastKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: false),
                LastAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ErrorCount = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ScaleState", x => x.ScaleId);
            });

        migrationBuilder.CreateTable(
            name: "Settlement",
            schema: "stl",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                SettlementNo = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                YearMonth = table.Column<string>(type: "char(7)", unicode: false, fixedLength: true, maxLength: 7, nullable: false),
                Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                CorrectsSettlementId = table.Column<long>(type: "bigint", nullable: true),
                SupplyAmount = table.Column<decimal>(type: "decimal(16,0)", precision: 16, scale: 0, nullable: false),
                VatAmount = table.Column<decimal>(type: "decimal(16,0)", precision: 16, scale: 0, nullable: false),
                TotalAmount = table.Column<decimal>(type: "decimal(16,0)", precision: 16, scale: 0, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ConfirmedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ConfirmedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Settlement", x => x.Id);
                table.ForeignKey(
                    name: "FK_Settlement_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Settlement_Settlement_CorrectsSettlementId",
                    column: x => x.CorrectsSettlementId,
                    principalSchema: "stl",
                    principalTable: "Settlement",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "StrappingTable",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TankId = table.Column<int>(type: "int", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false),
                EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false),
                Source = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StrappingTable", x => x.Id);
                table.ForeignKey(
                    name: "FK_StrappingTable_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Vehicle",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                PlateNo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Carrier = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                MaxGrossKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: false),
                NominalTareKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: false),
                CompartmentCapacityL = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: false),
                InspectionValidTo = table.Column<DateOnly>(type: "date", nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Vehicle", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "VesselCall",
            schema: "vsl",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                CallNo = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                VesselName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Berth = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                Eta = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Etd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VesselCall", x => x.Id);
                table.CheckConstraint("CK_VesselCall_Period", "[Etd] > [Eta]");
            });

        migrationBuilder.CreateTable(
            name: "SettlementLine",
            schema: "stl",
            columns: table => new
            {
                LineNo = table.Column<int>(type: "int", nullable: false),
                SettlementId = table.Column<long>(type: "bigint", nullable: false),
                FeeType = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                BaseQty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                UnitPrice = table.Column<decimal>(type: "decimal(14,2)", precision: 14, scale: 2, nullable: false),
                Amount = table.Column<decimal>(type: "decimal(16,0)", precision: 16, scale: 0, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SettlementLine", x => new { x.SettlementId, x.LineNo });
                table.ForeignKey(
                    name: "FK_SettlementLine_Settlement_SettlementId",
                    column: x => x.SettlementId,
                    principalSchema: "stl",
                    principalTable: "Settlement",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "StrappingRow",
            schema: "md",
            columns: table => new
            {
                LevelMm = table.Column<int>(type: "int", nullable: false),
                StrappingTableId = table.Column<int>(type: "int", nullable: false),
                VolumeL = table.Column<decimal>(type: "decimal(18,1)", precision: 18, scale: 1, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StrappingRow", x => new { x.StrappingTableId, x.LevelMm });
                table.ForeignKey(
                    name: "FK_StrappingRow_StrappingTable_StrappingTableId",
                    column: x => x.StrappingTableId,
                    principalSchema: "md",
                    principalTable: "StrappingTable",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TankGauging",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TankId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                StrappingTableId = table.Column<int>(type: "int", nullable: false),
                BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                MeasuredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                Source = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                Purpose = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                LevelMm = table.Column<int>(type: "int", nullable: false),
                WaterMm = table.Column<int>(type: "int", nullable: false),
                TemperatureC = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                Density15 = table.Column<decimal>(type: "decimal(6,1)", precision: 6, scale: 1, nullable: false),
                Tov = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                FreeWater = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                Gov = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                Vcf = table.Column<decimal>(type: "decimal(6,5)", precision: 6, scale: 5, nullable: false),
                Gsv = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                MassAir = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                MeasuredBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Memo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TankGauging", x => x.Id);
                table.ForeignKey(
                    name: "FK_TankGauging_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TankGauging_StrappingTable_StrappingTableId",
                    column: x => x.StrappingTableId,
                    principalSchema: "md",
                    principalTable: "StrappingTable",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TankGauging_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TruckTicket",
            schema: "trk",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                TicketNo = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                OrderId = table.Column<long>(type: "bigint", nullable: false),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                VehicleId = table.Column<int>(type: "int", nullable: false),
                DriverId = table.Column<int>(type: "int", nullable: false),
                BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                ArrivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ArrivedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                TareKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: true),
                TareSource = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: true),
                GrossKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: true),
                GrossSource = table.Column<string>(type: "varchar(6)", unicode: false, maxLength: 6, nullable: true),
                BayId = table.Column<int>(type: "int", nullable: true),
                TankId = table.Column<int>(type: "int", nullable: true),
                PresetL15 = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                BatchId = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                BayCommandSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                BatchGovL = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                BatchTemperatureC = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: true),
                BatchDensity15 = table.Column<decimal>(type: "decimal(6,1)", precision: 6, scale: 1, nullable: true),
                BatchVcf = table.Column<decimal>(type: "decimal(6,5)", precision: 6, scale: 5, nullable: true),
                LoadedL15 = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                MeterMassAir = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                WeighNetKg = table.Column<decimal>(type: "decimal(9,0)", precision: 9, scale: 0, nullable: true),
                DiffPct = table.Column<decimal>(type: "decimal(7,3)", precision: 7, scale: 3, nullable: true),
                VerifiedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                HoldReason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                ApprovedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                LedgerEntryId = table.Column<long>(type: "bigint", nullable: true),
                WaybillNo = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                DepartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                CancelReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TruckTicket", x => x.Id);
                table.ForeignKey(
                    name: "FK_TruckTicket_Driver_DriverId",
                    column: x => x.DriverId,
                    principalSchema: "md",
                    principalTable: "Driver",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TruckTicket_LoadingBay_BayId",
                    column: x => x.BayId,
                    principalSchema: "md",
                    principalTable: "LoadingBay",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TruckTicket_Order_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "ord",
                    principalTable: "Order",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TruckTicket_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TruckTicket_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TruckTicket_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TruckTicket_Vehicle_VehicleId",
                    column: x => x.VehicleId,
                    principalSchema: "md",
                    principalTable: "Vehicle",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "VehicleOwner",
            schema: "md",
            columns: table => new
            {
                OwnerId = table.Column<int>(type: "int", nullable: false),
                VehicleId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VehicleOwner", x => new { x.VehicleId, x.OwnerId });
                table.ForeignKey(
                    name: "FK_VehicleOwner_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_VehicleOwner_Vehicle_VehicleId",
                    column: x => x.VehicleId,
                    principalSchema: "md",
                    principalTable: "Vehicle",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "VesselOperation",
            schema: "vsl",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                VesselCallId = table.Column<int>(type: "int", nullable: false),
                OrderId = table.Column<long>(type: "bigint", nullable: false),
                Direction = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                DocumentQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                MeasuredQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                MeasuredMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                DiffPct = table.Column<decimal>(type: "decimal(7,3)", precision: 7, scale: 3, nullable: true),
                ClaimFlag = table.Column<bool>(type: "bit", nullable: false),
                FinalizedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                FinalizedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VesselOperation", x => x.Id);
                table.ForeignKey(
                    name: "FK_VesselOperation_Order_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "ord",
                    principalTable: "Order",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_VesselOperation_VesselCall_VesselCallId",
                    column: x => x.VesselCallId,
                    principalSchema: "vsl",
                    principalTable: "VesselCall",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "VesselOpTank",
            schema: "vsl",
            columns: table => new
            {
                TankId = table.Column<int>(type: "int", nullable: false),
                VesselOperationId = table.Column<long>(type: "bigint", nullable: false),
                BeforeGaugingId = table.Column<long>(type: "bigint", nullable: false),
                BeforeMeasuredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                BeforeGsv = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                BeforeMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                AfterGaugingId = table.Column<long>(type: "bigint", nullable: true),
                AfterGsv = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                AfterMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_VesselOpTank", x => new { x.VesselOperationId, x.TankId });
                table.ForeignKey(
                    name: "FK_VesselOpTank_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_VesselOpTank_VesselOperation_VesselOperationId",
                    column: x => x.VesselOperationId,
                    principalSchema: "vsl",
                    principalTable: "VesselOperation",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ApprovalRequest_Status_Kind",
            schema: "ops",
            table: "ApprovalRequest",
            columns: new[] { "Status", "Kind" });

        migrationBuilder.CreateIndex(
            name: "UX_ApprovalRequest_PendingRef",
            schema: "ops",
            table: "ApprovalRequest",
            column: "RefKey",
            unique: true,
            filter: "[Status] = 'Pending'");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_At",
            schema: "sec",
            table: "AuditLog",
            column: "At");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_EntityType_EntityKey",
            schema: "sec",
            table: "AuditLog",
            columns: new[] { "EntityType", "EntityKey" });

        migrationBuilder.CreateIndex(
            name: "IX_CloseLine_ProductId",
            schema: "stl",
            table: "CloseLine",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_CloseLine_TankId",
            schema: "stl",
            table: "CloseLine",
            column: "TankId");

        migrationBuilder.CreateIndex(
            name: "IX_Contract_ContractNo",
            schema: "stl",
            table: "Contract",
            column: "ContractNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Contract_OwnerId_ValidFrom",
            schema: "stl",
            table: "Contract",
            columns: new[] { "OwnerId", "ValidFrom" });

        migrationBuilder.CreateIndex(
            name: "IX_DailyBalance_OwnerId_BusinessDate",
            schema: "stl",
            table: "DailyBalance",
            columns: new[] { "OwnerId", "BusinessDate" });

        migrationBuilder.CreateIndex(
            name: "IX_DailyBalance_ProductId",
            schema: "stl",
            table: "DailyBalance",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_Driver_LicenseNo",
            schema: "md",
            table: "Driver",
            column: "LicenseNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_InboundMessage_Source_ExternalKey",
            schema: "itf",
            table: "InboundMessage",
            columns: new[] { "Source", "ExternalKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LoadingBay_Code",
            schema: "md",
            table: "LoadingBay",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LoadingBay_ProductId",
            schema: "md",
            table: "LoadingBay",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_LoadingBay_UnitId",
            schema: "md",
            table: "LoadingBay",
            column: "UnitId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_BusinessKey",
            schema: "itf",
            table: "OutboxMessage",
            column: "BusinessKey");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxMessage_Due",
            schema: "itf",
            table: "OutboxMessage",
            columns: new[] { "Status", "NextAttemptAt" },
            filter: "[Status] IN ('Pending','Retrying')");

        migrationBuilder.CreateIndex(
            name: "IX_Settlement_CorrectsSettlementId",
            schema: "stl",
            table: "Settlement",
            column: "CorrectsSettlementId");

        migrationBuilder.CreateIndex(
            name: "IX_Settlement_SettlementNo",
            schema: "stl",
            table: "Settlement",
            column: "SettlementNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_Settlement_OneDraft",
            schema: "stl",
            table: "Settlement",
            columns: new[] { "OwnerId", "YearMonth" },
            unique: true,
            filter: "[Status] = 'Draft'");

        migrationBuilder.CreateIndex(
            name: "IX_StrappingTable_TankId_Version",
            schema: "md",
            table: "StrappingTable",
            columns: new[] { "TankId", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "UX_StrappingTable_Active",
            schema: "md",
            table: "StrappingTable",
            column: "TankId",
            unique: true,
            filter: "[IsActive] = 1");

        migrationBuilder.CreateIndex(
            name: "IX_TankGauging_ProductId",
            schema: "inv",
            table: "TankGauging",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_TankGauging_StrappingTableId",
            schema: "inv",
            table: "TankGauging",
            column: "StrappingTableId");

        migrationBuilder.CreateIndex(
            name: "IX_TankGauging_TankId_BusinessDate_Purpose",
            schema: "inv",
            table: "TankGauging",
            columns: new[] { "TankId", "BusinessDate", "Purpose" });

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_BatchId",
            schema: "trk",
            table: "TruckTicket",
            column: "BatchId",
            unique: true,
            filter: "[BatchId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_BayId",
            schema: "trk",
            table: "TruckTicket",
            column: "BayId");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_BusinessDate_Status",
            schema: "trk",
            table: "TruckTicket",
            columns: new[] { "BusinessDate", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_DriverId",
            schema: "trk",
            table: "TruckTicket",
            column: "DriverId");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_OrderId",
            schema: "trk",
            table: "TruckTicket",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_OwnerId",
            schema: "trk",
            table: "TruckTicket",
            column: "OwnerId");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_ProductId",
            schema: "trk",
            table: "TruckTicket",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_TankId",
            schema: "trk",
            table: "TruckTicket",
            column: "TankId");

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_TicketNo",
            schema: "trk",
            table: "TruckTicket",
            column: "TicketNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TruckTicket_WaybillNo",
            schema: "trk",
            table: "TruckTicket",
            column: "WaybillNo",
            unique: true,
            filter: "[WaybillNo] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "UX_TruckTicket_OpenVehicle",
            schema: "trk",
            table: "TruckTicket",
            column: "VehicleId",
            unique: true,
            filter: "[Status] IN ('Arrived','TareWeighed','BayAssigned','Loading','Loaded','GrossWeighed','Verified','Held','Invoiced')");

        migrationBuilder.CreateIndex(
            name: "IX_Vehicle_PlateNo",
            schema: "md",
            table: "Vehicle",
            column: "PlateNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_VehicleOwner_OwnerId",
            schema: "md",
            table: "VehicleOwner",
            column: "OwnerId");

        migrationBuilder.CreateIndex(
            name: "IX_VesselCall_Berth_Eta",
            schema: "vsl",
            table: "VesselCall",
            columns: new[] { "Berth", "Eta" });

        migrationBuilder.CreateIndex(
            name: "IX_VesselCall_CallNo",
            schema: "vsl",
            table: "VesselCall",
            column: "CallNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_VesselOperation_OrderId",
            schema: "vsl",
            table: "VesselOperation",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_VesselOperation_VesselCallId",
            schema: "vsl",
            table: "VesselOperation",
            column: "VesselCallId");

        migrationBuilder.CreateIndex(
            name: "IX_VesselOpTank_TankId",
            schema: "vsl",
            table: "VesselOpTank",
            column: "TankId");

        migrationBuilder.Sql(SqlScripts.Read("procedures/usp_Settlement_Calculate.sql"));

        // 경유 기준 밀도 보정: 834.2 는 FuelOil VCF 적용 범위(839~1075) 밖이라 환산이 거절된다(BR-15).
        migrationBuilder.Sql("UPDATE md.Product SET RefDensity15 = 845.0 WHERE Code = 'DSL' AND RefDensity15 = 834.2;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS stl.usp_Settlement_Calculate;");

        migrationBuilder.DropTable(
            name: "ApprovalRequest",
            schema: "ops");

        migrationBuilder.DropTable(
            name: "AtgSnapshot",
            schema: "fld");

        migrationBuilder.DropTable(
            name: "AuditLog",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "CloseLine",
            schema: "stl");

        migrationBuilder.DropTable(
            name: "Contract",
            schema: "stl");

        migrationBuilder.DropTable(
            name: "DailyBalance",
            schema: "stl");

        migrationBuilder.DropTable(
            name: "InboundMessage",
            schema: "itf");

        migrationBuilder.DropTable(
            name: "OutboxMessage",
            schema: "itf");

        migrationBuilder.DropTable(
            name: "ScaleState",
            schema: "fld");

        migrationBuilder.DropTable(
            name: "SettlementLine",
            schema: "stl");

        migrationBuilder.DropTable(
            name: "StrappingRow",
            schema: "md");

        migrationBuilder.DropTable(
            name: "TankGauging",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "TruckTicket",
            schema: "trk");

        migrationBuilder.DropTable(
            name: "VehicleOwner",
            schema: "md");

        migrationBuilder.DropTable(
            name: "VesselOpTank",
            schema: "vsl");

        migrationBuilder.DropTable(
            name: "Settlement",
            schema: "stl");

        migrationBuilder.DropTable(
            name: "StrappingTable",
            schema: "md");

        migrationBuilder.DropTable(
            name: "Driver",
            schema: "md");

        migrationBuilder.DropTable(
            name: "LoadingBay",
            schema: "md");

        migrationBuilder.DropTable(
            name: "Vehicle",
            schema: "md");

        migrationBuilder.DropTable(
            name: "VesselOperation",
            schema: "vsl");

        migrationBuilder.DropTable(
            name: "VesselCall",
            schema: "vsl");

        migrationBuilder.DropColumn(
            name: "ApprovedBy",
            schema: "stl",
            table: "DailyClose");

        migrationBuilder.DropColumn(
            name: "HeldReason",
            schema: "stl",
            table: "DailyClose");

        migrationBuilder.DropColumn(
            name: "RequestedBy",
            schema: "stl",
            table: "DailyClose");

        migrationBuilder.DropSequence(
            name: "SettlementNoSeq",
            schema: "ops");

        migrationBuilder.DropSequence(
            name: "TicketNoSeq",
            schema: "ops");

        migrationBuilder.DropSequence(
            name: "VesselCallNoSeq",
            schema: "ops");

        migrationBuilder.DropSequence(
            name: "WaybillNoSeq",
            schema: "ops");
    }
}
