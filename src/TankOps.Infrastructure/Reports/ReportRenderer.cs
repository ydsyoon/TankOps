using System.Globalization;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Drawing;
using QuestPDF.Infrastructure;
using TankOps.Application.Abstractions;
using TankOps.Application.Orders;
using TankOps.Application.Reports;

namespace TankOps.Infrastructure.Reports;

/// <summary>
/// 송장·정산서 PDF(QuestPDF, Community 라이선스: 연 매출 100만 달러 미만 조직·개인 무료)와 Excel(ClosedXML).
/// 한글 글꼴은 설치된 글꼴 파일을 등록해 쓴다(Windows: 맑은 고딕, 컨테이너: fonts-nanum).
/// </summary>
internal sealed class ReportRenderer : IReportRenderer
{
    /// <summary>
    /// 한글 글꼴. QuestPDF 는 OS 글꼴을 자동으로 쓰지 않고, 없는 패밀리를 지정하면 예외를 내므로
    /// 후보 경로에서 처음 찾은 글꼴 파일을 등록하고 그 파일의 패밀리 이름 하나만 쓴다.
    /// 환경변수 TANKOPS_PDF_FONT_DIR 로 NanumGothic.ttf 가 있는 폴더를 줄 수 있다.
    /// </summary>
    private static readonly (string Directory, string Family, string[] Files)[] FontCandidates =
    [
        (Environment.GetEnvironmentVariable("TANKOPS_PDF_FONT_DIR") ?? string.Empty, "NanumGothic", ["NanumGothic.ttf", "NanumGothicBold.ttf"]),
        (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts"), "Malgun Gothic", ["malgun.ttf", "malgunbd.ttf"]),
        ("/usr/share/fonts/truetype/nanum", "NanumGothic", ["NanumGothic.ttf", "NanumGothicBold.ttf"]),
    ];

    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    static ReportRenderer()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        foreach (var (dir, family, files) in FontCandidates.Where(c => c.Directory.Length > 0 && Directory.Exists(c.Directory)))
        {
            var paths = files.Select(f => Path.Combine(dir, f)).Where(File.Exists).ToList();
            if (paths.Count == 0)
            {
                continue;
            }

            foreach (var path in paths)
            {
                using var stream = File.OpenRead(path);
                FontManager.RegisterFontFromStream(stream);
            }

            KoreanFont = family;
            break;
        }
    }

    private static string? KoreanFont { get; }

    private static void EnsureFont()
    {
        if (KoreanFont is null)
        {
            throw new InvalidOperationException("PDF 용 한글 글꼴을 찾지 못했습니다. fonts-nanum 을 설치하거나 TANKOPS_PDF_FONT_DIR 에 NanumGothic.ttf 가 있는 폴더를 지정하세요.");
        }
    }

    public byte[] Waybill(WaybillData d)
    {
        ArgumentNullException.ThrowIfNull(d);
        EnsureFont();
        return Document.Create(doc => doc.Page(page =>
        {
            Setup(page);
            page.Header().Column(c =>
            {
                c.Item().Row(r =>
                {
                    r.RelativeItem().Text("출하 송장 (Waybill)").FontSize(18).Bold();
                    r.ConstantItem(180).AlignRight().Text(d.Reissue ? "재발행" : "원본").FontColor(d.Reissue ? Colors.Red.Medium : Colors.Grey.Darken2);
                });
                c.Item().Text($"송장번호 {d.WaybillNo}   출하표 {d.TicketNo}   운영일자 {d.BusinessDate:yyyy-MM-dd}").FontSize(9).FontColor(Colors.Grey.Darken2);
                c.Item().PaddingTop(4).LineHorizontal(1);
            });
            page.Content().PaddingVertical(8).Column(c =>
            {
                c.Spacing(10);
                c.Item().Element(e => KeyValues(e, [
                    ("화주", $"{d.OwnerName} ({d.OwnerCode})"), ("오더", d.ErpOrderNo is null ? d.OrderNo : $"{d.OrderNo} / ERP {d.ErpOrderNo}"),
                    ("제품", $"{d.ProductName} ({d.ProductCode})"), ("출하 탱크 / Bay", $"{d.TankCode} / {d.BayCode}"),
                    ("차량", $"{d.VehiclePlate} ({d.Carrier})"), ("기사", d.DriverName),
                ]));
                c.Item().Text("미터 실적").Bold();
                c.Item().Element(e => KeyValues(e, [
                    ("관측 체적 GOV", $"{d.GovL.ToString("N0", Ko)} L"), ("온도", $"{d.TemperatureC:0.0} ℃"),
                    ("15℃ 밀도", $"{d.Density15:0.0} kg/m³"), ("VCF (ASTM D1250 Table 54)", d.Vcf.ToString("0.00000", Ko)),
                    ("15℃ 표준 체적 GSV", $"{d.GsvL15.ToString("N0", Ko)} L"), ("공기중 질량", $"{d.MassAirKg.ToString("N0", Ko)} kg"),
                ]));
                c.Item().Text("계근 실적").Bold();
                c.Item().Element(e => KeyValues(e, [
                    ("공차", $"{d.TareKg.ToString("N0", Ko)} kg"), ("만차", $"{d.GrossKg.ToString("N0", Ko)} kg"),
                    ("순중량", $"{d.NetKg.ToString("N0", Ko)} kg"), ("계근-미터 차이", $"{d.DiffPct:+0.000;-0.000;0.000} %"),
                ]));
                if (d.HoldNote is not null)
                {
                    c.Item().Background(Colors.Amber.Lighten4).Padding(6).Text($"보류 후 승인: {d.HoldNote}").FontSize(9);
                }
            });
            page.Footer().Row(r =>
            {
                r.RelativeItem().Text($"발행 {d.IssuedAt.ToOffset(TimeSpan.FromHours(9)):yyyy-MM-dd HH:mm} · {d.IssuedBy}").FontSize(8).FontColor(Colors.Grey.Darken1);
                r.ConstantItem(220).AlignRight().Text("TankOps (가상 데이터 시연용)").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
        })).GeneratePdf();
    }

    public byte[] SettlementPdf(SettlementData d)
    {
        ArgumentNullException.ThrowIfNull(d);
        EnsureFont();
        return Document.Create(doc => doc.Page(page =>
        {
            Setup(page);
            page.Header().Column(c =>
            {
                c.Item().Text(d.CorrectsSettlementNo is null ? "보관·작업료 정산서" : "정정 정산서").FontSize(18).Bold();
                c.Item().Text($"정산번호 {d.SettlementNo}   대상월 {d.YearMonth}   상태 {d.Status}" + (d.CorrectsSettlementNo is null ? "" : $"   원정산 {d.CorrectsSettlementNo}"))
                    .FontSize(9).FontColor(Colors.Grey.Darken2);
                c.Item().PaddingTop(4).LineHorizontal(1);
            });
            page.Content().PaddingVertical(8).Column(c =>
            {
                c.Spacing(10);
                c.Item().Text($"{d.OwnerName} ({d.OwnerCode}) 귀하   사업자등록번호 {d.BizRegNo}");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd =>
                    {
                        cd.ConstantColumn(28);
                        cd.RelativeColumn(4);
                        cd.RelativeColumn(2);
                        cd.RelativeColumn(2);
                        cd.RelativeColumn(2);
                    });
                    static IContainer H(IContainer x) => x.Background(Colors.Grey.Lighten3).Padding(4);
                    static IContainer C(IContainer x) => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(4);
                    t.Header(h =>
                    {
                        h.Cell().Element(H).Text("No");
                        h.Cell().Element(H).Text("항목");
                        h.Cell().Element(H).AlignRight().Text("기준량");
                        h.Cell().Element(H).AlignRight().Text("단가");
                        h.Cell().Element(H).AlignRight().Text("금액(원)");
                    });
                    foreach (var l in d.Lines)
                    {
                        t.Cell().Element(C).Text(l.LineNo.ToString(Ko));
                        t.Cell().Element(C).Text(l.Description);
                        t.Cell().Element(C).AlignRight().Text(l.BaseQty.ToString("N3", Ko));
                        t.Cell().Element(C).AlignRight().Text(l.UnitPrice.ToString("N2", Ko));
                        t.Cell().Element(C).AlignRight().Text(l.Amount.ToString("N0", Ko));
                    }
                });
                c.Item().AlignRight().Width(240).Element(e => KeyValues(e, [
                    ("공급가액", d.Supply.ToString("N0", Ko)), ("부가세(10%, 원 미만 절사)", d.Vat.ToString("N0", Ko)), ("합계", d.Total.ToString("N0", Ko)),
                ]));
                c.Item().Text("보관료 = Σ(일별 마감 잔액 kL × 월 단가 ÷ 월 일수), 작업료 = 처리량 kL × 단가. 모든 금액 원 미만 절사.").FontSize(8).FontColor(Colors.Grey.Darken1);
            });
            page.Footer().Text(d.ConfirmedAt is { } at ? $"확정 {at.ToOffset(TimeSpan.FromHours(9)):yyyy-MM-dd HH:mm} · {d.ConfirmedBy}" : "초안(미확정)")
                .FontSize(8).FontColor(Colors.Grey.Darken1);
        })).GeneratePdf();
    }

    public byte[] DailyInventoryExcel(DailyInventoryData d)
    {
        ArgumentNullException.ThrowIfNull(d);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("화주별 재고");
        ws.Cell(1, 1).Value = $"일일 재고 보고서 {d.BusinessDate:yyyy-MM-dd}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        WriteStatementRows(ws, 3, d.Owners);

        var tanks = wb.AddWorksheet("탱크 대사");
        string[] headers = ["탱크", "제품", "장부 L15", "실물 L15", "차이 L15", "차이 %"];
        for (var i = 0; i < headers.Length; i++)
        {
            tanks.Cell(1, i + 1).Value = headers[i];
        }

        var row = 2;
        foreach (var t in d.Tanks)
        {
            tanks.Cell(row, 1).Value = t.TankCode;
            tanks.Cell(row, 2).Value = t.ProductCode;
            tanks.Cell(row, 3).Value = t.BookL15;
            tanks.Cell(row, 4).Value = t.PhysicalL15;
            tanks.Cell(row, 5).Value = t.DiffL15;
            tanks.Cell(row, 6).Value = t.DiffPct;
            row++;
        }

        StyleTable(tanks, 1, row - 1, headers.Length, [3, 4, 5]);
        tanks.Column(6).Style.NumberFormat.Format = "0.000";
        return Save(wb);
    }

    public byte[] StatementExcel(StatementData d)
    {
        ArgumentNullException.ThrowIfNull(d);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("수불부");
        ws.Cell(1, 1).Value = $"화주 수불부 {d.From:yyyy-MM-dd} ~ {d.To:yyyy-MM-dd}";
        ws.Cell(1, 1).Style.Font.Bold = true;
        WriteStatementRows(ws, 3, d.Rows);
        return Save(wb);
    }

    public byte[] OrdersExcel(IReadOnlyList<OrderDto> orders)
    {
        ArgumentNullException.ThrowIfNull(orders);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("오더");
        string[] headers = ["오더번호", "ERP 오더", "화주", "제품", "구분", "운송", "계획 L15", "실적 L15", "잔여 예약 L15", "상태", "유효 시작", "유효 종료", "배정 탱크"];
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
        }

        var row = 2;
        foreach (var o in orders)
        {
            ws.Cell(row, 1).Value = o.OrderNo;
            ws.Cell(row, 2).Value = o.ErpOrderNo ?? "";
            ws.Cell(row, 3).Value = o.OwnerCode;
            ws.Cell(row, 4).Value = o.ProductCode;
            ws.Cell(row, 5).Value = o.Direction.ToString();
            ws.Cell(row, 6).Value = o.Mode.ToString();
            ws.Cell(row, 7).Value = o.PlannedQtyL15;
            ws.Cell(row, 8).Value = o.CompletedQtyL15;
            ws.Cell(row, 9).Value = o.ReservedRemainingL15;
            ws.Cell(row, 10).Value = o.Status.ToString();
            ws.Cell(row, 11).Value = o.ValidFrom.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 12).Value = o.ValidTo.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 13).Value = string.Join(", ", o.Allocations.Select(a => $"{a.TankCode}:{a.AllocatedQtyL15:N0}"));
            row++;
        }

        StyleTable(ws, 1, row - 1, headers.Length, [7, 8, 9]);
        ws.Columns(11, 12).Style.NumberFormat.Format = "yyyy-mm-dd";
        return Save(wb);
    }

    private static void WriteStatementRows(IXLWorksheet ws, int headerRow, IReadOnlyList<DailyInventoryRow> rows)
    {
        string[] headers = ["화주", "제품", "기초", "입고", "출고", "이송", "손실/이득", "조정", "기말 L15", "기말 kg"];
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(headerRow, i + 1).Value = headers[i];
        }

        var r = headerRow + 1;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).Value = x.OwnerCode;
            ws.Cell(r, 2).Value = x.ProductCode;
            ws.Cell(r, 3).Value = x.OpeningL15;
            ws.Cell(r, 4).Value = x.ReceiptL15;
            ws.Cell(r, 5).Value = x.ShipmentL15;
            ws.Cell(r, 6).Value = x.TransferL15;
            ws.Cell(r, 7).Value = x.GainLossL15;
            ws.Cell(r, 8).Value = x.AdjustmentL15;
            ws.Cell(r, 9).Value = x.ClosingL15;
            ws.Cell(r, 10).Value = x.ClosingMassKg;
            r++;
        }

        if (rows.Count > 0)
        {
            ws.Cell(r, 1).Value = "합계";
            for (var c = 3; c <= 10; c++)
            {
                ws.Cell(r, c).FormulaA1 = $"SUM({ws.Cell(headerRow + 1, c).Address}:{ws.Cell(r - 1, c).Address})";
            }

            ws.Row(r).Style.Font.Bold = true;
        }

        StyleTable(ws, headerRow, r, headers.Length, [3, 4, 5, 6, 7, 8, 9, 10]);
    }

    private static void StyleTable(IXLWorksheet ws, int headerRow, int lastRow, int columns, int[] numberColumns)
    {
        var header = ws.Range(headerRow, 1, headerRow, columns);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF4");
        foreach (var c in numberColumns)
        {
            ws.Range(headerRow + 1, c, Math.Max(lastRow, headerRow + 1), c).Style.NumberFormat.Format = "#,##0";
        }

        ws.SheetView.FreezeRows(headerRow);
        ws.Columns(1, columns).AdjustToContents();
    }

    private static byte[] Save(XLWorkbook wb)
    {
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(s => s.FontFamily(KoreanFont!).FontSize(10));
    }

    private static void KeyValues(IContainer container, (string Key, string Value)[] items) =>
        container.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.RelativeColumn(2);
                c.RelativeColumn(3);
            });
            foreach (var (k, v) in items)
            {
                t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(k).FontColor(Colors.Grey.Darken2);
                t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).AlignRight().Text(v);
            }
        });
}
