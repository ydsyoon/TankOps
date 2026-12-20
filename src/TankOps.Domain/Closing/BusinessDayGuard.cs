using TankOps.Domain.Common;

namespace TankOps.Domain.Closing;

/// <summary>BR-07: 마감된 운영일자에는 전기할 수 없다.</summary>
public static class BusinessDayGuard
{
    public static void EnsureOpen(DateOnly businessDate, DateOnly? lastClosedDate)
    {
        if (lastClosedDate is { } closed && businessDate <= closed)
        {
            throw new DomainException(
                "BR-07",
                $"{businessDate:yyyy-MM-dd}은(는) 마감된 운영일자입니다(마지막 마감 {closed:yyyy-MM-dd}). 정정은 당일 역분개로 처리하세요.");
        }
    }
}
