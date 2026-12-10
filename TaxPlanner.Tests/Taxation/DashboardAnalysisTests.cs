using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Tests.Database;
using Xunit;
using static TaxPlanner.App.Services.WorksheetStore;

namespace TaxPlanner.Tests.Taxation;

public sealed class DashboardAnalysisTests
{
    [Fact]
    public void RecordedModeHasNoForecastAndFullYearKeepsActualRowsInPriority()
    {
        var (person, year, jobs, doc) = Data();
        var rows = FullPayroll(jobs[0]);
        var projection = new SettlementProjection();
        var recorded = projection.Calculate(person, year, DataKind.Actual, doc, [], jobs, rows, [], SettlementBasis.Recorded);
        var forecast = projection.Calculate(person, year, DataKind.Actual, doc, [], jobs, rows, [], SettlementBasis.Forecast);
        Assert.Equal(TaxCalculationStatus.Complete, recorded.Status);
        Assert.Equal(TaxCalculationStatus.Complete, forecast.Status);
        Assert.Equal(3_500_000m, recorded.GrossSalary);
        Assert.Equal(42_000_000m, forecast.GrossSalary);

        var missing = rows.Where(row => row.Month != 12).ToArray();
        Assert.Null(projection.Calculate(person, year, DataKind.Actual, doc, [], jobs, missing, [], SettlementBasis.Forecast).GrossSalary);
        var dashboard = DashboardAnalysisBuilder.Build(person, year, DataKind.Actual, SettlementBasis.Forecast, doc, doc, jobs, rows, [], forecast);
        Assert.Equal(12, dashboard.Payroll.Complete);
        Assert.Equal(100m, dashboard.Payroll.Percent);
        Assert.All(dashboard.Checks, check => Assert.True(check.Complete, check.Label));
        var chart = dashboard.PrimaryCharts.Single(chart => chart.Title == "월별 급여");
        Assert.Equal(3_500_000m, chart.Series[0].Values[0]);
        Assert.Null(chart.Series[1].Values[0]);
        Assert.Null(chart.Series[0].Values[1]);
        Assert.Equal(3_500_000m, chart.Series[1].Values[1]);
        var shares = dashboard.PrimaryCharts.Single(chart => chart.Percent).Series[0].Values;
        Assert.Equal(100m, decimal.Round(shares.Sum().GetValueOrDefault(), 6));
    }

    [Fact]
    public void AnnualDirectInputDoesNotInventMonthlyDataOrBorrowTheOtherBasis()
    {
        var (person, year, jobs, doc) = Data();
        doc.AnnualPayroll = true;
        var yearly = new[] { new AnnualIncomeSummary { DataKind = DataKind.Estimated, Amounts = Amounts(42_000_000m) } };
        var projection = new SettlementProjection();
        var actual = projection.Calculate(person, year, DataKind.Estimated, doc, [], jobs, [], yearly, SettlementBasis.Recorded);
        var forecast = projection.Calculate(person, year, DataKind.Estimated, doc, [], jobs, [], yearly, SettlementBasis.Forecast);
        Assert.Null(actual.GrossSalary);
        Assert.Equal(42_000_000m, forecast.GrossSalary);
        var dashboard = DashboardAnalysisBuilder.Build(person, year, DataKind.Estimated, SettlementBasis.Forecast, doc, doc, jobs, [], yearly, forecast);
        Assert.Empty(dashboard.PrimaryCharts[0].Series);
        Assert.Empty(dashboard.PrimaryCharts[1].Series);
        Assert.Equal(1, dashboard.Payroll.Required);
        Assert.Equal(1, dashboard.Payroll.Complete);
    }

    [Fact]
    public void CardsAvoidFalseSharedProgressAndDetailShowsVerifiedRatesAndSources()
    {
        var (person, year, jobs, doc) = Data();
        var monthly = FullPayroll(jobs[0]);
        doc.Sections["pension"] = [Entry(("savings", 5_000_000m), ("irp", 5_000_000m), ("isa", 0m))];
        var result = new SettlementProjection().Calculate(person, year, DataKind.Actual, doc, [], jobs, monthly, [], SettlementBasis.Forecast);
        var report = DashboardAnalysisBuilder.Build(person, year, DataKind.Actual, SettlementBasis.Forecast, doc, doc, jobs, monthly, [], result);
        Assert.Equal(8, report.Cards.Count);
        var savings = report.Cards.Single(card => card.Label == "연금저축");
        Assert.Equal(5_000_000m, savings.Entered);
        Assert.Equal(5_000_000m, savings.Eligible);
        Assert.Equal(1_000_000m, savings.Remaining);
        Assert.Null(report.Cards.Single(card => card.Label == "의료비").Limit);
        Assert.Null(report.Cards.Single(card => card.Label == "기부금").Remaining);
        var usage = report.DetailedCharts.Single(chart => chart.Title == "공제한도 사용률");
        Assert.DoesNotContain("의료비", usage.Labels);
        Assert.DoesNotContain("기부금", usage.Labels);
        var trace = CalculationDetail.From(result);
        Assert.Contains(trace, step => step.Label == "결정지방소득세" && step.Values.Contains("10%") && step.Sources.Count > 0);
        Assert.Contains(trace, step => step.Label == "근로소득세액공제" && step.Values.Contains("55%"));
        Assert.Contains(trace, step => step.Label == "최종 환급·납부 차액");
    }

    [Fact]
    public async Task SnapshotReopensWithNormalizedAmountsVersionsModeAndTrace()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var otherScope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var (person, year, jobs, doc) = Data();
        var rows = FullPayroll(jobs[0]);
        var projection = new SettlementProjection();
        var recorded = projection.Calculate(person, year, DataKind.Actual, doc, [], jobs, rows, [], SettlementBasis.Recorded);
        var forecast = projection.Calculate(person, year, DataKind.Actual, doc, [], jobs, rows, [], SettlementBasis.Forecast);
        var history = new SettlementHistory(repository);
        await history.SaveAsync(scope, SettlementBasis.Recorded, recorded, token);
        await history.SaveAsync(scope, SettlementBasis.Forecast, forecast, token);

        var reopened = new SettlementHistory(database.CreateRepository());
        var all = await reopened.ListAsync(scope, token);
        Assert.Equal(2, all.Count);
        Assert.Empty(await reopened.ListAsync(otherScope, token));
        var saved = Assert.Single(all, item => item.Basis == SettlementBasis.Forecast);
        Assert.Equal(forecast.IncomeTax, saved.Record.DeterminedIncomeTax);
        Assert.Equal(forecast.LocalIncomeTax, saved.Record.DeterminedLocalIncomeTax);
        Assert.Equal(forecast.GrossSalary, saved.Record.TotalSalary);
        Assert.Equal(forecast.Balance.Total, saved.Record.SettlementBalance);
        Assert.Equal(forecast.CreditRuleVersion, saved.CreditRuleVersion);
        Assert.Equal(forecast.Selected!.Income!.Tax.AppliedTaxRuleVersion, saved.Record.TaxRuleVersion);
        Assert.Equal(forecast.Trace.Count, saved.Detail!.Trace.Count);
        Assert.Contains(saved.Detail!.Trace, step => step.Code == "employment" && step.RateLines.Count == 2);
        var previous = Assert.Single(all, item => item.Basis == SettlementBasis.Recorded);
        var change = Assert.Single(SettlementHistory.Compare(previous.Totals, saved.Totals), line => line.Label == "총급여");
        Assert.Equal(38_500_000m, change.Difference);
    }

    [Fact]
    public async Task ReadsPhaseTwoSnapshotAmountsWithoutInventingUnknownDifferences()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var token = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        await repository.AddAsync(scope, new TaxCalculationResult
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, TotalSalary = 0m, CalculationBasisJson = """{"trace":[]}""",
        }, token);
        var old = Assert.Single(await new SettlementHistory(repository).ListAsync(scope, token));
        Assert.Equal(0m, old.Totals.Gross);
        Assert.Null(old.Basis);
        Assert.Null(old.Detail);
        var delta = SettlementHistory.Compare(old.Totals, old.Totals with { IncomeDeductions = 200m });
        Assert.Null(Assert.Single(delta, line => line.Label == "총 소득공제액").Difference);
    }

    [Fact]
    public async Task WorkspaceDefaultsToDashboardAndTogglingBasisRecalculatesBeforeSaving()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        var (person, year, _, doc) = Data();
        await repository.SaveUserAsync(new UserProfile
        {
            Id = scope.UserId, DisplayName = person.DisplayName, BirthDate = person.BirthDate, IsMarried = false,
        }, token);
        await repository.SaveYearAsync(scope, new TaxYearProfile
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, IsResident = year.IsResident, EmploymentType = EmploymentType.Regular,
        }, token);
        var store = new WorksheetStore(repository);
        await store.SaveAsync(scope, DataKind.Actual, null, doc);
        await repository.AddRangeAsync(scope, FullPayroll(job), token);
        var vm = new WorkspaceViewModel(repository, repository, store, new SettlementProjection());
        await vm.InitializeAsync();
        Assert.True(vm.IsDashboardPage);
        Assert.Equal(3_500_000m, vm.Dashboard?.Totals.Gross);
        await vm.ShowForecastCommand.ExecuteAsync(null);
        Assert.Equal(42_000_000m, vm.Dashboard?.Totals.Gross);
        await vm.SaveSnapshotCommand.ExecuteAsync(null);
        Assert.Equal(SettlementBasis.Forecast, Assert.Single(vm.SavedSettlements).Basis);

        Assert.True(await vm.NavigateAsync("급여 관리"));
        var autosaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.SaveStatus) && vm.SaveStatus == "급여 저장 완료")
            {
                autosaved.TrySetResult();
            }
        };
        vm.SalaryRows[0][0] = 4_000_000m;
        await autosaved.Task.WaitAsync(TimeSpan.FromSeconds(8), token);
        Assert.Equal(42_500_000m, vm.Dashboard?.Totals.Gross);
        Assert.Contains(vm.Comparison, delta => delta.Label == "총급여" && delta.Change == "+500,000원");
    }

    private static (UserProfile Person, TaxYearProfile Year, EmploymentRecord[] Jobs, WorksheetDocument Doc) Data()
    {
        var person = new UserProfile { DisplayName = "합성", BirthDate = new(1990, 1, 1), IsMarried = false };
        var year = new TaxYearProfile { UserId = person.Id, TaxYear = 2026, IsResident = true, EmploymentType = EmploymentType.Regular };
        var job = new EmploymentRecord { UserId = person.Id, TaxYear = 2026, CompanyName = "합성 근무지", Role = EmploymentRole.Primary, HiredOn = new(2026, 1, 1) };
        var doc = new WorksheetDocument();
        doc.Reviewed.UnionWith(["card", "otherIncome", "insurance", "medical", "education", "donations", "sme", "otherReduction"]);
        doc.Sections["taxpayer"] = [Entry(("disabled", false), ("woman", false), ("familyReviewed", true))];
        doc.Sections["publicPension"] = [Entry(("amount", 0m))];
        doc.Sections["housing"] = [Entry(("savings", 0m))];
        doc.Sections["rental"] = [Entry(("amount", 0m))];
        doc.Sections["mortgage"] = [Entry(("amount", 0m))];
        doc.Sections["rent"] = [Entry(("amount", 0m))];
        doc.Sections["pension"] = [Entry(("savings", 0m), ("irp", 0m), ("isa", 0m))];
        return (person, year, [job], doc);
    }

    private static EntryData Entry(params (string Key, object? Value)[] fields) => Values(Guid.NewGuid(), fields);

    private static MonthlySalary[] FullPayroll(EmploymentRecord job) =>
        [Pay(job, 1, DataKind.Actual, 3_500_000m), Pay(job, 1, DataKind.Estimated, 99_000_000m),
            .. Enumerable.Range(2, 11).Select(month => Pay(job, month, DataKind.Estimated, 3_500_000m))];

    private static MonthlySalary Pay(EmploymentRecord job, int month, DataKind kind, decimal pay) => new()
    {
        UserId = job.UserId, TaxYear = job.TaxYear, EmploymentRecordId = job.Id, DataKind = kind, Month = month, Amounts = Amounts(pay),
    };

    private static SalaryAmounts Amounts(decimal gross) => new()
    {
        BasicPay = gross, Bonus = 0m, OtherTaxablePay = 0m, NonTaxablePay = 0m, NationalPension = 0m, HealthInsurance = 0m,
        LongTermCareInsurance = 0m, EmploymentInsurance = 0m, WithheldIncomeTax = 55_000m, WithheldLocalIncomeTax = 5_500m,
    };
}
