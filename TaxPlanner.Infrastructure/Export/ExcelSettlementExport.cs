using System.Globalization;
using ClosedXML.Excel;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Import;

namespace TaxPlanner.Infrastructure.Export;

public sealed class ExcelSettlementExport
{
    public void Write(Stream output, AnnualSettlementResult result, string basis)
    {
        using var book = new XLWorkbook();
        var summary = book.AddWorksheet("정산 결과");
        ExcelImportService.AddHeading(summary, $"{result.TaxYear}년 귀속 연말정산", 3);
        summary.Cell("B3").Value = basis;
        summary.Cell("B4").Value = $"계산 상태 · {result.Status switch { Core.Enums.TaxCalculationStatus.Complete => "완료", Core.Enums.TaxCalculationStatus.Invalid => "입력 오류", _ => "확인 필요" }}";
        summary.Cell("B5").Value = "항목";
        summary.Cell("C5").Value = "금액 (원)";
        ExcelImportService.FormatHeader(summary.Range("B5:C5"));
        var values = new (string Label, decimal? Value)[]
        {
            ("총급여", result.GrossSalary), ("근로소득공제", result.EmploymentIncomeDeduction), ("근로소득금액", result.EmploymentIncomeAmount),
            ("총 소득공제", result.TotalIncomeDeduction), ("과세표준", result.TaxBase), ("산출세액", result.CalculatedIncomeTax),
            ("세액감면", result.TaxReduction), ("세액공제", result.TaxCredits), ("결정소득세", result.IncomeTax),
            ("결정지방소득세", result.LocalIncomeTax), ("기납부 소득세", result.Balance.PrepaidIncomeTax),
            ("기납부 지방소득세", result.Balance.PrepaidLocalIncomeTax), ("소득세 정산 차액", result.Balance.IncomeTaxBalance),
            ("지방소득세 정산 차액", result.Balance.LocalIncomeTaxBalance), ("합산 차액 · 양수 환급, 음수 납부", result.Balance.Total),
        };
        for (var index = 0; index < values.Length; index++)
        {
            summary.Cell(index + 6, 2).Value = values[index].Label;
            WriteAmount(summary.Cell(index + 6, 3), values[index].Value);
        }
        summary.Column(2).Width = 55;
        summary.Column(3).Width = 27;
        var trace = book.AddWorksheet("계산 근거");
        ExcelImportService.AddHeading(trace, "계산 근거와 확인 사항", 4);
        trace.Cell("B4").Value = "계산 단계";
        trace.Cell("C4").Value = "금액 (원)";
        trace.Cell("D4").Value = "근거";
        ExcelImportService.FormatHeader(trace.Range("B4:D4"));
        var row = 5;
        foreach (var step in result.Trace)
        {
            trace.Cell(row, 2).Value = step.Code;
            WriteAmount(trace.Cell(row, 3), step.Amount);
            trace.Cell(row++, 4).Value = step.Description;
        }
        foreach (var warning in result.Warnings) { trace.Cell(row++, 4).Value = warning; }
        trace.Column(2).Width = 26;
        trace.Column(3).Width = 23;
        trace.Column(4).Width = 90;
        trace.Column(4).Style.Alignment.WrapText = true;
        trace.SheetView.FreezeRows(4);
        book.SaveAs(output);
    }

    private static void WriteAmount(IXLCell cell, decimal? value)
    {
        if (value is not decimal amount) { return; }
        var text = amount.ToString("G29", CultureInfo.InvariantCulture);
        if (text.Count(char.IsAsciiDigit) > 15) { cell.Value = text; }
        else { cell.Value = (double)amount; cell.Style.NumberFormat.Format = "#,##0.####"; }
    }
}
