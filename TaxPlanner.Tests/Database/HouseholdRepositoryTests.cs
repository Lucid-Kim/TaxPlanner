using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;
using TaxPlanner.Infrastructure.Repositories;
using Xunit;
using static TaxPlanner.App.Services.WorksheetStore;

namespace TaxPlanner.Tests.Database;

public sealed class HouseholdRepositoryTests
{
    [Fact]
    public async Task BothSpousesCanOpenTheSameHouseholdAndLinksAreYearScoped()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var data = database.CreateRepository();
        var first = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var second = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var stranger = await SqliteTestDatabase.CreateTaxYearAsync(data);
        var prior = await SqliteTestDatabase.CreateTaxYearAsync(data, 2025, first.UserId);
        var firstFamily = SqliteTestDatabase.NewFamilyMember(first, Guid.NewGuid());
        var secondFamily = SqliteTestDatabase.NewFamilyMember(second, Guid.NewGuid());
        var strangerFamily = SqliteTestDatabase.NewFamilyMember(stranger, Guid.NewGuid());
        await data.AddAsync(first, firstFamily, token);
        await data.AddAsync(second, secondFamily, token);
        await data.AddAsync(stranger, strangerFamily, token);

        var repository = new HouseholdRepository(database.CreateFactory());
        await repository.SaveAsync(first, second.UserId, "합성 가구", false, true, token);
        await repository.SaveDependentAsync(second, secondFamily.Id, firstFamily.Id, true, token);
        await Assert.ThrowsAsync<TaxDataException>(() => repository.SaveDependentAsync(first, firstFamily.Id, strangerFamily.Id, true, token));
        await Assert.ThrowsAsync<TaxDataException>(() => repository.SaveAsync(stranger, second.UserId, "다른 가구", false, false, token));

        var reopened = new HouseholdRepository(database.CreateFactory());
        var household = Assert.IsType<TaxPlanner.Core.Interfaces.HouseholdRegistration>(await reopened.GetAsync(first, token));
        Assert.Equal(household.Household.Id, (await reopened.GetAsync(second, token))!.Household.Id);
        Assert.True(household.Spouse.ConfirmedNoIncome);
        Assert.Null(await reopened.GetAsync(stranger, token));
        Assert.Null(await reopened.GetAsync(prior, token));
        var link = Assert.Single(household.Dependents);
        Assert.Equal(firstFamily.Id, link.PrimaryFamilyId);
        Assert.True(link.NoExternalClaimConfirmed);
        await Assert.ThrowsAsync<TaxDataException>(() => reopened.RemoveDependentAsync(stranger, link.Id, token));
        await Assert.ThrowsAsync<TaxDataException>(() => data.DeleteAsync<FamilyMember>(first, firstFamily.Id, token));
        await reopened.RemoveDependentAsync(second, link.Id, token);
        Assert.NotNull(await data.GetAsync<FamilyMember>(first, firstFamily.Id, token));
        await reopened.SaveDependentAsync(first, firstFamily.Id, secondFamily.Id, false, token);
        await reopened.UnlinkAsync(second, token);
        Assert.Null(await reopened.GetAsync(first, token));
        Assert.Null(await reopened.GetAsync(second, token));
        Assert.NotNull(await data.GetAsync<FamilyMember>(second, secondFamily.Id, token));
    }

    [Fact]
    public async Task PhaseNineMigrationPreservesPhaseEightIncomeAndCreatesBackup()
    {
        using var database = new SqliteTestDatabase();
        var token = TestContext.Current.CancellationToken;
        var factory = database.CreateFactory();
        await using (var context = factory.CreateDbContext())
        {
            await context.Database.OpenConnectionAsync(token);
            await context.GetService<IMigrator>().MigrateAsync("20261208073049_SettlementWorksheet", token);
        }
        var data = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(data);
        await data.AddAsync(scope, new AnnualIncomeSummary { UserId = scope.UserId, TaxYear = scope.TaxYear,
            Amounts = new SalaryAmounts { BasicPay = 91_234_567m, WithheldLocalIncomeTax = 70_000m } }, token);

        await factory.InitializeAsync(token);
        await using var migrated = factory.CreateDbContext();
        Assert.Contains(await migrated.Database.GetAppliedMigrationsAsync(token), name => name.EndsWith("_HouseholdAllocation", StringComparison.Ordinal));
        Assert.Empty(await migrated.Database.GetPendingMigrationsAsync(token));
        Assert.Single(System.IO.Directory.GetFiles(database.BackupDirectoryPath, "TaxPlanner-*.db"));
        Assert.Equal(91_234_567m, Assert.Single(await data.ListAsync<AnnualIncomeSummary>(scope, token)).Amounts.BasicPay);
    }

    [Fact]
    public async Task WorkspaceUsesIndependentSavedInputsAndDoesNotModifyPayrollOrWorksheets()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var data = database.CreateRepository();
        var store = new WorksheetStore(data);
        var first = await CreateEarnedProfileAsync("합성 본인", 58_000_000m);
        var second = await CreateEarnedProfileAsync("합성 배우자", 81_000_000m);
        var repository = new HouseholdRepository(database.CreateFactory());
        var service = new HouseholdService(repository, data, store, new(), new DeductionAllocationOptimizer(new(), new(), new()));
        var view = new HouseholdWorkspaceViewModel(service, data);

        await view.SetContextAsync(first, DataKind.Actual, SettlementBasis.Recorded);
        view.Spouse = Assert.Single(view.Profiles);
        await view.SaveHouseholdCommand.ExecuteAsync(null);
        Assert.True(view.Registered);
        var firstBefore = (await store.LoadAsync(first, DataKind.Actual)).Record!.Document;
        var secondBefore = (await store.LoadAsync(second, DataKind.Actual)).Record!.Document;
        await view.CompareCommand.ExecuteAsync(null);

        Assert.Equal(3, view.Current.Count);
        Assert.True(view.Issues.Count == 0, string.Join(" / ", view.Current.Select(row => row.Status).Concat(view.Issues.Select(row => row.Reason))));
        Assert.Equal("검증 조합 최저", Assert.Single(view.Options).Rank);
        Assert.Equal(firstBefore, (await store.LoadAsync(first, DataKind.Actual)).Record!.Document);
        Assert.Equal(secondBefore, (await store.LoadAsync(second, DataKind.Actual)).Record!.Document);
        Assert.Equal(81_000_000m, Assert.Single(await data.ListAsync<AnnualIncomeSummary>(second, token)).Amounts.BasicPay);

        await repository.SaveAsync(first, second.UserId, "합성 가구", false, true, token);
        var report = await service.CompareAsync(first, DataKind.Actual, SettlementBasis.Recorded, token);
        Assert.Empty(report.Verified);
        Assert.Contains("일치하지 않습니다", report.Current.Spouse.Issue);

        async Task<TaxYearScope> CreateEarnedProfileAsync(string label, decimal pay)
        {
            var owner = new UserProfile { DisplayName = label, BirthDate = new(1985, 1, 1), IsMarried = true,
                MarriageRegisteredOn = new(2015, 1, 1) };
            await data.SaveUserAsync(owner, token);
            var scope = new TaxYearScope(owner.Id, 2026);
            await data.SaveYearAsync(scope, new TaxYearProfile { UserId = owner.Id, TaxYear = 2026, IsResident = true,
                IsHeadOfHousehold = false }, token);
            await SqliteTestDatabase.CreateEmploymentAsync(data, scope);
            await data.AddAsync(scope, new AnnualIncomeSummary { UserId = owner.Id, TaxYear = 2026,
                Amounts = new SalaryAmounts { BasicPay = pay, Bonus = 0m, OtherTaxablePay = 0m, NonTaxablePay = 0m,
                    NationalPension = 0m, HealthInsurance = 0m, LongTermCareInsurance = 0m, EmploymentInsurance = 0m,
                    WithheldIncomeTax = 3_000_000m, WithheldLocalIncomeTax = 300_000m } }, token);
            await store.SaveAsync(scope, DataKind.Actual, null, new WorksheetDocument
            {
                AnnualPayroll = true,
                Reviewed = ["card", "otherIncome", "sme", "otherReduction", "insurance", "medical", "education", "donations"],
                Sections = new(StringComparer.Ordinal)
                {
                    ["taxpayer"] = [Values(Guid.NewGuid(), ("disabled", false), ("woman", false), ("familyReviewed", true))],
                    ["publicPension"] = [Values(Guid.NewGuid(), ("amount", 0m))],
                    ["housing"] = [Values(Guid.NewGuid(), ("savings", 0m))],
                    ["rental"] = [Values(Guid.NewGuid(), ("amount", 0m))],
                    ["mortgage"] = [Values(Guid.NewGuid(), ("amount", 0m))],
                    ["rent"] = [Values(Guid.NewGuid(), ("amount", 0m))],
                    ["pension"] = [Values(Guid.NewGuid(), ("savings", 0m), ("irp", 0m), ("isa", 0m))],
                },
            });
            return scope;
        }
    }
}
