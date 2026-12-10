using System.Text.Json;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;
using TaxPlanner.Tests.Database;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class SimulationTests
{
    private const int Year = 2026;
    private static readonly DateOnly PaidOn = new(Year, 9, 5);
    private static readonly Guid Job = Guid.Parse("E5811908-460E-4537-A51F-5B1E1229BA16");
    private readonly SimulationService service = new();

    [Fact]
    public void EveryCardAdditionKeepsTheSourceAndUsesTheExistingCardEngine()
    {
        var baseline = Baseline();
        var original = JsonSerializer.Serialize(baseline);
        var changes = new SimulationChange[]
        {
            Add(SimulationChangeKind.CreditCard, 200_000m),
            Add(SimulationChangeKind.DebitCard, 300_000m),
            Add(SimulationChangeKind.CashReceipt, 400_000m),
            Add(SimulationChangeKind.TraditionalMarket, 500_000m) with { PaymentMethod = CardPaymentMethod.CashReceipt },
            Add(SimulationChangeKind.PublicTransport, 600_000m) with { PaymentMethod = CardPaymentMethod.DebitCard },
        };
        var result = service.Calculate(baseline, new(changes));

        Assert.True(result.IsComplete);
        Assert.Equal(DataKind.Actual, result.Before.DataKind);
        Assert.Equal(DataKind.Simulated, result.After!.DataKind);
        Assert.Equal(2_000_000m, result.Comparison.CashFlow!.Spending);
        Assert.Equal(0m, result.Comparison.CashFlow.Deposits);
        Assert.Equal(18_000_000m, result.After.Selected!.Income!.Card.Result.InputAmount);
        Assert.True(result.After.Selected.Income.Card.Result.DeductionAmount > result.Before.Selected!.Income!.Card.Result.DeductionAmount);
        Assert.Equal(result.Comparison.BeforeDecidedTax - result.Comparison.AfterDecidedTax, result.Comparison.TaxSavings);
        Assert.Equal(2_000_000m - result.Comparison.TaxSavings, result.Comparison.NetBurden);
        Assert.Equal(original, JsonSerializer.Serialize(baseline));
    }

    [Fact]
    public void CreditToDebitOnlyMovesPlannedSpendingAndDoesNotDoubleCount()
    {
        var actual = Baseline();
        var convert = Add(SimulationChangeKind.CreditToDebit, 1_000_000m) with { TransactionKey = "projected-card" };
        var rejected = service.Calculate(actual, new([convert]));
        Assert.Null(rejected.After);
        Assert.Contains(rejected.Warnings, warning => warning.Contains("예상 또는 시나리오"));

        var planned = actual with { DataKind = DataKind.Estimated };
        var changed = service.Calculate(planned, new([convert]));
        Assert.True(changed.IsComplete);
        Assert.Equal(0m, changed.Comparison.CashFlow!.Total);
        Assert.Null(changed.Comparison.SavingsPerOutflow);
        Assert.Equal(16_000_000m, changed.After!.Selected!.Income!.Card.Result.InputAmount);
        Assert.True(changed.Comparison.TaxSavings > 0m);
        Assert.Equal(CardPaymentMethod.CreditCard, planned.IncomeDeductions!.CardPurchases![0].PaymentMethod);

        var extra = Add(SimulationChangeKind.CreditCard, 1_500_000m);
        var mixed = service.Calculate(actual, new([extra, convert with { TransactionKey = $"simulation:{extra.Id:N}" }]));
        Assert.True(mixed.IsComplete);
        Assert.Equal(1_500_000m, mixed.Comparison.CashFlow!.Total);
        Assert.Equal(17_500_000m, mixed.After!.Selected!.Income!.Card.Result.InputAmount);
    }

    [Fact]
    public void PensionAndHousingUseCombinedCapsAndReportDepositsSeparately()
    {
        var result = service.Calculate(Baseline(), new(
        [
            Add(SimulationChangeKind.PensionSavings, 4_000_000m),
            Add(SimulationChangeKind.RetirementPension, 5_000_000m),
            Add(SimulationChangeKind.HousingSavings, 3_000_000m),
        ]));
        Assert.True(result.IsComplete);
        Assert.Equal(0m, result.Comparison.CashFlow!.Spending);
        Assert.Equal(12_000_000m, result.Comparison.CashFlow.Deposits);
        Assert.Equal(6_000_000m, result.After!.Selected!.Items.Single(item => item.Code == "pensionSavings").EligibleAmount);
        Assert.Equal(3_000_000m, result.After.Selected.Items.Single(item => item.Code == "pensionRetirement").EligibleAmount);
        foreach (var name in new[] { "연금저축", "IRP" })
        {
            var opportunity = result.Opportunities.Single(item => item.Label == name);
            Assert.Equal(DeductionLimitState.Exceeded, opportunity.LimitState);
            Assert.Equal(0m, opportunity.Remaining);
        }
        Assert.True(result.Comparison.TaxSavings > 0m);
    }

    [Fact]
    public void RentMedicalAndDonationMeasureActualCashAfterReimbursement()
    {
        var baseline = Baseline();
        var rent = Add(SimulationChangeKind.Rent, 3_500_000m) with { Rent = new(4_000_000m, 5_000_000m) };
        var medical = Add(SimulationChangeKind.Medical, 2_000_000m) with { MedicalKind = MedicalCreditKind.Uncapped, Reimbursed = 200_000m };
        var donation = Add(SimulationChangeKind.Donation, 400_000m) with { DonationKind = DonationCreditKind.General };
        var result = service.Calculate(baseline, new([rent, medical, donation]));
        Assert.True(result.IsComplete);
        Assert.Equal(3_200_000m, result.Comparison.CashFlow!.Spending);
        Assert.Equal(45_000m, result.After!.Selected!.Items.Single(item => item.Code == "medicalUncapped").ComputedAmount);
        Assert.Equal(60_000m, result.After.Selected.Items.Single(item => item.Code == "donationGeneral").ComputedAmount);
        Assert.True(result.Comparison.TaxSavings > 0m);
        Assert.Null(result.Opportunities.Single(item => item.Label == "의료비").Remaining);
        Assert.Null(result.Opportunities.Single(item => item.Label == "기부금").Remaining);

        var withoutCash = service.Calculate(baseline, new([rent with { Rent = new(null, null) }]));
        Assert.True(withoutCash.IsComplete);
        Assert.Null(withoutCash.Comparison.CashFlow!.Total);
        Assert.Null(withoutCash.Comparison.NetBurden);
        Assert.Equal(3_000_000m, baseline.Credits!.Rent!.EligiblePaid);

        var overlap = baseline with
        {
            Credits = baseline.Credits with
            {
                Rent = baseline.Credits.Rent! with { IncludedInCardDeduction = true, CardReceiptIds = [] },
            },
        };
        var replacement = service.Calculate(overlap, new([rent with
        {
            Rent = rent.Rent! with { IncludedInCardDeduction = false },
        }]));
        Assert.False(replacement.IsComplete);
        Assert.Contains(replacement.Warnings, warning => warning.Contains("현금영수증"));
    }

    [Fact]
    public void SalaryAndBonusReplaceOnlyTheirOwnComponentsAndRefundCanChangeWithoutSavings()
    {
        var baseline = Baseline();
        var raise = Add(SimulationChangeKind.AnnualBasePay, 51_000_000m) with { EmploymentId = Job };
        var bonus = Add(SimulationChangeKind.Bonus, 4_000_000m) with { EmploymentId = Job };
        var result = service.Calculate(baseline, new([raise, bonus]));
        var expectedInput = baseline with
        {
            DataKind = DataKind.Simulated,
            Employments = [baseline.Employments![0] with { Income = new(57_000_000m, 1_000_000m), BasicPay = 51_000_000m, TaxableBonus = 4_000_000m }],
        };
        var expected = new FinalTaxCalculator().Calculate(expectedInput);
        Assert.Equal(56_000_000m, result.After!.GrossSalary);
        Assert.Equal(expected.IncomeTax, result.After.IncomeTax);
        Assert.Equal(expected.Balance.Total, result.After.Balance.Total);
        Assert.Equal(0m, result.Comparison.CashFlow!.Total);

        var withheld = service.Calculate(baseline, new([bonus with { Amount = 3_000_000m, PrepaidIncomeTax = 3_000_000m }]));
        Assert.Equal(0m, withheld.Comparison.TaxSavings);
        Assert.Equal(1_000_000m, withheld.Comparison.RefundIncrease);
        Assert.Null(withheld.Comparison.SavingsPerOutflow);
        Assert.Equal(3_000_000m, baseline.Employments![0].TaxableBonus);

        var sme = baseline with
        {
            Credits = baseline.Credits! with
            {
                SmeReductions = [new(Job, SmeReductionKind.Youth, 40_000_000m, EligibilityStatus.Eligible, new(Year, 1, 1), new(Year, 12, 31))],
            },
        };
        Assert.False(service.Calculate(sme, new([raise, bonus])).IsComplete);
        var withQualifiedGross = service.Calculate(sme, new([raise with { QualifiedSmeGrossAfter = 45_000_000m }, bonus]));
        Assert.True(withQualifiedGross.IsComplete);
        Assert.True(withQualifiedGross.After!.TaxReduction > 0m);
    }

    [Fact]
    public void DependentChangePreservesOtherClaimProtectionAndNeverEditsFamily()
    {
        var baseline = Baseline();
        var person = new DependentDeductionInput(Guid.NewGuid(), DeductionRelationship.Descendant)
        {
            BirthDate = new(2014, 8, 4), AnnualIncomeAmount = 0m, HasStatutoryDisability = false, ClaimedBySomeoneElse = true,
        };
        var change = new SimulationChange(Guid.NewGuid(), SimulationChangeKind.Dependent) { Dependent = person, IncludeDependent = true };
        var duplicate = service.Calculate(baseline, new([change]));
        Assert.True(duplicate.IsComplete);
        Assert.Equal(0m, duplicate.Comparison.TaxSavings);
        var approved = service.Calculate(baseline, new([change with { ConfirmSingleClaim = true }]));
        Assert.True(approved.Comparison.TaxSavings > 0m);
        Assert.Equal(2_500_000m, approved.After!.TotalIncomeDeduction - approved.Before.TotalIncomeDeduction);
        Assert.Equal(1_500_000m, approved.After.Selected!.Income!.Items.Single(item => item.Code == "basicFamily").DeductionAmount);
        Assert.Equal(1_000_000m, approved.After.Selected.Income.Items.Single(item => item.Code == "singleParent").DeductionAmount);
        Assert.Empty(baseline.IncomeDeductions!.Personal!.Dependents!);
        Assert.True(person.ClaimedBySomeoneElse);
        var withChild = baseline with
        {
            IncomeDeductions = baseline.IncomeDeductions with { Personal = baseline.IncomeDeductions.Personal with
            {
                Dependents = [person with { ClaimedBySomeoneElse = false }],
            } },
        };
        var removed = service.Calculate(withChild, new([change with { IncludeDependent = false }]));
        Assert.Single(withChild.IncomeDeductions!.Personal!.Dependents!);
        Assert.Equal(service.Calculate(baseline, SimulationInput.Empty).After!.IncomeTax, removed.After!.IncomeTax);
    }

    [Fact]
    public void MissingFactsArePreservedAndFinancialClaimsStayUnconfirmed()
    {
        var baseline = Baseline();
        var unavailable = baseline with { IncomeDeductions = baseline.IncomeDeductions! with { CardPurchases = null } };
        var result = service.Calculate(unavailable, new([Add(SimulationChangeKind.CreditCard, 100_000m)]));
        Assert.Null(result.After);
        Assert.Null(result.Comparison.TaxSavings);
        Assert.Null(unavailable.IncomeDeductions.CardPurchases);

        var unverified = service.Calculate(baseline, new([Add(SimulationChangeKind.PensionSavings, 100_000m) with
        {
            Eligibility = EligibilityStatus.Unknown,
        }]));
        Assert.False(unverified.IsComplete);
        Assert.Null(unverified.Comparison.TaxSavings);
        Assert.Equal(100_000m, unverified.Comparison.CashFlow!.Deposits);
        var excluded = service.Calculate(baseline, new([Add(SimulationChangeKind.PensionSavings, 100_000m) with
        {
            Eligibility = EligibilityStatus.Ineligible,
        }]));
        Assert.True(excluded.IsComplete);
        Assert.Equal(0m, excluded.Comparison.TaxSavings);
        Assert.Equal(100_000m, excluded.Comparison.NetBurden);
    }

    [Fact]
    public void DeepCopyDoesNotShareNestedCollectionsAndInvalidDuplicateCannotChangeTheSource()
    {
        var baseline = Baseline();
        var source = baseline with { Credits = baseline.Credits! with
        {
            Rent = baseline.Credits!.Rent! with { CardReceiptIds = ["rent-receipt"] },
        } };
        var copied = SimulationService.Copy(source);
        Assert.NotSame(source.Employments, copied.Employments);
        Assert.NotSame(source.Employments![0].Income, copied.Employments![0].Income);
        Assert.NotSame(source.IncomeDeductions!.CardPurchases, copied.IncomeDeductions!.CardPurchases);
        Assert.NotSame(source.Credits!.Rent!.CardReceiptIds, copied.Credits!.Rent!.CardReceiptIds);
        var change = Add(SimulationChangeKind.DebitCard, 100m);
        var invalid = service.Calculate(baseline, new([change, change]));
        Assert.Null(invalid.After);
        Assert.Single(baseline.IncomeDeductions!.CardPurchases!);
    }

    [Fact]
    public async Task SavedScenarioReopensWithItsOriginalBasisAndCannotWriteActualData()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var outsider = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var sameUserOtherYear = await SqliteTestDatabase.CreateTaxYearAsync(repository, Year - 1, scope.UserId);
        var job = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        var salary = new MonthlySalary
        {
            UserId = scope.UserId, TaxYear = scope.TaxYear, EmploymentRecordId = job.Id, Month = 1,
            Amounts = new SalaryAmounts { BasicPay = 9_000m, Bonus = 0m },
        };
        await repository.AddAsync(scope, salary, token);
        var card = new CardExpense { UserId = scope.UserId, TaxYear = scope.TaxYear, Amount = 500m };
        await repository.AddAsync(scope, card, token);
        var worksheet = new WorksheetStore(repository);
        var actual = await worksheet.SaveAsync(scope, DataKind.Actual, null, new WorksheetDocument());
        var store = new SimulationStore(repository);
        var baseInput = Describe(Baseline());
        var assumptions = new SimulationInput([Add(SimulationChangeKind.DebitCard, 100_000m)]);
        await store.SaveAsync(scope, null, "계산 비교", baseInput, assumptions, token);
        var reopened = new SimulationStore(database.CreateRepository());
        var saved = Assert.Single(await reopened.ListAsync(scope, token));
        var result = service.Calculate(saved.Baseline!.Income, saved.Input!);
        Assert.Equal(service.Calculate(baseInput.Income, assumptions).Comparison.RefundIncrease, result.Comparison.RefundIncrease);
        Assert.Empty(await reopened.ListAsync(outsider, token));
        Assert.Empty(await reopened.ListAsync(sameUserOtherYear, token));
        Assert.False(await reopened.DeleteAsync(outsider, saved.Record.Id, token));
        Assert.Equal(9_000m, Assert.Single(await repository.ListAsync<MonthlySalary>(scope, token)).Amounts.BasicPay);
        Assert.Equal(500m, Assert.Single(await repository.ListAsync<CardExpense>(scope, token)).Amount);
        Assert.Equal(actual.Document, (await worksheet.LoadAsync(scope, DataKind.Actual)).Record!.Document);
    }

    [Fact]
    public async Task WorkspaceCanSaveDuplicateCompareResetAndDeleteIndependentScenarios()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var store = new SimulationStore(repository);
        var view = new SimulationWorkspaceViewModel(store, service);
        await view.SetContextAsync(scope, Describe(Baseline()));
        view.ScenarioName = "원본 가정";
        var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        view.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SimulationWorkspaceViewModel.Result)
                && view.Result?.Comparison.CashFlow?.Deposits == 100_000m)
            {
                updated.TrySetResult();
            }
        };
        view.SetActive(true);
        view.NewKind = view.Kinds.Single(kind => kind.Kind == SimulationChangeKind.PensionSavings);
        view.AddLineCommand.Execute(null);
        view.Fields.Single(field => field.Field.Key == "amount").Value = "100,000";
        view.Fields.Single(field => field.Field.Key == "eligible").Value = "Eligible";
        await updated.Task.WaitAsync(TimeSpan.FromSeconds(8), token);
        await view.SaveScenarioCommand.ExecuteAsync(null);
        Assert.Equal("원본 가정", Assert.Single(view.Saved).Label);
        await view.DuplicateScenarioCommand.ExecuteAsync(null);
        Assert.Equal(2, view.Saved.Count);
        await view.CompareAsync(view.Saved);
        Assert.Equal(2, view.Comparisons.Count);
        view.ResetScenarioCommand.Execute(null);
        Assert.Empty(view.Lines);
        await view.SaveScenarioCommand.ExecuteAsync(null);
        Assert.Empty(view.SelectedSaved!.Input!.Changes);
        await view.DeleteScenarioCommand.ExecuteAsync(null);
        var original = Assert.Single(await store.ListAsync(scope, token));
        Assert.Single(original.Input!.Changes);
        view.SetActive(false);
    }

    private static SimulationBaseline Describe(AnnualSettlementInput source) =>
        new(source, "합성 실제 자료", SimulationBaseline.Versions(new FinalTaxCalculator().Calculate(source)), [], [new(Job, "합성 근무지")]);

    private static SimulationChange Add(SimulationChangeKind kind, decimal amount) => new(Guid.NewGuid(), kind)
    {
        Amount = amount, Eligibility = EligibilityStatus.Eligible, PaidOn = PaidOn,
    };

    private static AnnualSettlementInput Baseline() => new()
    {
        TaxYear = Year, IsResident = true, Choice = SettlementDeductionChoice.Itemized,
        Employments = [new(Job, new(51_000_000m, 1_000_000m), 2_000_000m, 200_000m)
        {
            StartedOn = new(Year, 1, 1), BasicPay = 46_000_000m, TaxableBonus = 3_000_000m,
        }],
        IncomeDeductions = new()
        {
            Personal = new()
            {
                TaxpayerBirthDate = new(1985, 1, 1), TaxpayerHasStatutoryDisability = false, IsWoman = false,
                HasLegalSpouse = false, IsHeadOfHousehold = true, Dependents = [],
            },
            PublicPension = new(2_000_000m, 0m), SocialInsurance = new(1_000_000m, 0m, 0m),
            Housing = new()
            {
                AmountsRestrictedToEmploymentPeriod = true, IsHeadAtYearEnd = true, HouseholdHomeCountAtYearEnd = 0,
                HouseholdHadNoHomeAllYear = true, SavingsProofAndAccountQualified = true, SavingsDeposits = 1_000_000m,
                Rental = new(0m), Mortgage = new(0m),
            },
            CardPurchases = [new("projected-card", PaidOn, 16_000_000m, CardPaymentMethod.CreditCard,
                CardSpendingCategory.General, CardPurchaseKind.OrdinaryEligible) { IsInEmploymentPeriod = true }],
            Other = [],
        },
        Credits = TaxCreditDetails.None with
        {
            Pension = new(5_000_000m, 1_000_000m, 0m),
            Rent = new(3_000_000m, EligibilityStatus.Eligible)
            {
                HouseholdRentsWithoutOwningAtYearEnd = true, IsHeadOrQualifiedMember = true, TenantAndRegisteredAddressMatch = true,
                MeetsHomeSizeOrValue = true, IncludedInCardDeduction = false, UsesSeparateResidenceSpouseRule = false,
            },
        },
    };
}
