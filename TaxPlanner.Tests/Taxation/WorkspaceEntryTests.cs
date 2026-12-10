using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Tests.Database;
using Xunit;
using static TaxPlanner.App.Services.WorksheetStore;

namespace TaxPlanner.Tests.Taxation;

public sealed class WorkspaceEntryTests
{
    [Theory]
    [InlineData("", null, true)]
    [InlineData("0", "0", true)]
    [InlineData("1,025,000", "1025000", true)]
    [InlineData("1,02", null, false)]
    [InlineData("-10", null, false)]
    [InlineData("1.00000000000000000000000000001", null, false)]
    public void MoneyEntryPreservesBlankZeroAndExactAmounts(string input, string? canonical, bool valid)
    {
        Assert.Equal(valid, FieldEditor.TryMoney(input, out var amount));
        Assert.Equal(canonical, amount?.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ExcelPasteKeepsOmittedColumnsAndRejectsAnInvalidBatch()
    {
        var existing = new SalaryRow(1, new SalaryAmounts { OtherTaxablePay = 140m });
        var parsed = PayrollSheet.ParsePaste("월\t기본급\t상여금\r\n1월\t1,200\t0\r\n2\t1300\t", [existing]);
        Assert.Equal(1200m, parsed[1].BasicPay);
        Assert.Equal(0m, parsed[1].Bonus);
        Assert.Equal(140m, parsed[1].OtherTaxablePay);
        Assert.Null(parsed[2].Bonus);
        Assert.Throws<TaxDataException>(() => PayrollSheet.ParsePaste("1\t1200\n1\t1300", [existing]));
        Assert.Throws<TaxDataException>(() => PayrollSheet.ParsePaste("1\t1200\n2\t금액 오류", [existing]));
        Assert.Null(existing.Amounts.BasicPay);
        Assert.Equal(10_001m, PayrollSheet.SplitAnnual(10_001m, [4, 5, 6]).Values.Sum());
    }

    [Fact]
    public async Task MigrationPreservesPreviousRowsAndReopeningFindsTheWorksheet()
    {
        using var database = new SqliteTestDatabase();
        var token = TestContext.Current.CancellationToken;
        var factory = database.CreateFactory();
        await using (var db = factory.CreateDbContext())
        {
            await db.GetService<IMigrator>().MigrateAsync("20261208062141_InitialDataModel", token);
        }

        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var card = new CardExpense
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, Amount = 0m, PaymentMethod = CardPaymentMethod.DebitCard,
        };
        await repository.AddAsync(scope, card, token);
        await factory.InitializeAsync(token);
        var store = new WorksheetStore(repository);
        var legacy = await store.LoadAsync(scope, DataKind.Actual);
        Assert.Equal(0m, Assert.Single(legacy.Document.List("card")).Money("amount"));
        Assert.Empty(legacy.Document.Reviewed);
        legacy.Document.Reviewed.Add("card");
        await store.SaveAsync(scope, DataKind.Actual, null, legacy.Document);

        var secondRepository = database.CreateRepository();
        var reopened = await new WorksheetStore(secondRepository).LoadAsync(scope, DataKind.Actual);
        Assert.Contains("card", reopened.Document.Reviewed);
        Assert.Equal(card.Id, Assert.Single(reopened.Document.List("card")).Id);
        Assert.NotNull(await secondRepository.GetAsync<CardExpense>(scope, card.Id, token));
        Assert.Empty((await new WorksheetStore(secondRepository).LoadAsync(scope, DataKind.Estimated)).Document.List("card"));
        Assert.Single(System.IO.Directory.GetFiles(database.BackupDirectoryPath, "*.db"));
    }

    [Fact]
    public async Task StaleWorksheetWritesAreRejectedAndScopeIsolationHolds()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var other = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var store = new WorksheetStore(repository);
        var initial = await store.SaveAsync(scope, DataKind.Actual, null, new WorksheetDocument());
        await store.SaveAsync(scope, DataKind.Actual, initial, new WorksheetDocument { AnnualPayroll = true });
        await Assert.ThrowsAsync<TaxDataException>(() => store.SaveAsync(scope, DataKind.Actual, initial, new WorksheetDocument()));
        Assert.True((await store.LoadAsync(scope, DataKind.Actual)).Document.AnnualPayroll);
        Assert.Null((await store.LoadAsync(other, DataKind.Actual)).Record);
    }

    [Fact]
    public async Task DirectEntryRejectsAnExistingReceiptWithoutOverwritingIt()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var store = new WorksheetStore(repository);
        var workspace = new WorkspaceViewModel(repository, repository, store, new SettlementProjection());
        await workspace.InitializeAsync();
        Assert.True(await workspace.NavigateAsync("소득공제"));
        await workspace.SelectSectionCommand.ExecuteAsync(SettlementSections.Card);

        await EnterAsync("proof-01", "10000");
        Assert.True(await workspace.FlushAsync(false));
        await EnterAsync("ＰＲＯＯＦ-01", "20000");
        Assert.False(await workspace.FlushAsync(false));
        Assert.Equal("receipt", workspace.FirstInvalidField?.Field.Key);
        var saved = Assert.Single((await store.LoadAsync(scope, DataKind.Actual)).Document.List("card"));
        Assert.Equal(10_000m, saved.Money("amount"));

        async Task EnterAsync(string receipt, string amount)
        {
            await workspace.NewEntryCommand.ExecuteAsync(null);
            workspace.Fields.Single(field => field.Field.Key == "receipt").Value = receipt;
            workspace.Fields.Single(field => field.Field.Key == "date").Value = "2026-01-15";
            workspace.Fields.Single(field => field.Field.Key == "amount").Value = amount;
        }
    }

    [Fact]
    public async Task BulkPayrollPreservesDistinctKindsAndRejectsInvalidValuesBeforeAnyWrite()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        await repository.SaveMonthsAsync(scope, job.Id, DataKind.Actual,
            new Dictionary<int, SalaryAmounts?> { [1] = new() { BasicPay = 0m }, [2] = new() { BasicPay = 200m } }, token);
        await repository.SaveMonthsAsync(scope, job.Id, DataKind.Estimated, new Dictionary<int, SalaryAmounts?> { [1] = new() { BasicPay = 400m } }, token);
        await Assert.ThrowsAsync<TaxDataException>(() => repository.SaveMonthsAsync(scope, job.Id, DataKind.Actual,
            new Dictionary<int, SalaryAmounts?> { [1] = null, [2] = new() { BasicPay = -1m } }, token));
        var reopened = await database.CreateRepository().ListAsync<MonthlySalary>(scope, token);
        Assert.Equal(3, reopened.Count);
        Assert.Equal(0m, reopened.Single(row => row.Month == 1 && row.DataKind == DataKind.Actual).Amounts.BasicPay);
        Assert.Equal(400m, reopened.Single(row => row.DataKind == DataKind.Estimated).Amounts.BasicPay);
    }

    [Fact]
    public void SettlementUsesActualMonthBeforeExpectedAndDoesNotInventMissingAmounts()
    {
        var job = new EmploymentRecord { HiredOn = new(2026, 1, 1), LeftOn = new(2026, 2, 28) };
        MonthlySalary Pay(int month, DataKind kind, decimal value) => new()
        {
            EmploymentRecordId = job.Id, Month = month, DataKind = kind, Amounts = new SalaryAmounts { BasicPay = value },
        };
        var totals = PayrollSheet.GetMonthlyTotals(job, 2026, DataKind.Estimated,
            [Pay(1, DataKind.Actual, 0m), Pay(1, DataKind.Estimated, 500m), Pay(2, DataKind.Estimated, 300m)]);
        Assert.Equal(300m, totals.BasicPay);
        Assert.Null(totals.Bonus);
    }

    [Fact]
    public void WorksheetAnnualPayrollAndCreditsReachTheExistingFinalTaxEngine()
    {
        var user = new UserProfile { DisplayName = "합성", BirthDate = new(1990, 1, 1), IsMarried = false };
        var year = new TaxYearProfile { UserId = user.Id, TaxYear = 2026, IsResident = true, EmploymentType = EmploymentType.Regular };
        var job = new EmploymentRecord { Role = EmploymentRole.Primary, HiredOn = new(2026, 1, 1) };
        var draft = new WorksheetDocument { AnnualPayroll = true };
        foreach (var key in new[] { "card", "otherIncome", "insurance", "medical", "education", "donations", "sme", "otherReduction" })
        {
            draft.Reviewed.Add(key);
        }

        void Section(string key, params (string Key, object? Value)[] fields) => draft.Sections[key] = [Values(Guid.NewGuid(), fields)];
        Section("taxpayer", ("disabled", false), ("woman", false), ("familyReviewed", true));
        Section("publicPension", ("amount", 0m));
        Section("housing", ("savings", 0m));
        Section("rental", ("amount", 0m));
        Section("mortgage", ("amount", 0m));
        Section("rent", ("amount", 0m));
        Section("pension", ("savings", 0m), ("irp", 0m), ("isa", 0m));
        var annual = new AnnualIncomeSummary
        {
            Amounts = new SalaryAmounts
            {
                BasicPay = 50_000_000m, Bonus = 0m, OtherTaxablePay = 0m, NonTaxablePay = 0m, NationalPension = 0m,
                HealthInsurance = 0m, LongTermCareInsurance = 0m, EmploymentInsurance = 0m,
                WithheldIncomeTax = 4_000_000m, WithheldLocalIncomeTax = 400_000m,
            },
        };
        var projection = new SettlementProjection();
        var result = projection.Calculate(user, year, DataKind.Actual, draft, [], [job], [], [annual]);
        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(SettlementDeductionChoice.Standard, result.Selected?.Choice);
        Assert.Equal(3_387_500m, result.IncomeTax);
        Assert.Equal(673_750m, result.Balance.Total);

        draft.Reviewed.Remove("medical");
        Assert.Equal(TaxCalculationStatus.Incomplete, projection.Calculate(user, year, DataKind.Actual,
            draft, [], [job], [], [annual]).Status);
    }

    [Fact]
    public async Task WorkspaceSavesAndUndoesAProfileEditAndReopensTheStoredValue()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var workspace = new WorkspaceViewModel(repository, repository, new WorksheetStore(repository), new SettlementProjection());
        await workspace.InitializeAsync();
        Assert.True(await workspace.NavigateAsync("기본정보"));
        var name = workspace.Fields.Single(field => field.Field.Key == "name");
        var original = name.Value;
        var autosaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        workspace.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.SaveStatus) && workspace.SaveStatus == "자동 저장 완료")
            {
                autosaved.TrySetResult();
            }
        };
        name.Value = "합성 사용자 변경";
        await autosaved.Task.WaitAsync(TimeSpan.FromSeconds(8), token);
        Assert.Equal("합성 사용자 변경", (await repository.GetUserAsync(scope.UserId, token))?.DisplayName);
        await workspace.UndoCommand.ExecuteAsync(null);
        Assert.Equal(original, (await repository.GetUserAsync(scope.UserId, token))?.DisplayName);
        await workspace.RedoCommand.ExecuteAsync(null);
        Assert.Equal("합성 사용자 변경", (await database.CreateRepository().GetUserAsync(scope.UserId, token))?.DisplayName);
    }

    [Fact]
    public async Task PerEmployerAnnualTotalsReopenAndUseFormerEmployerFinalizedWithholding()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var prior = new EmploymentRecord
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, CompanyName = "종전", Role = EmploymentRole.Former,
        };
        var current = new EmploymentRecord
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, CompanyName = "현", Role = EmploymentRole.Primary,
        };
        await repository.AddRangeAsync(scope, [prior, current], token);
        var worksheet = new WorksheetDocument { AnnualPayroll = true, AnnualPerJob = true };
        worksheet.AnnualByJob[prior.Id] = new SalaryAmounts
        {
            BasicPay = 20_000_000m, Bonus = 0m, OtherTaxablePay = 0m, NonTaxablePay = 0m, WithheldIncomeTax = 900m,
        };
        worksheet.AnnualByJob[current.Id] = new SalaryAmounts
        {
            BasicPay = 30_000_000m, Bonus = 0m, OtherTaxablePay = 0m, NonTaxablePay = 0m, WithheldIncomeTax = 600m,
        };
        worksheet.Sections["priorTax"] = [Values(Guid.NewGuid(), ("job", prior.Id), ("national", 31m), ("local", 7m))];
        await new WorksheetStore(repository).SaveAsync(scope, DataKind.Actual, null, worksheet);
        var reloaded = await new WorksheetStore(database.CreateRepository()).LoadAsync(scope, DataKind.Actual);
        var personal = (await repository.GetUserAsync(scope.UserId, token))!;
        var year = (await repository.GetYearAsync(scope, token))!;
        var input = new SettlementProjection().BuildInput(personal, year, DataKind.Actual, reloaded.Document,
            [], [prior, current], [], [new AnnualIncomeSummary { Amounts = new SalaryAmounts { BasicPay = 99_000_000m } }]);
        Assert.Equal(50_000_000m, input.Employments!.Sum(item => item.Income.TotalIncome));
        Assert.Equal(31m, input.Employments!.Single(item => item.EmploymentId == prior.Id).PrepaidIncomeTax);
        Assert.Equal(631m, input.Employments!.Sum(item => item.PrepaidIncomeTax));
    }

    [Fact]
    public async Task MultiMonthCopyCanBeUndoneAndRedoneAsOneChange()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        await repository.SaveMonthsAsync(scope, job.Id, DataKind.Actual,
            new Dictionary<int, SalaryAmounts?> { [1] = new() { BasicPay = 100m } }, token);
        var workspace = new WorkspaceViewModel(repository, repository, new WorksheetStore(repository), new SettlementProjection());
        await workspace.InitializeAsync();
        Assert.True(await workspace.NavigateAsync("급여 관리"));
        workspace.SetMonths([2, 3]);
        await workspace.CopyPreviousCommand.ExecuteAsync(null);
        Assert.Equal(3, (await repository.ListAsync<MonthlySalary>(scope, token)).Count);
        await workspace.UndoCommand.ExecuteAsync(null);
        Assert.Single(await repository.ListAsync<MonthlySalary>(scope, token));
        await workspace.RedoCommand.ExecuteAsync(null);
        Assert.Equal(3, (await database.CreateRepository().ListAsync<MonthlySalary>(scope, token)).Count);
    }
}
