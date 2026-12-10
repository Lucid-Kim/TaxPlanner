using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class HouseholdAllocationTests
{
    private static readonly DateOnly PaidOn = new(2026, 6, 1);
    private static readonly Guid Primary = Guid.NewGuid();
    private static readonly Guid Spouse = Guid.NewGuid();
    private readonly DeductionAllocationOptimizer optimizer = new(new(), new(), new());

    [Fact]
    public void SeparateSettlementsKeepEachPersonsWithholdingAndCompareCombinedTax()
    {
        var child = Child();
        var first = Wages(30_000_000m, [child.Primary]);
        var second = Wages(120_000_000m, [child.Spouse], prepaid: 8_000_000m);
        var input = Pair(first, second, child);
        var report = Compare(input);

        Assert.True(report.Current.IsComplete);
        Assert.Equal(new FinalTaxCalculator().Calculate(first).Balance.Total, report.Current.Primary.Balance);
        Assert.Equal(new FinalTaxCalculator().Calculate(second).Balance.Total, report.Current.Spouse.Balance);
        Assert.Equal(report.Current.Primary.Balance + report.Current.Spouse.Balance, report.Current.Balance);
        Assert.Equal(2, report.Verified.Count);
        var best = Assert.Single(report.Verified, row => row.IsBest);
        Assert.Equal(Spouse, Assert.Single(best.Assignments).ClaimantId);
        Assert.True(best.AdditionalSavings > 0m);
        Assert.Equal(report.Current.Balance + best.AdditionalSavings, best.Taxes.Balance);
        Assert.False(Assert.Single(first.IncomeDeductions!.Personal!.Dependents!).ClaimedBySomeoneElse);
        Assert.True(Assert.Single(second.IncomeDeductions!.Personal!.Dependents!).ClaimedBySomeoneElse);
    }

    [Fact]
    public void SingleIncomeRequiresConfirmationAndDoesNotAssignToTheUnemployedProfile()
    {
        var child = Child();
        var first = Wages(47_000_000m, [child.Primary]);
        var input = Pair(first, null, child);
        Assert.False(Compare(input).Current.IsComplete);
        var report = Compare(input with { Spouse = input.Spouse with { ConfirmedNoIncome = true } });

        Assert.True(report.Current.IsComplete);
        Assert.Equal(0m, report.Current.Spouse.DecidedTax);
        Assert.Equal(0m, report.Current.Spouse.Balance);
        Assert.Equal(Primary, Assert.Single(Assert.Single(report.Verified).Assignments).ClaimantId);
    }

    [Fact]
    public void NoDependentsProducesOneComparableResultAndPreservesNontransferablePension()
    {
        var first = Wages(9_000_000m, []) with { Credits = TaxCreditDetails.None with { Pension = new(4_000_000m, 0m, 0m) } };
        var report = Compare(Pair(first, Wages(72_000_000m, [])));

        var verified = Assert.Single(report.Verified);
        Assert.Empty(verified.Assignments);
        Assert.Equal(0m, verified.Taxes.Primary.DecidedTax);
        Assert.Equal(0m, verified.AdditionalSavings);
        Assert.Equal(verified.Taxes.Spouse.DecidedTax, verified.Taxes.DecidedTax);
        Assert.Equal(4_000_000m, first.Credits.Pension!.Savings);
    }

    [Fact]
    public void MultipleDependentsKeepAllTiedBestAllocations()
    {
        var first = Child();
        var second = Child() with { Label = "둘째" };
        var report = Compare(Pair(Wages(3_000_000m, [first.Primary, second.Primary]),
            Wages(3_000_000m, [first.Spouse, second.Spouse]), first, second));

        Assert.Equal(4, report.Verified.Count);
        Assert.All(report.Verified, row =>
        {
            Assert.Equal(0m, row.Taxes.DecidedTax);
            Assert.True(row.IsBest);
            Assert.Equal(2, row.Assignments.Count);
        });
    }

    [Fact]
    public void DuplicateDependentClaimSuppressesHouseholdTotalAndRecommendations()
    {
        var child = Child();
        var input = Pair(Wages(65_000_000m, [child.Primary]), Wages(55_000_000m, [child.Spouse with { ClaimedBySomeoneElse = false }]), child);
        var report = Compare(input);

        Assert.NotNull(report.Current.Primary.DecidedTax);
        Assert.NotNull(report.Current.Spouse.DecidedTax);
        Assert.Null(report.Current.DecidedTax);
        Assert.Empty(report.Verified);
        Assert.Contains(report.Issues, row => row.Status == EligibilityStatus.Ineligible && row.Reason.Contains("동일 부양가족"));
        Assert.Null(new HouseholdTaxCalculator().Calculate(input).DecidedTax);
    }

    [Fact]
    public void SpousesSavedWagesOverrideStaleSpouseBasicDeductionFactsForHouseholdValidation()
    {
        var relative = new DependentDeductionInput(Guid.NewGuid(), DeductionRelationship.Spouse)
        {
            BirthDate = new(1985, 4, 9), AnnualIncomeAmount = 0m, HasStatutoryDisability = false,
            MeetsSupportRequirement = true, ClaimedBySomeoneElse = false,
        };
        var result = Compare(Pair(Wages(48_000_000m, [relative]), Wages(80_000_000m, [])));
        Assert.Null(result.Current.DecidedTax);
        Assert.Empty(result.Verified);
        Assert.Contains(result.Issues, row => row.Status == EligibilityStatus.Ineligible && row.Reason.Contains("배우자 프로필의 근로소득"));
    }

    [Fact]
    public void UnconfirmedFamilyAndEligibilityStayOutOfTheRecommendations()
    {
        var child = Child() with { NoExternalClaimConfirmed = false };
        var report = Compare(Pair(Wages(50_000_000m, [child.Primary]), Wages(90_000_000m, [child.Spouse]), child));
        Assert.Empty(report.Verified);
        Assert.Contains(report.Issues, row => row.Status == EligibilityStatus.Unknown && row.Reason.Contains("가구 밖"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void UnverifiedOrIneligibleMedicalPayerDoesNotProduceRecommendation(bool? payer)
    {
        var child = Child();
        var first = Wages(45_000_000m, [child.Primary]) with { Credits = TaxCreditDetails.None with { Medical = [Medical(child.Primary.PersonId, payer)] } };
        var report = Compare(Pair(first, Wages(90_000_000m, [child.Spouse]), child));

        Assert.Empty(report.Verified);
        Assert.Contains(report.Issues, row => row.Reason.Contains("의료비") && row.Status ==
            (payer is null ? EligibilityStatus.Unknown : EligibilityStatus.Ineligible));
    }

    [Fact]
    public void FamilyCardCanFollowTheEligibleClaimantWhilePayerExpensesAndPersonalCardDoNotMove()
    {
        var child = Child();
        var selfCard = Card("개인카드", null);
        var familyCard = Card("거래1", child.Primary.PersonId);
        var prior = Wages(45_000_000m, [child.Primary]);
        var first = prior with
        {
            IncomeDeductions = prior.IncomeDeductions! with { CardPurchases = [selfCard, familyCard] },
            Credits = TaxCreditDetails.None with
            {
                Medical = [Medical(child.Primary.PersonId, true)],
                Pension = new(1_000_000m, 0m, 0m),
                Education = [new("수업료", child.Primary.PersonId.ToString("N"), EducationCreditKind.PreschoolOrSchool,
                    600_000m, EligibilityStatus.Eligible, PaidOn) { HouseholdPayerConfirmed = true, HouseholdReceiptVerified = true }],
            },
        };
        var destination = Wages(85_000_000m, [child.Spouse]);
        var report = Compare(Pair(first, destination, child));
        var moved = Assert.Single(report.Verified, row => row.Assignments[0].ClaimantId == Spouse);

        Assert.Contains(moved.Conditions, condition => condition.Contains("의료비·교육비") && condition.Contains("제외"));
        Assert.Contains(moved.Conditions, condition => condition.Contains("카드 1건"));
        Assert.Equal(0m, moved.Taxes.Primary.Settlement!.Selected!.Items.Single(row => row.Code == "medical").AppliedAmount);
        Assert.Equal(0m, moved.Taxes.Spouse.Settlement!.Selected!.Items.Single(row => row.Code == "medical").AppliedAmount);
        Assert.Equal(1_000_000m, moved.Taxes.Primary.Settlement.Selected.Items.Single(row => row.Code == "pensionSavings").EligibleAmount);
        Assert.Equal(0m, moved.Taxes.Spouse.Settlement.Selected.Items.Single(row => row.Code == "pensionSavings").EligibleAmount);
        Assert.Contains(first.IncomeDeductions.CardPurchases!, row => row.FamilyMemberId == child.Primary.PersonId);
        Assert.Equal(EligibilityStatus.Eligible, Assert.Single(first.Credits.Medical!).Eligibility);
        Assert.Empty(destination.IncomeDeductions!.CardPurchases!);
    }

    [Fact]
    public void EvidenceMatchUsesCategoryAndRejectsDuplicateReceiptsAcrossSpouses()
    {
        var child = Child();
        var source = Wages(48_000_000m, [child.Primary]);
        var first = source with
        {
            IncomeDeductions = source.IncomeDeductions! with { CardPurchases = [Card("거래1", child.Primary.PersonId)] },
            Credits = TaxCreditDetails.None with { Medical = [Medical(child.Primary.PersonId, true)] },
        };
        var second = Wages(60_000_000m, [child.Spouse]);
        Assert.Equal(2, Compare(Pair(first, second, child)).Verified.Count);

        second = second with { IncomeDeductions = second.IncomeDeductions! with { CardPurchases = [Card(" 거래１ ", null)] } };
        var duplicate = Compare(Pair(first, second, child));
        Assert.Empty(duplicate.Verified);
        Assert.Contains(duplicate.Issues, row => row.Status == EligibilityStatus.Ineligible && row.Reason.Contains("동일 증빙번호"));
    }

    [Fact]
    public void FamilyDonationRequiresSeparateVerificationAndCancellationIsObserved()
    {
        var child = Child();
        var first = Wages(51_000_000m, [child.Primary]) with
        {
            Credits = TaxCreditDetails.None with { Donations = [new("donation", DonationCreditKind.General, 2026, 100_000m, EligibilityStatus.Eligible)
                { FamilyMemberPersonId = child.Primary.PersonId }] },
        };
        var input = Pair(first, Wages(80_000_000m, [child.Spouse]), child);
        var report = Compare(input);
        Assert.Equal(Primary, Assert.Single(Assert.Single(report.Verified).Assignments).ClaimantId);
        Assert.Contains(report.Issues, row => row.Status == EligibilityStatus.Unknown && row.Reason.Contains("이월"));
        Assert.Throws<OperationCanceledException>(() => optimizer.Compare(input, new CancellationToken(true)));
    }

    private HouseholdComparisonResult Compare(HouseholdTaxInput input) => optimizer.Compare(input, TestContext.Current.CancellationToken);

    private static HouseholdTaxInput Pair(AnnualSettlementInput first, AnnualSettlementInput? second, params HouseholdDependent[] children) =>
        new(2026, DataKind.Actual, new(Primary, "본인", first), new(Spouse, "배우자", second), children);

    private static HouseholdDependent Child()
    {
        var child = new DependentDeductionInput(Guid.NewGuid(), DeductionRelationship.Descendant)
        {
            BirthDate = new(2015, 6, 1), AnnualIncomeAmount = 0m, HasStatutoryDisability = false,
            MeetsSupportRequirement = true, ClaimedBySomeoneElse = false,
        };
        return new(Guid.NewGuid(), "공통 자녀", child, child with { PersonId = Guid.NewGuid(), ClaimedBySomeoneElse = true }, true);
    }

    private static CardPurchaseInput Card(string key, Guid? person) => new(key, PaidOn, 23_000_000m, CardPaymentMethod.CreditCard,
        CardSpendingCategory.General, CardPurchaseKind.Medical)
    {
        FamilyMemberId = person, HouseholdCardUserConfirmed = true, HouseholdReceiptVerified = true, IsInEmploymentPeriod = true,
    };

    private static MedicalCreditInput Medical(Guid person, bool? payer) => new("거래1", person.ToString("N"), MedicalCreditKind.Ordinary,
        3_000_000m, 0m, EligibilityStatus.Eligible, PaidOn) { HouseholdPayerConfirmed = payer, HouseholdReceiptVerified = true };

    private static AnnualSettlementInput Wages(decimal gross, IReadOnlyList<DependentDeductionInput> dependents, decimal prepaid = 1_000_000m) => new()
    {
        TaxYear = 2026, IsResident = true, Choice = SettlementDeductionChoice.Itemized,
        Employments = [new(Guid.NewGuid(), new(gross, 0m), prepaid, prepaid / 10m) { StartedOn = new(2026, 1, 1) }],
        IncomeDeductions = new()
        {
            Personal = new() { TaxpayerBirthDate = new(1985, 4, 9), TaxpayerHasStatutoryDisability = false,
                IsWoman = false, HasLegalSpouse = true, IsHeadOfHousehold = false, Dependents = dependents },
            PublicPension = new(0m, 0m), SocialInsurance = new(0m, 0m, 0m),
            Housing = new() { SavingsDeposits = 0m, Rental = new(0m), Mortgage = new(0m) }, CardPurchases = [], Other = [],
        },
        Credits = TaxCreditDetails.None,
    };
}
