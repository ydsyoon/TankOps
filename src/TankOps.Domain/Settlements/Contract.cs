using TankOps.Domain.Common;
using TankOps.Domain.Orders;

namespace TankOps.Domain.Settlements;

/// <summary>화주별 보관 계약(FR-05). 금액 단가는 원, 수량 단가 기준은 kL.</summary>
public sealed class Contract
{
    public int Id { get; private set; }
    public string ContractNo { get; private set; } = null!;
    public int OwnerId { get; private set; }
    public DateOnly ValidFrom { get; private set; }
    public DateOnly ValidTo { get; private set; }

    /// <summary>보관료 월 단가(원/kL·월).</summary>
    public decimal StoragePricePerKlMonth { get; private set; }

    /// <summary>월 최소 보관료(원).</summary>
    public decimal MinStorageFee { get; private set; }

    public decimal HandlingPriceTruck { get; private set; }
    public decimal HandlingPriceVessel { get; private set; }
    public decimal HandlingPricePipeline { get; private set; }

    private Contract() { }

    public static Contract Create(string contractNo, int ownerId, DateOnly validFrom, DateOnly validTo, decimal storagePrice, decimal minStorageFee, decimal truck, decimal vessel, decimal pipeline)
    {
        if (validTo < validFrom)
        {
            throw new DomainException("VALIDATION", "계약 종료일이 시작일보다 빠릅니다.");
        }

        if (storagePrice < 0 || minStorageFee < 0 || truck < 0 || vessel < 0 || pipeline < 0)
        {
            throw new DomainException("VALIDATION", "단가는 음수일 수 없습니다.");
        }

        return new Contract
        {
            ContractNo = Guard.NotBlank(contractNo, "계약번호", 30),
            OwnerId = ownerId,
            ValidFrom = validFrom,
            ValidTo = validTo,
            StoragePricePerKlMonth = storagePrice,
            MinStorageFee = minStorageFee,
            HandlingPriceTruck = truck,
            HandlingPriceVessel = vessel,
            HandlingPricePipeline = pipeline,
        };
    }

    public bool Covers(DateOnly date) => date >= ValidFrom && date <= ValidTo;

    public decimal HandlingPrice(TransportMode mode) => mode switch
    {
        TransportMode.Truck => HandlingPriceTruck,
        TransportMode.Vessel => HandlingPriceVessel,
        _ => HandlingPricePipeline,
    };
}
