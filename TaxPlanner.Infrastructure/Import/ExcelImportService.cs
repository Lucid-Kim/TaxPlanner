using System.Globalization;
using System.IO.Compression;
using ClosedXML.Excel;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Import;

public sealed class ExcelImportService
{
    public IReadOnlyList<ImportDraft> Read(byte[] bytes, CancellationToken token = default)
    {
        ValidateArchive(bytes);
        using var stream = new MemoryStream(bytes, writable: false);
        using var book = new XLWorkbook(stream);
        var result = new List<ImportDraft>();
        foreach (var sheet in book.Worksheets)
        {
            token.ThrowIfCancellationRequested();
            var category = ImportLayout.Find(sheet.Name)?.Category;
            var last = sheet.LastRowUsed()?.RowNumber() ?? 0;
            var width = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
            if (last > ImportLayout.MaximumRows + 10 || width > ImportLayout.MaximumColumns)
                throw new TaxDataException("엑셀 시트가 최대 행 또는 열 수를 넘습니다.");

            string?[]? header = null;
            for (var number = 1; number <= last; number++)
            {
                token.ThrowIfCancellationRequested();
                var cells = Enumerable.Range(1, width).Select(column => sheet.Cell(number, column)).ToArray();
                if (header is null)
                {
                    if (number > 10) { break; }
                    var labels = cells.Select(cell => cell.HasFormula || cell.IsEmpty() ? "" : cell.GetString()).ToArray();
                    if (labels.Count(label => ImportTabular.Column(label) is not null) >= 2)
                        header = ImportTabular.Header(labels, category);
                    continue;
                }
                if (cells.Where((_, index) => header[index] is not null).Any(cell => cell.HasFormula || cell.DataType == XLDataType.Error))
                    throw new TaxDataException($"엑셀 {number}행의 불러오기 열에 수식 또는 셀 오류가 있습니다. 확인한 값을 붙여넣어 주세요.");
                var values = cells.Select((cell, index) => header[index] is null ? "" : CellText(cell)).ToArray();
                if (ImportTabular.Row(header, values, category, $"{PdfImportService.RedactNationalNumber(sheet.Name)} {number}행") is { } row) { result.Add(row); }
                if (result.Count > ImportLayout.MaximumRows) { throw new TaxDataException("한 번에 최대 5,000행까지 불러올 수 있습니다."); }
            }
        }
        if (result.Count == 0) { throw new TaxDataException("엑셀에서 불러올 데이터 행을 찾지 못했습니다. TaxPlanner 템플릿과 입력 범위를 확인해 주세요."); }
        return result;
    }

    public void WriteTemplate(Stream output, int year)
    {
        using var book = new XLWorkbook();
        var info = book.AddWorksheet("사용 안내");
        AddHeading(info, "TaxPlanner 연말정산 입력 양식", 5);
        info.Cell("B4").Value = "귀속연도";
        info.Cell("C4").Value = year;
        info.Cell("B6").Value = "필요한 시트에만 입력하세요. 귀속연도와 정확한 근무지 이름을 확인하세요.";
        info.Cell("B7").Value = "빈칸은 미입력입니다. 금액이 없음을 확인한 경우에는 0을 입력하세요.";
        info.Cell("B8").Value = "한 근무지의 월별 급여와 연간 급여 중 한 가지를 사용하세요. 증빙 키는 같은 거래에 같은 값을 사용하세요.";
        info.Cell("B9").Value = "금액 셀에는 수식 대신 값을 입력하세요. 공제 자격은 프로그램에서 증빙을 확인하며 검토하세요.";
        info.Column("B").Width = 82;
        foreach (var table in ImportLayout.Tables)
        {
            var sheet = book.AddWorksheet(table.Label);
            var columns = ImportLayout.Context.Where(column => column.Key switch
            {
                "category" => false,
                "job" => table.Category is ImportLayout.Monthly or ImportLayout.Annual or ImportLayout.PreviousTax,
                "month" => table.Category == ImportLayout.Monthly,
                _ => true,
            }).Concat(table.Columns).ToArray();
            AddHeading(sheet, table.Label, columns.Length + 1);
            for (var index = 0; index < columns.Length; index++)
            {
                sheet.Cell(4, index + 2).Value = columns[index].Label;
                sheet.Column(index + 2).Width = Math.Max(14, columns[index].Label.Length * 2 + 3);
                if (columns[index].Key is "receipt" or "receipts" or "user" or "job" or "family")
                    sheet.Column(index + 2).Style.NumberFormat.Format = "@";
            }
            FormatHeader(sheet.Range(4, 2, 4, columns.Length + 1));
            sheet.SheetView.FreezeRows(4);
        }
        book.SaveAs(output);
    }

    internal static void AddHeading(IXLWorksheet sheet, string heading, int lastColumn)
    {
        sheet.Style.Font.FontName = "맑은 고딕";
        sheet.Style.Font.FontSize = 10;
        sheet.Column(1).Width = 2;
        sheet.Cell("B2").Value = heading;
        sheet.Cell("B2").Style.Font.Bold = true;
        sheet.Cell("B2").Style.Font.FontSize = 14;
        sheet.Range(2, 2, 2, lastColumn).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
    }

    internal static void FormatHeader(IXLRange range)
    {
        range.Style.Font.Bold = true;
        range.Style.Font.FontColor = XLColor.White;
        range.Style.Fill.BackgroundColor = XLColor.FromHtml("#244761");
    }

    private static string CellText(IXLCell cell) => cell.IsEmpty() ? "" : cell.DataType switch
    {
        XLDataType.DateTime => cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        XLDataType.Number => cell.GetDouble().ToString("G15", CultureInfo.InvariantCulture),
        _ => cell.GetString(),
    };

    private static void ValidateArchive(byte[] bytes)
    {
        if (!bytes.AsSpan().StartsWith("PK\x03\x04"u8)) { throw new TaxDataException("실제 XLSX 파일을 선택해 주세요."); }
        using var stream = new MemoryStream(bytes, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        if (archive.Entries.Count > 1024 || archive.Entries.Sum(item => item.Length) > 64L * 1024 * 1024)
            throw new TaxDataException("압축을 푼 엑셀 자료의 크기가 허용 범위를 넘습니다.");
        if (archive.GetEntry("[Content_Types].xml") is null || archive.GetEntry("xl/workbook.xml") is null
            || archive.Entries.Any(entry => entry.FullName.StartsWith("xl/externalLinks/", StringComparison.OrdinalIgnoreCase)
                || entry.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)))
            throw new TaxDataException("일반 XLSX 통합 문서를 사용해 주세요. 매크로 또는 외부 통합 문서 링크가 있는 파일은 지원하지 않습니다.");
    }
}
