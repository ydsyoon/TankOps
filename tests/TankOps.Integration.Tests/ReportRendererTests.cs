using Microsoft.Extensions.DependencyInjection;
using TankOps.Application.Abstractions;
using TankOps.Application.Reports;

namespace TankOps.Integration.Tests;

/// <summary>송장·정산서 PDF(QuestPDF)와 Excel(ClosedXML)이 한글 데이터로 예외 없이 만들어지는지 확인한다.</summary>
public class ReportRendererTests(SqlServerFixture fixture) : IntegrationTestBase(fixture)
{
    private IReportRenderer Renderer => Provider.GetRequiredService<IReportRenderer>();

    [Fact]
    public void 송장_PDF가_생성된다()
    {
        var pdf = Renderer.Waybill(new WaybillData(
            "WB-20261221-0001", "TT-20261221-0001", "SO-0001", "ERP-1", new DateOnly(2026, 12, 21),
            "OWN-001", "한빛에너지(가상)", "DSL", "초저유황 경유", "T-101", "BAY-2",
            "울산80아1001", "태화탱크로리(가상)", "김운전(가상)",
            29_725m, 21.3m, 845.0m, 0.99581m, 29_600m, 25_012m, 15_020m, 40_040m, 25_020m, 0.032m, null,
            DateTimeOffset.Now, "wc1", Reissue: false));
        pdf.Length.ShouldBeGreaterThan(1_000);
        System.Text.Encoding.ASCII.GetString(pdf, 0, 4).ShouldBe("%PDF");
    }

    [Fact]
    public void 정산서_PDF와_재고_Excel이_생성된다()
    {
        var pdf = Renderer.SettlementPdf(new SettlementData("ST-202611-001", "OWN-001", "한빛에너지(가상)", "101-81-00001", "2026-11", "Draft", null,
            [new SettlementLineData(1, "Storage", "보관료", 7_794.22m, 3_100m, 805_402m)], 805_402m, 80_540m, 885_942m, null, null));
        System.Text.Encoding.ASCII.GetString(pdf, 0, 4).ShouldBe("%PDF");

        var xlsx = Renderer.DailyInventoryExcel(new DailyInventoryData(new DateOnly(2026, 12, 21),
            [new DailyInventoryRow("OWN-001", "DSL", 1, 2, 3, 4, 5, 6, 7, 8)], [new DailyTankRow("T-101", "DSL", 1, 1, 0, 0)], DateTimeOffset.Now));
        (xlsx[0], xlsx[1]).ShouldBe(((byte)'P', (byte)'K'));
    }
}
