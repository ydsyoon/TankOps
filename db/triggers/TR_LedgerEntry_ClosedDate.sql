-- BR-07: 마감된 운영일자로는 전기할 수 없다(애플리케이션 검사의 최후 방어선).
CREATE OR ALTER TRIGGER inv.TR_LedgerEntry_ClosedDate
ON inv.LedgerEntry
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (
        SELECT 1
        FROM inserted AS i
        WHERE i.BusinessDate <= (SELECT MAX(c.BusinessDate) FROM stl.DailyClose AS c WHERE c.Status = 'Closed')
    )
    BEGIN
        THROW 51007, N'마감된 운영일자로는 원장에 전기할 수 없습니다(BR-07).', 1;
    END
END
