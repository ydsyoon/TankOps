-- ADR-0004 / BR-07: 재고 원장은 추가만 가능하다. 수정·삭제는 어떤 경로로도 막는다.
CREATE OR ALTER TRIGGER inv.TR_LedgerEntry_Immutable
ON inv.LedgerEntry
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 51001, N'재고 원장(inv.LedgerEntry)은 수정·삭제할 수 없습니다. 정정은 역분개로 처리하세요.', 1;
END
