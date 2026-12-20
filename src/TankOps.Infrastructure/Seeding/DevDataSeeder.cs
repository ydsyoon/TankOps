using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Common;
using TankOps.Domain.Gauging;
using TankOps.Domain.Inventory;
using TankOps.Domain.MasterData;
using TankOps.Domain.Settlements;
using TankOps.Infrastructure.Identity;
using TankOps.Infrastructure.Persistence;

namespace TankOps.Infrastructure.Seeding;

/// <summary>
/// 개발·시연용 가상 데이터(화주 5, 제품 6, 탱크 12, 기초재고, 역할별 사용자).
/// 사용자 비밀번호는 기본값 없이 설정 "Seed:UserPassword" 로만 받는다(없으면 기동 실패).
/// </summary>
public sealed partial class DevDataSeeder(
    TankOpsDbContext db,
    IClock clock,
    IServiceProvider services,
    IConfiguration configuration,
    ILogger<DevDataSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedMasterDataAsync(ct).ConfigureAwait(false);
        await SeedOpeningStockAsync(ct).ConfigureAwait(false);
        await SeedOperationsAsync(ct).ConfigureAwait(false);
        await SeedUsersAsync(ct).ConfigureAwait(false);
    }

    private async Task SeedMasterDataAsync(CancellationToken ct)
    {
        if (await db.Owners.AnyAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        db.Owners.AddRange(
            Owner.Create("OWN-001", "한빛에너지(가상)", "101-81-00001"),
            Owner.Create("OWN-002", "동해석유(가상)", "101-81-00002"),
            Owner.Create("OWN-003", "울산케미칼(가상)", "101-81-00003"),
            Owner.Create("OWN-004", "태화트레이딩(가상)", "101-81-00004"),
            Owner.Create("OWN-005", "남구물류(가상)", "101-81-00005"));

        db.Products.AddRange(
            Product.Create("GSL", "휘발유", VcfGroup.Gasoline, 735.0m, isBonded: false),
            Product.Create("DSL", "초저유황 경유", VcfGroup.FuelOil, 845.0m, isBonded: false),
            Product.Create("KER", "등유", VcfGroup.JetFuel, 795.0m, isBonded: false),
            Product.Create("JA1", "항공유 Jet A-1", VcfGroup.JetFuel, 800.0m, isBonded: true),
            Product.Create("NAP", "나프타", VcfGroup.Gasoline, 700.0m, isBonded: true),
            Product.Create("BFO", "벙커C유", VcfGroup.FuelOil, 980.0m, isBonded: false, lossTolerancePct: 0.30m));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        var products = await db.Products.ToDictionaryAsync(p => p.Code, p => p.Id, ct).ConfigureAwait(false);
        (string Code, decimal Capacity, string Product)[] tanks =
        [
            ("T-101", 5_000_000, "GSL"), ("T-102", 5_000_000, "GSL"),
            ("T-103", 8_000_000, "DSL"), ("T-104", 8_000_000, "DSL"), ("T-105", 8_000_000, "DSL"),
            ("T-106", 3_000_000, "KER"), ("T-107", 4_000_000, "JA1"), ("T-108", 4_000_000, "JA1"),
            ("T-109", 10_000_000, "NAP"), ("T-110", 10_000_000, "NAP"),
            ("T-111", 6_000_000, "BFO"), ("T-112", 2_000_000, "DSL"),
        ];
        db.Tanks.AddRange(tanks.Select(t => Tank.Create(t.Code, t.Capacity, 95m, products[t.Product])));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        LogSeeded(logger, "기준정보");
    }

    private async Task SeedOpeningStockAsync(CancellationToken ct)
    {
        if (await db.LedgerEntries.AnyAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        var owners = await db.Owners.ToDictionaryAsync(o => o.Code, o => o.Id, ct).ConfigureAwait(false);
        var tanks = await db.Tanks.ToDictionaryAsync(t => t.Code, ct).ConfigureAwait(false);
        var density = await db.Products.ToDictionaryAsync(p => p.Id, p => p.RefDensity15, ct).ConfigureAwait(false);

        // 기초재고 이관(가상): 공동 보관 예시로 한 탱크에 여러 화주를 둔다.
        (string Owner, string Tank, decimal QtyL15)[] opening =
        [
            ("OWN-001", "T-101", 2_100_000), ("OWN-002", "T-101", 900_000),
            ("OWN-001", "T-103", 3_500_000), ("OWN-003", "T-103", 1_800_000),
            ("OWN-003", "T-104", 4_200_000), ("OWN-004", "T-105", 2_600_000),
            ("OWN-002", "T-106", 1_250_000), ("OWN-005", "T-107", 1_900_000),
            ("OWN-003", "T-109", 6_400_000), ("OWN-004", "T-111", 3_300_000),
        ];

        var date = clock.BusinessDate.AddDays(-1);
        foreach (var (ownerCode, tankCode, qty) in opening)
        {
            var tank = tanks[tankCode];
            var productId = tank.ProductId!.Value;
            var ownerId = owners[ownerCode];
            var mass = RoundingPolicy.Quantity(qty * (density[productId] - 1.1m) / 1000m);
            var entry = LedgerEntry.Post(
                LedgerTxnType.Receipt, ownerId, tank.Id, productId,
                StandardVolume.FromLiters(qty), Mass.FromKilograms(mass), date,
                "OPENING", 0, $"OPENING:{ownerCode}:{tankCode}", "system", clock.Now, memo: "기초재고 이관(가상)");

            var stock = await db.OwnerStocks.FindAsync([ownerId, productId], ct).ConfigureAwait(false);
            if (stock is null)
            {
                stock = OwnerStock.Open(ownerId, productId);
                db.OwnerStocks.Add(stock);
            }

            var balance = InventoryBalance.Open(ownerId, tank.Id, productId);
            db.InventoryBalances.Add(balance);
            InventoryPosting.Apply(entry, stock, balance, lastClosedDate: null);
            db.LedgerEntries.Add(entry);
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        LogSeeded(logger, "기초재고");
    }

    /// <summary>P2·P3 기준정보: 검정표(탱크 높이 20 m 원통 근사), 차량·기사·Bay, 화주 계약.</summary>
    private async Task SeedOperationsAsync(CancellationToken ct)
    {
        if (!await db.StrappingTables.AnyAsync(ct).ConfigureAwait(false))
        {
            var effective = clock.BusinessDate.AddYears(-1);
            foreach (var tank in await db.Tanks.AsNoTracking().ToListAsync(ct).ConfigureAwait(false))
            {
                db.StrappingTables.Add(StrappingTable.Create(tank.Id, 1, effective, StrappingTable.CylindricalRows(tank.CapacityL, 20_000), "가상 검정(원통 근사)"));
            }
        }

        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Code, o => o.Id, ct).ConfigureAwait(false);
        if (!await db.Vehicles.AnyAsync(ct).ConfigureAwait(false))
        {
            var today = clock.BusinessDate;
            (string Plate, string Carrier, decimal Gross, decimal Tare, decimal Comp, int InspectionDays, string[] Owners)[] vehicles =
            [
                ("울산80아1001", "태화탱크로리(가상)", 40_000, 15_000, 30_000, 300, ["OWN-001", "OWN-002", "OWN-003"]),
                ("울산80아1002", "태화탱크로리(가상)", 40_000, 14_800, 30_000, 200, ["OWN-001", "OWN-003", "OWN-004"]),
                ("울산80아1003", "남구운수(가상)", 33_000, 12_500, 24_000, 120, ["OWN-002", "OWN-005"]),
                ("울산80아1004", "남구운수(가상)", 40_000, 15_200, 32_000, 90, ["OWN-003", "OWN-004"]),
                ("울산80아1005", "동해수송(가상)", 25_000, 10_000, 16_000, -5, ["OWN-001"]),
            ];
            foreach (var v in vehicles)
            {
                var vehicle = Vehicle.Create(v.Plate, v.Carrier, v.Gross, v.Tare, v.Comp, today.AddDays(v.InspectionDays));
                foreach (var code in v.Owners)
                {
                    vehicle.PermitOwner(owners[code]);
                }

                db.Vehicles.Add(vehicle);
            }

            db.Drivers.AddRange(
                Driver.Create("김운전(가상)", "HZ-2024-0001", today.AddYears(2)),
                Driver.Create("이수송(가상)", "HZ-2024-0002", today.AddYears(1)),
                Driver.Create("박탱크(가상)", "HZ-2023-0107", today.AddMonths(3)),
                Driver.Create("최만료(가상)", "HZ-2021-0033", today.AddDays(-10)));

            var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Code, p => p.Id, ct).ConfigureAwait(false);
            db.LoadingBays.AddRange(
                LoadingBay.Create("BAY-1", 1, products["GSL"]),
                LoadingBay.Create("BAY-2", 2, products["DSL"]),
                LoadingBay.Create("BAY-3", 3, products["DSL"]),
                LoadingBay.Create("BAY-4", 4, null));
        }

        if (!await db.Contracts.AnyAsync(ct).ConfigureAwait(false))
        {
            var from = new DateOnly(clock.BusinessDate.Year - 1, 1, 1);
            var to = new DateOnly(clock.BusinessDate.Year + 2, 12, 31);
            var prices = new (string Owner, decimal Storage, decimal Min, decimal Truck, decimal Vessel, decimal Pipe)[]
            {
                ("OWN-001", 3_100, 5_000_000, 1_250, 850, 600),
                ("OWN-002", 3_300, 3_000_000, 1_300, 900, 650),
                ("OWN-003", 2_900, 8_000_000, 1_200, 800, 550),
                ("OWN-004", 3_200, 4_000_000, 1_280, 870, 620),
                ("OWN-005", 3_400, 2_000_000, 1_350, 920, 680),
            };
            foreach (var (owner, i) in prices.Select((p, i) => (p, i)))
            {
                db.Contracts.Add(Contract.Create($"CT-{from.Year}-{i + 1:D3}", owners[owner.Owner], from, to, owner.Storage, owner.Min, owner.Truck, owner.Vessel, owner.Pipe));
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        LogSeeded(logger, "운영 기준정보");
    }

    private async Task SeedUsersAsync(CancellationToken ct)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = services.GetRequiredService<UserManager<AppUser>>();

        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role).ConfigureAwait(false))
            {
                Check(await roleManager.CreateAsync(new IdentityRole(role)).ConfigureAwait(false));
            }
        }

        if (await userManager.Users.AnyAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        var password = configuration["Seed:UserPassword"];
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
        {
            throw new InvalidOperationException("Seed:UserPassword(12자 이상)를 환경변수 Seed__UserPassword 또는 User Secrets 로 설정하세요.");
        }

        var ownerViewerOwnerId = await db.Owners.Where(o => o.Code == "OWN-001").Select(o => o.Id).SingleAsync(ct).ConfigureAwait(false);
        (string UserName, string Display, string[] Roles, int? OwnerId)[] users =
        [
            ("admin", "시스템 관리자", [Roles.Admin, Roles.Operator, Roles.Supervisor], null),
            ("op1", "운영 담당", [Roles.Operator], null),
            ("wc1", "계근원", [Roles.WeighClerk], null),
            ("sv1", "운영 책임자", [Roles.Supervisor], null),
            ("ac1", "정산 담당", [Roles.Accountant], null),
            ("ov1", "화주 조회(한빛에너지)", [Roles.OwnerViewer], ownerViewerOwnerId),
        ];

        foreach (var u in users)
        {
            var user = new AppUser { UserName = u.UserName, DisplayName = u.Display, OwnerId = u.OwnerId, EmailConfirmed = true };
            Check(await userManager.CreateAsync(user, password).ConfigureAwait(false));
            Check(await userManager.AddToRolesAsync(user, u.Roles).ConfigureAwait(false));
        }

        LogSeeded(logger, "사용자");
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "시드 데이터 생성: {What}")]
    private static partial void LogSeeded(ILogger logger, string what);
}
