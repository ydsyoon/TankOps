-- BR-14b: 원장 합계와 잔액 테이블(탱크별·화주 제품별)이 일치하는지 검산한다.
-- 불일치 행만 반환한다. 빈 결과 = 정상.
CREATE OR ALTER PROCEDURE inv.usp_Ledger_Verify
AS
BEGIN
    SET NOCOUNT ON;

    WITH LedgerByTank AS (
        SELECT OwnerId, TankId, SUM(Qty) AS Qty
        FROM inv.LedgerEntry
        GROUP BY OwnerId, TankId
    )
    SELECT 'TANK' AS Scope,
           COALESCE(l.OwnerId, b.OwnerId) AS OwnerId,
           COALESCE(l.TankId, b.TankId) AS KeyId,
           COALESCE(l.Qty, 0) AS LedgerQty,
           COALESCE(b.Qty, 0) AS BalanceQty
    FROM LedgerByTank AS l
    FULL OUTER JOIN inv.InventoryBalance AS b ON b.OwnerId = l.OwnerId AND b.TankId = l.TankId
    WHERE COALESCE(l.Qty, 0) <> COALESCE(b.Qty, 0)

    UNION ALL

    SELECT 'OWNER_PRODUCT',
           COALESCE(l.OwnerId, s.OwnerId),
           COALESCE(l.ProductId, s.ProductId),
           COALESCE(l.Qty, 0),
           COALESCE(s.BookQty, 0)
    FROM (
        SELECT OwnerId, ProductId, SUM(Qty) AS Qty
        FROM inv.LedgerEntry
        GROUP BY OwnerId, ProductId
    ) AS l
    FULL OUTER JOIN inv.OwnerStock AS s ON s.OwnerId = l.OwnerId AND s.ProductId = l.ProductId
    WHERE COALESCE(l.Qty, 0) <> COALESCE(s.BookQty, 0);
END
