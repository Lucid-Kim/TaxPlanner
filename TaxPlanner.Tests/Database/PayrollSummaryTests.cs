using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using Xunit;

namespace TaxPlanner.Tests.Database;

public sealed class PayrollSummaryTests
{
    [Fact]
    public async Task SummarizesOneInputSourceAndDataKindWithoutCountingTheOther()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var service = new PayrollSummaryService(repository);
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var employment = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        var formerEmployment = new EmploymentRecord
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            CompanyName = "테스트 종전 근무지",
            Role = EmploymentRole.Former,
        };
        await repository.AddAsync(scope, formerEmployment, ct);

        MonthlySalary[] salaries =
        [
            Salary(employment, 1, 1_200.05m),
            Salary(employment, 2, 300.07m),
            Salary(formerEmployment, 1, 250m),
            Salary(employment, 1, 2_000m, DataKind.Estimated),
            Salary(employment, 1, 3_000m, DataKind.Simulated),
        ];
        await repository.AddRangeAsync(scope, salaries, ct);
        await repository.AddAsync(scope, new AnnualIncomeSummary
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            DataKind = DataKind.Actual,
            Amounts = new SalaryAmounts { BasicPay = 9_000.88m },
        }, ct);

        var monthly = Assert.IsType<SalaryAmounts>(
            await service.GetAsync(scope, DataKind.Actual, PayrollInputSource.Monthly, ct));
        Assert.Equal(1_750.12m, monthly.BasicPay);
        Assert.Null(monthly.Bonus);
        Assert.Equal(0m, monthly.WithheldIncomeTax);

        var annual = await service.GetAsync(scope, DataKind.Actual, PayrollInputSource.Annual, ct);
        Assert.Equal(9_000.88m, annual?.BasicPay);
        Assert.Null(annual?.WithheldIncomeTax);
        Assert.Equal(2_000m,
            (await service.GetAsync(scope, DataKind.Estimated, PayrollInputSource.Monthly, ct))?.BasicPay);
        Assert.Equal(3_000m,
            (await service.GetAsync(scope, DataKind.Simulated, PayrollInputSource.Monthly, ct))?.BasicPay);
        Assert.Null(await service.GetAsync(scope, DataKind.Estimated, PayrollInputSource.Annual, ct));
    }

    [Fact]
    public async Task FailedSalaryBatchRollsBackOtherValidRows()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var employment = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        var existing = Salary(employment, 1, 100m);
        await repository.AddAsync(scope, existing, ct);

        MonthlySalary[] batch = [Salary(employment, 2, 200m), Salary(employment, 1, 300m)];
        await Assert.ThrowsAsync<TaxDataException>(() => repository.AddRangeAsync(scope, batch, ct));
        var saved = Assert.Single(await repository.ListAsync<MonthlySalary>(scope, ct));
        Assert.Equal(existing.Id, saved.Id);
        Assert.Equal(100m, saved.Amounts.BasicPay);
    }

    [Fact]
    public async Task AllowsOnlyOneAnnualSummaryPerScopeAndDataKind()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);

        await repository.AddAsync(scope, Summary(DataKind.Actual), ct);
        await Assert.ThrowsAsync<TaxDataException>(() => repository.AddAsync(scope, Summary(DataKind.Actual), ct));
        await repository.AddAsync(scope, Summary(DataKind.Estimated), ct);
        Assert.Equal(2, (await repository.ListAsync<AnnualIncomeSummary>(scope, ct)).Count);

        AnnualIncomeSummary Summary(DataKind kind) => new()
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            DataKind = kind,
            Amounts = new SalaryAmounts { BasicPay = 1m },
        };
    }

    private static MonthlySalary Salary(EmploymentRecord employment, int month, decimal amount,
        DataKind kind = DataKind.Actual) => new()
    {
        UserId = employment.UserId,
        TaxYear = employment.TaxYear,
        EmploymentRecordId = employment.Id,
        Month = month,
        DataKind = kind,
        Amounts = new SalaryAmounts { BasicPay = amount, WithheldIncomeTax = 0m },
    };
}
