using TankOps.Domain.Common;

namespace TankOps.Domain.MasterData;

/// <summary>탱크로리 차량(FR-04). 입문 시 BR-11 검사 대상.</summary>
public sealed class Vehicle
{
    private readonly List<VehicleOwnerPermit> _permits = [];

    public int Id { get; private set; }
    public string PlateNo { get; private set; } = null!;
    public string Carrier { get; private set; } = null!;

    /// <summary>최대 총중량(kg, 차량+적재).</summary>
    public decimal MaxGrossKg { get; private set; }

    /// <summary>등록 공차 중량(kg). 실제 공차는 계근값을 쓴다.</summary>
    public decimal NominalTareKg { get; private set; }

    /// <summary>탱크 구획 용량 합(L).</summary>
    public decimal CompartmentCapacityL { get; private set; }

    public DateOnly InspectionValidTo { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>이 차량이 운송할 수 있는 화주(화주별 허용 운송사·차량, FR-01).</summary>
    public IReadOnlyList<VehicleOwnerPermit> Permits => _permits;

    private Vehicle() { }

    public static Vehicle Create(string plateNo, string carrier, decimal maxGrossKg, decimal nominalTareKg, decimal compartmentCapacityL, DateOnly inspectionValidTo)
    {
        if (nominalTareKg <= 0 || maxGrossKg <= nominalTareKg)
        {
            throw new DomainException("VALIDATION", "최대 총중량은 공차 중량보다 커야 합니다.");
        }

        return new Vehicle
        {
            PlateNo = Guard.NotBlank(plateNo, "차량번호", 20).Replace(" ", "", StringComparison.Ordinal),
            Carrier = Guard.NotBlank(carrier, "운송사", 100),
            MaxGrossKg = maxGrossKg,
            NominalTareKg = nominalTareKg,
            CompartmentCapacityL = Guard.Positive(compartmentCapacityL, "구획 용량"),
            InspectionValidTo = inspectionValidTo,
            IsActive = true,
        };
    }

    public void PermitOwner(int ownerId)
    {
        if (_permits.All(p => p.OwnerId != ownerId))
        {
            _permits.Add(new VehicleOwnerPermit(ownerId));
        }
    }

    public void RevokeOwner(int ownerId) => _permits.RemoveAll(p => p.OwnerId == ownerId);

    public void RenewInspection(DateOnly validTo) => InspectionValidTo = validTo;

    public void Deactivate() => IsActive = false;
}

public sealed class VehicleOwnerPermit
{
    public int OwnerId { get; private set; }

    private VehicleOwnerPermit() { }

    internal VehicleOwnerPermit(int ownerId) => OwnerId = ownerId;
}

/// <summary>탱크로리 기사(위험물 운송 자격).</summary>
public sealed class Driver
{
    public int Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string LicenseNo { get; private set; } = null!;
    public DateOnly QualificationValidTo { get; private set; }
    public bool IsActive { get; private set; }

    private Driver() { }

    public static Driver Create(string name, string licenseNo, DateOnly qualificationValidTo) => new()
    {
        Name = Guard.NotBlank(name, "기사명", 50),
        LicenseNo = Guard.NotBlank(licenseNo, "자격번호", 30),
        QualificationValidTo = qualificationValidTo,
        IsActive = true,
    };

    public void RenewQualification(DateOnly validTo) => QualificationValidTo = validTo;

    public void Deactivate() => IsActive = false;
}

/// <summary>출하 Bay(배치 제어기 1대). UnitId 는 Modbus Unit ID(IF-11).</summary>
public sealed class LoadingBay
{
    public int Id { get; private set; }
    public string Code { get; private set; } = null!;
    public byte UnitId { get; private set; }

    /// <summary>Bay 에 연결된 제품. null 이면 제한 없음.</summary>
    public int? ProductId { get; private set; }

    public bool IsActive { get; private set; }

    private LoadingBay() { }

    public static LoadingBay Create(string code, byte unitId, int? productId) => new()
    {
        Code = Guard.NotBlank(code, "Bay 코드", 20).ToUpperInvariant(),
        UnitId = unitId is >= 1 and <= 247 ? unitId : throw new DomainException("VALIDATION", "Unit ID 는 1~247 이어야 합니다."),
        ProductId = productId,
        IsActive = true,
    };

    public void Deactivate() => IsActive = false;
}
