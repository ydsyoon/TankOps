-- BR-20, BR-21: 월 정산 금액을 SQL 로 계산한다(C# SettlementService.ComputeLinesAsync 와 같은 규칙).
-- 정산 화면의 '교차 검증'이 두 결과를 유형별로 대조한다. 금액은 원 미만 절사(ROUND(x, 0, 1)).
CREATE OR ALTER PROCEDURE stl.usp_Settlement_Calculate
    @OwnerId INT,
    @Year    INT,
    @Month   INT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @First DATE = DATEFROMPARTS(@Year, @Month, 1);
    DECLARE @Last  DATE = EOMONTH(@First);
    DECLARE @Days  INT  = DAY(@Last);

    DECLARE @StoragePrice DECIMAL(12, 2), @MinFee DECIMAL(14, 0),
            @Truck DECIMAL(12, 2), @Vessel DECIMAL(12, 2), @Pipeline DECIMAL(12, 2);

    SELECT @StoragePrice = StoragePricePerKlMonth, @MinFee = MinStorageFee,
           @Truck = HandlingPriceTruck, @Vessel = HandlingPriceVessel, @Pipeline = HandlingPricePipeline
    FROM stl.Contract
    WHERE OwnerId = @OwnerId AND ValidFrom <= @First AND ValidTo >= @Last;

    IF @StoragePrice IS NULL
    BEGIN
        ;THROW 51020, N'BR-20: 해당 월 전체를 덮는 계약이 없습니다.', 1;
    END;

    DECLARE @KlDays DECIMAL(38, 10) =
        COALESCE((SELECT CAST(SUM(ClosingQty) AS DECIMAL(38, 10)) / 1000
                  FROM stl.DailyBalance
                  WHERE OwnerId = @OwnerId AND BusinessDate BETWEEN @First AND @Last), 0);

    DECLARE @Storage DECIMAL(18, 0) = ROUND(@KlDays * @StoragePrice / @Days, 0, 1);

    DECLARE @Result TABLE (FeeType VARCHAR(20), BaseQty DECIMAL(18, 3), UnitPrice DECIMAL(14, 2), Amount DECIMAL(18, 0));
    INSERT @Result VALUES ('Storage', @KlDays, @StoragePrice, @Storage);

    IF @Storage < @MinFee
        INSERT @Result VALUES ('StorageMinimum', 1, @MinFee - @Storage, @MinFee - @Storage);

    -- 작업료: 그 달 오더 입·출고 원장 중 역분개되지 않은 것의 처리량
    WITH Throughput AS (
        SELECT o.Mode, CAST(SUM(ABS(e.Qty)) AS DECIMAL(38, 10)) / 1000 AS Kl
        FROM inv.LedgerEntry AS e
        JOIN ord.[Order] AS o ON o.Id = e.RefId
        WHERE e.OwnerId = @OwnerId
          AND e.BusinessDate BETWEEN @First AND @Last
          AND e.RefType = 'ORDER'
          AND e.TxnType IN ('Receipt', 'Shipment')
          AND NOT EXISTS (SELECT 1 FROM inv.LedgerEntry AS r WHERE r.ReversalOfEntryId = e.Id)
        GROUP BY o.Mode
    )
    INSERT @Result
    SELECT CASE Mode WHEN 'Truck' THEN 'HandlingTruck' WHEN 'Vessel' THEN 'HandlingVessel' ELSE 'HandlingPipeline' END,
           Kl,
           CASE Mode WHEN 'Truck' THEN @Truck WHEN 'Vessel' THEN @Vessel ELSE @Pipeline END,
           ROUND(Kl * CASE Mode WHEN 'Truck' THEN @Truck WHEN 'Vessel' THEN @Vessel ELSE @Pipeline END, 0, 1)
    FROM Throughput
    WHERE Kl > 0;

    SELECT FeeType, BaseQty, UnitPrice, Amount FROM @Result;
END;
