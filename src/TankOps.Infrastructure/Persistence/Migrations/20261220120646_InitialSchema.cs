using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TankOps.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261220120646_InitialSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "sec");

        migrationBuilder.EnsureSchema(
            name: "stl");

        migrationBuilder.EnsureSchema(
            name: "inv");

        migrationBuilder.EnsureSchema(
            name: "ord");

        migrationBuilder.EnsureSchema(
            name: "md");

        migrationBuilder.CreateSequence(
            name: "OrderNoSeq",
            schema: "ord");

        migrationBuilder.CreateTable(
            name: "AspNetRoles",
            schema: "sec",
            columns: table => new
            {
                Id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                NormalizedName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetRoles", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUsers",
            schema: "sec",
            columns: table => new
            {
                Id = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                DisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                OwnerId = table.Column<int>(type: "int", nullable: true),
                UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                NormalizedUserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                NormalizedEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                EmailConfirmed = table.Column<bool>(type: "bit", nullable: false),
                PasswordHash = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                SecurityStamp = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ConcurrencyStamp = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PhoneNumber = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                PhoneNumberConfirmed = table.Column<bool>(type: "bit", nullable: false),
                TwoFactorEnabled = table.Column<bool>(type: "bit", nullable: false),
                LockoutEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                LockoutEnabled = table.Column<bool>(type: "bit", nullable: false),
                AccessFailedCount = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUsers", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DailyClose",
            schema: "stl",
            columns: table => new
            {
                BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                ClosedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DailyClose", x => x.BusinessDate);
            });

        migrationBuilder.CreateTable(
            name: "Owner",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                BizRegNo = table.Column<string>(type: "char(10)", unicode: false, fixedLength: true, maxLength: 10, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Owner", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Product",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                VcfGroup = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                RefDensity15 = table.Column<decimal>(type: "decimal(7,1)", precision: 7, scale: 1, nullable: false),
                IsBonded = table.Column<bool>(type: "bit", nullable: false),
                LossTolerancePct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                IsActive = table.Column<bool>(type: "bit", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Product", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "AspNetRoleClaims",
            schema: "sec",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RoleId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ClaimType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ClaimValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "sec",
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserClaims",
            schema: "sec",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ClaimType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                ClaimValue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                table.ForeignKey(
                    name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "sec",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserLogins",
            schema: "sec",
            columns: table => new
            {
                LoginProvider = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ProviderKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                ProviderDisplayName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                table.ForeignKey(
                    name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "sec",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserRoles",
            schema: "sec",
            columns: table => new
            {
                UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RoleId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                    column: x => x.RoleId,
                    principalSchema: "sec",
                    principalTable: "AspNetRoles",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "sec",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "AspNetUserTokens",
            schema: "sec",
            columns: table => new
            {
                UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                LoginProvider = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Value = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                table.ForeignKey(
                    name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                    column: x => x.UserId,
                    principalSchema: "sec",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Order",
            schema: "ord",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OrderNo = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                ErpOrderNo = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: true),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                Direction = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                Mode = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                PlannedQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                CompletedQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                Status = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                ValidTo = table.Column<DateOnly>(type: "date", nullable: false),
                CustomsClearedQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: true),
                Remarks = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                StatusReason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Order", x => x.Id);
                table.CheckConstraint("CK_Order_Period", "[ValidTo] >= [ValidFrom]");
                table.ForeignKey(
                    name: "FK_Order_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Order_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OwnerStock",
            schema: "inv",
            columns: table => new
            {
                OwnerId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                BookQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                BookMass = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                ReservedQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                HeldQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OwnerStock", x => new { x.OwnerId, x.ProductId });
                table.CheckConstraint("CK_OwnerStock_Available", "[BookQty] - [ReservedQty] - [HeldQty] >= 0");
                table.CheckConstraint("CK_OwnerStock_NonNegative", "[BookQty] >= 0 AND [ReservedQty] >= 0 AND [HeldQty] >= 0");
                table.ForeignKey(
                    name: "FK_OwnerStock_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OwnerStock_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Tank",
            schema: "md",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Code = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: true),
                CapacityL = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                SafeFillPct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                OpState = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                SettleUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Tank", x => x.Id);
                table.CheckConstraint("CK_Tank_SafeFill", "[SafeFillPct] > 0 AND [SafeFillPct] <= 100");
                table.ForeignKey(
                    name: "FK_Tank_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Reservation",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OrderId = table.Column<long>(type: "bigint", nullable: false),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                Qty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                ConsumedQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                Status = table.Column<string>(type: "varchar(10)", unicode: false, maxLength: 10, nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Reservation", x => x.Id);
                table.CheckConstraint("CK_Reservation_Consumed", "[ConsumedQty] >= 0 AND [ConsumedQty] <= [Qty]");
                table.ForeignKey(
                    name: "FK_Reservation_Order_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "ord",
                    principalTable: "Order",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "InventoryBalance",
            schema: "inv",
            columns: table => new
            {
                OwnerId = table.Column<int>(type: "int", nullable: false),
                TankId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                Qty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                MassKg = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_InventoryBalance", x => new { x.OwnerId, x.TankId });
                table.CheckConstraint("CK_InventoryBalance_NonNegative", "[Qty] >= 0");
                table.ForeignKey(
                    name: "FK_InventoryBalance_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryBalance_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_InventoryBalance_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LedgerEntry",
            schema: "inv",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                OwnerId = table.Column<int>(type: "int", nullable: false),
                TankId = table.Column<int>(type: "int", nullable: false),
                ProductId = table.Column<int>(type: "int", nullable: false),
                TxnType = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                Qty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                MassKg = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false),
                BusinessDate = table.Column<DateOnly>(type: "date", nullable: false),
                RefType = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: false),
                RefId = table.Column<long>(type: "bigint", nullable: false),
                ReversalOfEntryId = table.Column<long>(type: "bigint", nullable: true),
                IdempotencyKey = table.Column<string>(type: "varchar(80)", unicode: false, maxLength: 80, nullable: false),
                PostedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                PostedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ApprovedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Memo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LedgerEntry", x => x.Id);
                table.CheckConstraint("CK_LedgerEntry_NonZero", "[Qty] <> 0");
                table.ForeignKey(
                    name: "FK_LedgerEntry_LedgerEntry_ReversalOfEntryId",
                    column: x => x.ReversalOfEntryId,
                    principalSchema: "inv",
                    principalTable: "LedgerEntry",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LedgerEntry_Owner_OwnerId",
                    column: x => x.OwnerId,
                    principalSchema: "md",
                    principalTable: "Owner",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LedgerEntry_Product_ProductId",
                    column: x => x.ProductId,
                    principalSchema: "md",
                    principalTable: "Product",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LedgerEntry_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OrderTank",
            schema: "ord",
            columns: table => new
            {
                TankId = table.Column<int>(type: "int", nullable: false),
                OrderId = table.Column<long>(type: "bigint", nullable: false),
                AllocatedQty = table.Column<decimal>(type: "decimal(18,0)", precision: 18, scale: 0, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrderTank", x => new { x.OrderId, x.TankId });
                table.ForeignKey(
                    name: "FK_OrderTank_Order_OrderId",
                    column: x => x.OrderId,
                    principalSchema: "ord",
                    principalTable: "Order",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_OrderTank_Tank_TankId",
                    column: x => x.TankId,
                    principalSchema: "md",
                    principalTable: "Tank",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AspNetRoleClaims_RoleId",
            schema: "sec",
            table: "AspNetRoleClaims",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "RoleNameIndex",
            schema: "sec",
            table: "AspNetRoles",
            column: "NormalizedName",
            unique: true,
            filter: "[NormalizedName] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserClaims_UserId",
            schema: "sec",
            table: "AspNetUserClaims",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserLogins_UserId",
            schema: "sec",
            table: "AspNetUserLogins",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_AspNetUserRoles_RoleId",
            schema: "sec",
            table: "AspNetUserRoles",
            column: "RoleId");

        migrationBuilder.CreateIndex(
            name: "EmailIndex",
            schema: "sec",
            table: "AspNetUsers",
            column: "NormalizedEmail");

        migrationBuilder.CreateIndex(
            name: "UserNameIndex",
            schema: "sec",
            table: "AspNetUsers",
            column: "NormalizedUserName",
            unique: true,
            filter: "[NormalizedUserName] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryBalance_ProductId",
            schema: "inv",
            table: "InventoryBalance",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_InventoryBalance_TankId",
            schema: "inv",
            table: "InventoryBalance",
            column: "TankId");

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntry_IdempotencyKey",
            schema: "inv",
            table: "LedgerEntry",
            column: "IdempotencyKey",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntry_OwnerId_BusinessDate",
            schema: "inv",
            table: "LedgerEntry",
            columns: new[] { "OwnerId", "BusinessDate" })
            .Annotation("SqlServer:Include", new[] { "Qty", "MassKg" });

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntry_ProductId",
            schema: "inv",
            table: "LedgerEntry",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntry_ReversalOfEntryId",
            schema: "inv",
            table: "LedgerEntry",
            column: "ReversalOfEntryId");

        migrationBuilder.CreateIndex(
            name: "IX_LedgerEntry_TankId_BusinessDate",
            schema: "inv",
            table: "LedgerEntry",
            columns: new[] { "TankId", "BusinessDate" });

        migrationBuilder.CreateIndex(
            name: "IX_Order_ErpOrderNo",
            schema: "ord",
            table: "Order",
            column: "ErpOrderNo",
            unique: true,
            filter: "[ErpOrderNo] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Order_OrderNo",
            schema: "ord",
            table: "Order",
            column: "OrderNo",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Order_OwnerId",
            schema: "ord",
            table: "Order",
            column: "OwnerId");

        migrationBuilder.CreateIndex(
            name: "IX_Order_ProductId",
            schema: "ord",
            table: "Order",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_Order_Status_OwnerId",
            schema: "ord",
            table: "Order",
            columns: new[] { "Status", "OwnerId" });

        migrationBuilder.CreateIndex(
            name: "IX_OrderTank_TankId",
            schema: "ord",
            table: "OrderTank",
            column: "TankId");

        migrationBuilder.CreateIndex(
            name: "IX_Owner_Code",
            schema: "md",
            table: "Owner",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_OwnerStock_ProductId",
            schema: "inv",
            table: "OwnerStock",
            column: "ProductId");

        migrationBuilder.CreateIndex(
            name: "IX_Product_Code",
            schema: "md",
            table: "Product",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Reservation_OrderId",
            schema: "inv",
            table: "Reservation",
            column: "OrderId");

        migrationBuilder.CreateIndex(
            name: "IX_Reservation_OwnerId_ProductId",
            schema: "inv",
            table: "Reservation",
            columns: new[] { "OwnerId", "ProductId" },
            filter: "[Status] = 'Active'");

        migrationBuilder.CreateIndex(
            name: "IX_Tank_Code",
            schema: "md",
            table: "Tank",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Tank_ProductId",
            schema: "md",
            table: "Tank",
            column: "ProductId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AspNetRoleClaims",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "AspNetUserClaims",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "AspNetUserLogins",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "AspNetUserRoles",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "AspNetUserTokens",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "DailyClose",
            schema: "stl");

        migrationBuilder.DropTable(
            name: "InventoryBalance",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "LedgerEntry",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "OrderTank",
            schema: "ord");

        migrationBuilder.DropTable(
            name: "OwnerStock",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "Reservation",
            schema: "inv");

        migrationBuilder.DropTable(
            name: "AspNetRoles",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "AspNetUsers",
            schema: "sec");

        migrationBuilder.DropTable(
            name: "Tank",
            schema: "md");

        migrationBuilder.DropTable(
            name: "Order",
            schema: "ord");

        migrationBuilder.DropTable(
            name: "Owner",
            schema: "md");

        migrationBuilder.DropTable(
            name: "Product",
            schema: "md");

        migrationBuilder.DropSequence(
            name: "OrderNoSeq",
            schema: "ord");
    }
}
