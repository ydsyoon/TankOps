using TankOps.Domain.Common;

namespace TankOps.Domain.MasterData;

/// <summary>VCF 계산 시 사용하는 제품군(API MPMS 11.1, 15°C 기준). P2에서 계수 테이블과 연결된다.</summary>
public enum VcfGroup
{
    CrudeOil = 1,
    Gasoline = 2,
    TransitionZone = 3,
    JetFuel = 4,
    FuelOil = 5,
    LubricatingOil = 6,
}

public sealed class Product
{
    public int Id { get; private set; }
    public string Code { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public VcfGroup VcfGroup { get; private set; }
    public decimal RefDensity15 { get; private set; }

    /// <summary>보세 제품이면 통관 수량 이상 반출 불가(BR-08).</summary>
    public bool IsBonded { get; private set; }

    /// <summary>일마감 손실/이득 허용치(%), BR-14.</summary>
    public decimal LossTolerancePct { get; private set; }

    public bool IsActive { get; private set; }

    private Product() { }

    public static Product Create(string code, string name, VcfGroup group, decimal refDensity15, bool isBonded, decimal lossTolerancePct = 0.20m)
    {
        if (refDensity15 is < 500m or > 1200m)
        {
            throw new DomainException("VALIDATION", "기준 밀도(15°C)는 500~1200 kg/m³ 범위여야 합니다.");
        }

        if (lossTolerancePct is <= 0m or > 5m)
        {
            throw new DomainException("VALIDATION", "손실 허용치는 0% 초과 5% 이하여야 합니다.");
        }

        return new Product
        {
            Code = Guard.NotBlank(code, "제품 코드", 20).ToUpperInvariant(),
            Name = Guard.NotBlank(name, "제품명", 100),
            VcfGroup = group,
            RefDensity15 = RoundingPolicy.Density(refDensity15),
            IsBonded = isBonded,
            LossTolerancePct = lossTolerancePct,
            IsActive = true,
        };
    }
}
