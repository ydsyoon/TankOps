using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TankOps.Infrastructure.Persistence.Migrations;

/// <summary>원장 보호 트리거와 검산 저장 프로시저(db/ 폴더 스크립트 적용).</summary>
public partial class _20261220120657_LedgerProtection : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(SqlScripts.Read("triggers/TR_LedgerEntry_Immutable.sql"));
        migrationBuilder.Sql(SqlScripts.Read("triggers/TR_LedgerEntry_ClosedDate.sql"));
        migrationBuilder.Sql(SqlScripts.Read("procedures/usp_Ledger_Verify.sql"));
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP PROCEDURE IF EXISTS inv.usp_Ledger_Verify;");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS inv.TR_LedgerEntry_ClosedDate;");
        migrationBuilder.Sql("DROP TRIGGER IF EXISTS inv.TR_LedgerEntry_Immutable;");
    }
}
