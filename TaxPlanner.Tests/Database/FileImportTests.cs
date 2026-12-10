using System.IO;
using System.Text;
using ClosedXML.Excel;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Export;
using TaxPlanner.Infrastructure.Import;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace TaxPlanner.Tests.Database;

public sealed class FileImportTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static FileImportService Reader() => new(new(), new(), new(new(), new(), new()));

    [Fact]
    public async Task GeneratedWorkbookReadsMonthlyRowsAndDistinguishesBlankAndZero()
    {
        using var directory = new SqliteTestDatabase();
        var path = In(directory, "월급.xlsx");
        using (var output = File.Create(path)) { new ExcelImportService().WriteTemplate(output, 2026); }
        using (var workbook = new XLWorkbook(path))
        {
            Assert.NotNull(workbook.Worksheet("카드"));
            Assert.NotNull(workbook.Worksheet("의료비"));
            var sheet = workbook.Worksheet("월별 급여");
            sheet.Cell("B5").Value = 2026;
            sheet.Cell("C5").Value = "테스트 사용자";
            sheet.Cell("D5").Value = "테스트 근무지";
            sheet.Cell("E5").Value = 2;
            sheet.Cell("F5").Value = 3_520_000m;
            sheet.Cell("G5").Value = 0m;
            workbook.Save();
        }
        var result = await Reader().ReadAsync(path, Token);
        var row = Assert.Single(result.Rows);
        Assert.Equal(ImportLayout.Monthly, row.Category);
        Assert.Equal("3520000", row.Values["basicPay"]);
        Assert.Equal("0", row.Values["bonus"]);
        Assert.False(row.Values.ContainsKey("otherPay"));
        Assert.Equal("월별 급여 5행", row.Origin.Location);
    }

    [Fact]
    public async Task CSVAndVersionedJsonReadTypedValuesAndKeepOrigins()
    {
        using var directory = new SqliteTestDatabase();
        var csv = await WriteAsync(directory, "급여.csv", "귀속년도,지급월,회사명,기본급,상여금\r\n2026,4,테스트 근무지,\"3,500,000\",0\r\n");
        var imported = await Reader().ReadAsync(csv, Token);
        Assert.Equal("3,500,000", Assert.Single(imported.Rows).Values["basicPay"]);
        Assert.Equal("CSV 2행", imported.Rows[0].Origin.Location);
        var json = await WriteAsync(directory, "급여.json", """
            {"format":"TaxPlanner.Import","version":1,"taxYear":2026,"rows":[{"category":"monthly","values":{"job":"테스트 근무지","month":8,"basicPay":3456789.25,"bonus":0,"nonTaxable":null}}]}
            """);
        var row = Assert.Single((await Reader().ReadAsync(json, Token)).Rows);
        Assert.Equal("2026", row.Values["year"]);
        Assert.Equal("3456789.25", row.Values["basicPay"]);
        Assert.DoesNotContain("nonTaxable", row.Values.Keys);
        Assert.Equal("JSON 1행", row.Origin.Location);
    }

    [Fact]
    public async Task CustomCsvKeepsOriginalColumnsWithoutSelectingUnmappedRows()
    {
        using var directory = new SqliteTestDatabase();
        var path = await WriteAsync(directory, "custom.csv", "Payment note,Number\r\nJanuary,3500000\r\n");
        var row = Assert.Single((await Reader().ReadAsync(path, Token)).Rows);
        Assert.Equal("", row.Category);
        Assert.True(row.RequiresReview);
        Assert.Contains(row.SourceValues!, value => value.Label == "Number" && value.Value == "3500000");
        Assert.False(new ImportPreviewRow(row).Include);
    }

    [Theory]
    [InlineData("bad.xlsx", "월,기본급\n1,123")]
    [InlineData("bad.csv", "월,기본급\n1,100,200")]
    [InlineData("bad.json", "{\"format\":\"TaxPlanner.Import\",\"version\":2,\"rows\":[]}")]
    [InlineData("bad.pdf", "%PDF-1.7\ninvalid")]
    public async Task CorruptOrMislabeledFilesAreRejected(string name, string content)
    {
        using var directory = new SqliteTestDatabase();
        var path = await WriteAsync(directory, name, content);
        await Assert.ThrowsAsync<TaxDataException>(() => Reader().ReadAsync(path, Token));
    }

    [Fact]
    public async Task FormulaAndOversizedInputAreRejected()
    {
        using var directory = new SqliteTestDatabase();
        var path = In(directory, "formula.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("월별 급여");
            sheet.Cell("A1").Value = "월";
            sheet.Cell("B1").Value = "기본급";
            sheet.Cell("A2").Value = 1;
            sheet.Cell("B2").FormulaA1 = "1+2";
            workbook.SaveAs(path);
        }
        Assert.Contains("수식", (await Assert.ThrowsAsync<TaxDataException>(() => Reader().ReadAsync(path, Token))).Message);
        var oversized = In(directory, "too-large.csv");
        await using (var output = File.Create(oversized)) { output.SetLength(FileImportService.MaximumBytes + 1); }
        Assert.Contains("20MB", (await Assert.ThrowsAsync<TaxDataException>(() => Reader().ReadAsync(oversized, Token))).Message);
    }

    [Fact]
    public async Task UnrecognizedAndImageOnlyPdfNeverCreateAutomaticallySelectedRows()
    {
        using var directory = new SqliteTestDatabase();
        var path = In(directory, "unknown.pdf");
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        builder.AddPage(595, 841).AddText("Social id 123456-1234567", 10, new PdfPoint(24, 800), font);
        builder.AddPage(595, 841);
        await File.WriteAllBytesAsync(path, builder.Build(), Token);
        var report = await Reader().ReadAsync(path, Token);
        Assert.Empty(report.Rows);
        Assert.Contains(report.Notices, item => item.Contains("OCR", StringComparison.Ordinal));
        Assert.Equal(2, report.PdfPages!.Count);
        Assert.Contains(report.PdfPages[0].Lines, line => line.Contains("[식별번호 숨김]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConfirmedBatchIsAtomicScopedAuditedAndUndoableAfterReopening()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var data = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(data, scope);
        var other = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var file = await ReadCsvAsync(database, "mixed.csv", """
            자료 종류,귀속연도,월,근무지,기본급,상여금,지급일,증빙 키,금액,결제수단,특별 사용처,세부 유형
            월별 급여,2026,1,테스트 근무지,3000000,0,,,,,,
            카드,2026,,,,,2026-01-10,CARD-A,9000,신용카드,일반,일반 적격 지출
            """);
        var vm = new ImportWorkspaceViewModel(Reader(), Validator(database), History(database), new(), new());
        await vm.SetContextAsync(scope, DataKind.Actual, "합성 사용자", [job], []);
        await vm.AnalyzeAsync(In(database, "mixed.csv"));
        Assert.True(vm.CanApply, vm.Status);
        Assert.Empty(await data.ListAsync<MonthlySalary>(scope, Token));
        await vm.ApplyConfirmedAsync();

        var audit = Assert.Single(await History(database).ListAsync(scope, DataKind.Actual, Token));
        Assert.Equal(2, audit.RecordCount);
        Assert.Contains(audit.Origins, origin => origin.Location == "CSV 3행");
        Assert.Equal(3_000_000m, Assert.Single(await data.ListAsync<MonthlySalary>(scope, Token)).Amounts.BasicPay);
        Assert.Equal(9_000m, Assert.Single((await new WorksheetStore(data).LoadAsync(scope, DataKind.Actual)).Document.List("card")).Money("amount"));
        Assert.True((await ReviewAsync(database, scope, file)).DuplicateFile);
        Assert.Empty(await History(database).ListAsync(other, DataKind.Actual, Token));
        Assert.Empty(await History(database).ListAsync(scope, DataKind.Estimated, Token));
        await Assert.ThrowsAsync<TaxDataException>(() => History(database).UndoAsync(other, DataKind.Actual, audit.Id, Token));
        await History(database).UndoAsync(scope, DataKind.Actual, audit.Id, Token);
        Assert.Empty(await data.ListAsync<MonthlySalary>(scope, Token));
        Assert.Empty((await new WorksheetStore(data).LoadAsync(scope, DataKind.Actual)).Document.List("card"));
        Assert.True(Assert.Single(await History(database).ListAsync(scope, DataKind.Actual, Token)).ReversedAtUtc.HasValue);
        Assert.NotNull((await ReviewAsync(database, scope, file)).Plan);
    }

    [Fact]
    public async Task SameCardReceiptWithAnotherSpendingCategoryAndConflictingZeroAreRejected()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var data = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(data, scope);
        await data.SaveMonthsAsync(scope, job.Id, DataKind.Actual, new Dictionary<int, SalaryAmounts?> { [2] = new() { Bonus = 0m } }, Token);
        var file = await ReadCsvAsync(database, "duplicate.csv", """
            자료 종류,귀속연도,월,상여금,지급일,증빙 키,금액,결제수단,특별 사용처,세부 유형
            월별 급여,2026,2,5000,,,,,,
            카드,2026,,,2026-02-10,A-001,1000,신용카드,일반,일반 적격 지출
            카드,2026,,,2026-02-10,a-001,1000,신용카드,전통시장,일반 적격 지출
            """);
        var report = await ReviewAsync(database, scope, file);
        Assert.Null(report.Plan);
        Assert.Equal([ImportRowState.Conflict, ImportRowState.Ready, ImportRowState.Conflict], report.Rows.Select(row => row.State));
        Assert.Equal(0m, Assert.Single(await data.ListAsync<MonthlySalary>(scope, Token)).Amounts.Bonus);
    }

    [Fact]
    public async Task AnnualTotalsAreSavedPerJobAndCannotBeCombinedWithMonthlyPayroll()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var data = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(data, scope);
        var annual = await ReadCsvAsync(database, "annual.csv", "자료 종류,귀속연도,근무지,기본급,상여금\n연간 급여,2026,테스트 근무지,45000000,0");
        var monthly = await ReadCsvAsync(database, "monthly.csv", "귀속연도,월,기본급\n2026,2,3500000");
        var planned = Assert.IsType<ImportApplyPlan>((await ReviewAsync(database, scope, annual)).Plan);
        await History(database).ApplyAsync(planned, Token);
        var saved = (await new WorksheetStore(data).LoadAsync(scope, DataKind.Actual)).Document;
        Assert.True(saved.AnnualPayroll);
        var owner = (await data.GetUserAsync(scope.UserId, Token))!;
        var year = (await data.GetYearAsync(scope, Token))!;
        var calculation = new SettlementProjection().BuildInput(owner, year, DataKind.Actual, saved, [], [job], [], []);
        Assert.Equal(45_000_000m, Assert.Single(calculation.Employments!).BasicPay);
        Assert.Equal(ImportRowState.Conflict, Assert.Single((await ReviewAsync(database, scope, monthly)).Rows).State);
        var batch = Assert.Single(await History(database).ListAsync(scope, DataKind.Actual, Token));
        await History(database).UndoAsync(scope, DataKind.Actual, batch.Id, Token);
        Assert.NotNull((await ReviewAsync(database, scope, monthly)).Plan);
    }

    [Fact]
    public async Task StalePreviewCannotWriteAndUndoCannotOverwriteLaterManualEdits()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var data = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(data, scope);
        var file = await ReadCsvAsync(database, "salary.csv", "귀속연도,월,기본급\n2026,1,3500000");
        var plan = Assert.IsType<ImportApplyPlan>((await ReviewAsync(database, scope, file)).Plan);
        await data.SaveMonthsAsync(scope, job.Id, DataKind.Actual, new Dictionary<int, SalaryAmounts?> { [1] = new() { Bonus = 0m } }, Token);
        await Assert.ThrowsAsync<TaxDataException>(() => History(database).ApplyAsync(plan, Token));
        Assert.Empty(await History(database).ListAsync(scope, DataKind.Actual, Token));
        var fresh = Assert.IsType<ImportApplyPlan>((await ReviewAsync(database, scope, file)).Plan);
        var id = await History(database).ApplyAsync(fresh, Token);
        await data.SaveMonthsAsync(scope, job.Id, DataKind.Actual, new Dictionary<int, SalaryAmounts?> { [1] = new() { BasicPay = 4200000m, Bonus = 0m } }, Token);
        await Assert.ThrowsAsync<TaxDataException>(() => History(database).UndoAsync(scope, DataKind.Actual, id, Token));
        Assert.Equal(4_200_000m, Assert.Single(await data.ListAsync<MonthlySalary>(scope, Token)).Amounts.BasicPay);
    }

    [Fact]
    public async Task EditingEmploymentAfterPreviewInvalidatesTheBatch()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var data = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(data, scope);
        var file = await ReadCsvAsync(database, "changing-employer.csv", "귀속연도,월,근무지,기본급\n2026,1,테스트 근무지,3500000");
        var plan = Assert.IsType<ImportApplyPlan>((await ReviewAsync(database, scope, file)).Plan);
        job.CompanyName = "편집한 근무지";
        Assert.True(await data.UpdateAsync(scope, job, Token));
        await Assert.ThrowsAsync<TaxDataException>(() => History(database).ApplyAsync(plan, Token));
        Assert.Empty(await data.ListAsync<MonthlySalary>(scope, Token));
        Assert.Empty(await History(database).ListAsync(scope, DataKind.Actual, Token));
    }

    [Fact]
    public void SettlementExportPreservesZeroAndDoesNotInventAnUncalculatedAmount()
    {
        using var output = new MemoryStream();
        new ExcelSettlementExport().Write(output, new AnnualSettlementResult(2026, DataKind.Actual, TaxCalculationStatus.Incomplete,
            null, null, [], new(0m, null, null, null), [], []), "실제 입력 자료");
        output.Position = 0;
        using var workbook = new XLWorkbook(output);
        var sheet = workbook.Worksheet("정산 결과");
        Assert.True(sheet.Cell("C6").IsEmpty());
        Assert.Equal(0d, sheet.Cell("C16").GetDouble());
        Assert.True(sheet.Cell("C17").IsEmpty());
    }

    private static string In(SqliteTestDatabase database, string file) => Path.Combine(Path.GetDirectoryName(database.FilePath)!, file);

    private static async Task<string> WriteAsync(SqliteTestDatabase database, string name, string text)
    {
        var path = In(database, name);
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), Token);
        return path;
    }

    private static async Task<FileImportDocument> ReadCsvAsync(SqliteTestDatabase database, string name, string text) =>
        await Reader().ReadAsync(await WriteAsync(database, name, text), Token);

    private static ImportHistoryService History(SqliteTestDatabase database) => new(database.CreateFactory());
    private static ImportValidationService Validator(SqliteTestDatabase database)
    {
        var data = database.CreateRepository();
        return new(data, new WorksheetStore(data), new(), History(database));
    }
    private static Task<ImportReview> ReviewAsync(SqliteTestDatabase database, TaxYearScope scope, FileImportDocument file) =>
        Validator(database).ReviewAsync(scope, DataKind.Actual, file, file.Rows.Select(row => new ImportSelection(row, true, true)).ToArray(), Token);
}
