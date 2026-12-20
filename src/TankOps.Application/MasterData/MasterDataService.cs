using Microsoft.EntityFrameworkCore;
using TankOps.Application.Abstractions;
using TankOps.Application.Common;
using TankOps.Domain.Common;
using TankOps.Domain.MasterData;

namespace TankOps.Application.MasterData;

public sealed record OwnerDto(int Id, string Code, string Name, string BizRegNo, bool IsActive);

public sealed record ProductDto(int Id, string Code, string Name, VcfGroup VcfGroup, decimal RefDensity15, bool IsBonded, decimal LossTolerancePct);

public sealed record TankDto(int Id, string Code, string? ProductCode, decimal CapacityL, decimal SafeFillPct, TankOpState OpState, decimal StockL15);

public sealed record VehicleDto(int Id, string PlateNo, string Carrier, decimal MaxGrossKg, decimal NominalTareKg, decimal CompartmentCapacityL, DateOnly InspectionValidTo, bool IsActive, IReadOnlyList<string> PermittedOwners);

public sealed record DriverDto(int Id, string Name, string LicenseNo, DateOnly QualificationValidTo, bool IsActive);

public sealed record BayDto(int Id, string Code, byte UnitId, string? ProductCode, bool IsActive);

public sealed class MasterDataService(IAppDbContext db, ICurrentUser user)
{
    public async Task<IReadOnlyList<OwnerDto>> GetOwnersAsync(CancellationToken ct = default) =>
        await db.Owners.AsNoTracking()
            .Where(o => user.OwnerScopeId == null || o.Id == user.OwnerScopeId)
            .OrderBy(o => o.Code)
            .Select(o => new OwnerDto(o.Id, o.Code, o.Name, o.BizRegNo, o.IsActive))
            .ToListAsync(ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<ProductDto>> GetProductsAsync(CancellationToken ct = default) =>
        await db.Products.AsNoTracking()
            .OrderBy(p => p.Code)
            .Select(p => new ProductDto(p.Id, p.Code, p.Name, p.VcfGroup, p.RefDensity15, p.IsBonded, p.LossTolerancePct))
            .ToListAsync(ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<TankDto>> GetTanksAsync(CancellationToken ct = default)
    {
        var tanks = await db.Tanks.AsNoTracking().OrderBy(t => t.Code).ToListAsync(ct).ConfigureAwait(false);
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var balances = await db.InventoryBalances.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var stockByTank = balances.GroupBy(b => b.TankId).ToDictionary(g => g.Key, g => g.Sum(b => b.Qty.Liters));

        return tanks.Select(t => new TankDto(
            t.Id, t.Code, t.ProductId is { } pid ? products.GetValueOrDefault(pid) : null,
            t.CapacityL, t.SafeFillPct, t.OpState, stockByTank.GetValueOrDefault(t.Id))).ToList();
    }

    public async Task<int> CreateOwnerAsync(string code, string name, string bizRegNo, CancellationToken ct = default)
    {
        EnsureRole(Roles.Admin, Roles.Operator);
        var owner = Owner.Create(code, name, bizRegNo);
        if (await db.Owners.AnyAsync(o => o.Code == owner.Code, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", $"이미 등록된 화주 코드입니다: {owner.Code}");
        }

        db.Owners.Add(owner);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return owner.Id;
    }

    public async Task<int> CreateProductAsync(string code, string name, VcfGroup group, decimal refDensity15, bool isBonded, decimal lossTolerancePct, CancellationToken ct = default)
    {
        EnsureRole(Roles.Admin, Roles.Operator);
        var product = Product.Create(code, name, group, refDensity15, isBonded, lossTolerancePct);
        if (await db.Products.AnyAsync(p => p.Code == product.Code, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", $"이미 등록된 제품 코드입니다: {product.Code}");
        }

        db.Products.Add(product);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return product.Id;
    }

    public async Task<int> CreateTankAsync(string code, decimal capacityL, decimal safeFillPct, string? productCode, CancellationToken ct = default)
    {
        EnsureRole(Roles.Admin, Roles.Operator);
        int? productId = productCode is null ? null : (await db.ProductByCodeAsync(productCode, ct).ConfigureAwait(false)).Id;
        var tank = Tank.Create(code, capacityL, safeFillPct, productId);
        if (await db.Tanks.AnyAsync(t => t.Code == tank.Code, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", $"이미 등록된 탱크 코드입니다: {tank.Code}");
        }

        db.Tanks.Add(tank);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return tank.Id;
    }

    public async Task<IReadOnlyList<VehicleDto>> GetVehiclesAsync(CancellationToken ct = default)
    {
        var owners = await db.Owners.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Code, ct).ConfigureAwait(false);
        var list = await db.Vehicles.AsNoTracking().Include(v => v.Permits).OrderBy(v => v.PlateNo).ToListAsync(ct).ConfigureAwait(false);
        return list.Select(v => new VehicleDto(v.Id, v.PlateNo, v.Carrier, v.MaxGrossKg, v.NominalTareKg, v.CompartmentCapacityL, v.InspectionValidTo, v.IsActive,
            v.Permits.Select(p => owners[p.OwnerId]).OrderBy(c => c, StringComparer.Ordinal).ToList())).ToList();
    }

    public async Task<int> CreateVehicleAsync(string plateNo, string carrier, decimal maxGrossKg, decimal nominalTareKg, decimal compartmentL, DateOnly inspectionValidTo, IReadOnlyList<string> ownerCodes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ownerCodes);
        EnsureRole(Roles.Admin, Roles.Operator);
        var vehicle = Vehicle.Create(plateNo, carrier, maxGrossKg, nominalTareKg, compartmentL, inspectionValidTo);
        if (await db.Vehicles.AnyAsync(v => v.PlateNo == vehicle.PlateNo, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", $"이미 등록된 차량입니다: {vehicle.PlateNo}");
        }

        foreach (var code in ownerCodes)
        {
            vehicle.PermitOwner((await db.OwnerByCodeAsync(code, ct).ConfigureAwait(false)).Id);
        }

        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return vehicle.Id;
    }

    public async Task<IReadOnlyList<DriverDto>> GetDriversAsync(CancellationToken ct = default) =>
        await db.Drivers.AsNoTracking().OrderBy(d => d.Name)
            .Select(d => new DriverDto(d.Id, d.Name, d.LicenseNo, d.QualificationValidTo, d.IsActive)).ToListAsync(ct).ConfigureAwait(false);

    public async Task<int> CreateDriverAsync(string name, string licenseNo, DateOnly qualificationValidTo, CancellationToken ct = default)
    {
        EnsureRole(Roles.Admin, Roles.Operator);
        var driver = Driver.Create(name, licenseNo, qualificationValidTo);
        if (await db.Drivers.AnyAsync(d => d.LicenseNo == driver.LicenseNo, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", $"이미 등록된 자격번호입니다: {driver.LicenseNo}");
        }

        db.Drivers.Add(driver);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return driver.Id;
    }

    public async Task<IReadOnlyList<BayDto>> GetBaysAsync(CancellationToken ct = default)
    {
        var products = await db.Products.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct).ConfigureAwait(false);
        var bays = await db.LoadingBays.AsNoTracking().OrderBy(b => b.Code).ToListAsync(ct).ConfigureAwait(false);
        return bays.Select(b => new BayDto(b.Id, b.Code, b.UnitId, b.ProductId is { } p ? products[p] : null, b.IsActive)).ToList();
    }

    public async Task<int> CreateBayAsync(string code, byte unitId, string? productCode, CancellationToken ct = default)
    {
        EnsureRole(Roles.Admin, Roles.Operator);
        int? productId = productCode is null ? null : (await db.ProductByCodeAsync(productCode, ct).ConfigureAwait(false)).Id;
        var bay = LoadingBay.Create(code, unitId, productId);
        if (await db.LoadingBays.AnyAsync(b => b.Code == bay.Code || b.UnitId == unitId, ct).ConfigureAwait(false))
        {
            throw new DomainException("VALIDATION", $"이미 등록된 Bay 코드 또는 Unit ID 입니다: {bay.Code}/{unitId}");
        }

        db.LoadingBays.Add(bay);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return bay.Id;
    }

    private void EnsureRole(params string[] roles)
    {
        if (!roles.Any(user.IsInRole))
        {
            throw new ForbiddenException("기준정보를 변경할 권한이 없습니다.");
        }
    }
}
