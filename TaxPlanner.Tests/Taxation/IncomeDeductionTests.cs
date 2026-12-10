using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class IncomeDeductionTests
{
    private const int Year = 2026;
    private static readonly IncomeDeductionRules Rules = new IncomeDeductionRuleProvider().LoadBundled(Year);

    [Theory]
    [InlineData(9_999_999, 0)]
    [InlineData(10_000_000, 0)]
    [InlineData(10_000_100, 15)]
    public void AppliesCardThresholdAtAndAroundTheBoundary(int spending, int expected)
    {
        var result = Card(40_000_000m, [Purchase("a", spending)]);
        Assert.Equal(10_000_000m, result.MinimumSpending);
        Assert.Equal(expected, result.Result.DeductionAmount);
    }

    [Fact]
    public void UsesNationalTaxServiceThresholdOrderAcrossAllThreeRateGroups()
    {
        // 조특법 §126의2②6 및 국세청 현금영수증 안내 cntntsId=7794.
        var result = Card(40_000_000m,
        [
            Purchase("credit", 4_000_000m),
            Purchase("debit", 2_000_000m, method: CardPaymentMethod.DebitCard),
            Purchase("books", 2_000_000m, CardSpendingCategory.CulturalExpense),
            Purchase("market", 8_000_000m, CardSpendingCategory.TraditionalMarket),
        ]);

        Assert.Equal(2_600_000m, result.ThresholdReduction);
        Assert.Equal(2_400_000m, result.Result.DeductionAmount);
        Assert.Equal(4_000_000m, result.RateBreakdown[0].EligibleSpending);
        Assert.Equal(8_000_000m, result.RateBreakdown[3].EligibleSpending);
    }

    [Fact]
    public void AppliesAdditionalLimitOnlyToTheOverflowAndSpecialBucketAmount()
    {
        var purchases = new[]
        {
            Purchase("ordinary", 32_000_000m),
            Purchase("market", 10_000_000m, CardSpendingCategory.TraditionalMarket),
        };
        var capped = Card(40_000_000m, purchases);
        var rawBelowAdditionalCeiling = Card(40_000_000m,
            [Purchase("ordinary", 32_000_000m), Purchase("market", 500_000m, CardSpendingCategory.TraditionalMarket)]);
        Assert.Equal(3_000_000m, capped.BasicDeductionLimit);
        Assert.Equal(3_000_000m, capped.AdditionalDeduction);
        Assert.Equal(6_000_000m, capped.Result.DeductionAmount);
        Assert.Equal(200_000m, rawBelowAdditionalCeiling.AdditionalDeduction);
        Assert.Equal(3_200_000m, rawBelowAdditionalCeiling.Result.DeductionAmount);
    }

    [Fact]
    public void Official2026ChildLimitsDifferFromThe2025CardOnlyRules()
    {
        var purchases = new[] { Purchase("credit", 40_000_000m) };
        var oldRules = new IncomeDeductionRuleProvider().LoadBundled(2025);
        var priorYear = new CardDeductionCalculator().Calculate(40_000_000m,
            [purchases[0] with { PaidOn = new DateOnly(2025, 11, 1) }], oldRules, 2);
        Assert.Equal(3_000_000m, priorYear.Result.DeductionAmount);
        Assert.Equal(3_500_000m, Card(40_000_000m, purchases, 1).Result.DeductionAmount);
        Assert.Equal(4_000_000m, Card(40_000_000m, purchases, 2).Result.DeductionAmount);
        Assert.Equal(2_750_000m, Card(80_000_000m, [Purchase("higher", 60_000_000m)], 1).Result.DeductionAmount);
    }

    [Fact]
    public void CultureReturnsToThePaymentMethodBucketAboveTheSalaryCeiling()
    {
        var purchases = new[] { Purchase("book", 20_000_000m, CardSpendingCategory.CulturalExpense) };
        Assert.Equal(750_000m, Card(70_000_000m, purchases).Result.DeductionAmount);
        Assert.Equal(374_999.85m, Card(70_000_004m, purchases).Result.DeductionAmount);
    }

    [Fact]
    public void DeduplicatesIdenticalTransactionsAndRejectsConflictingCategories()
    {
        var purchase = Purchase("txn", 13_000_000m, CardSpendingCategory.TraditionalMarket);
        var duplicate = Card(40_000_000m, [purchase, purchase with { TransactionKey = " ＴＸＮ " }]);
        var conflict = Card(40_000_000m, [purchase, purchase with { SpendingCategory = CardSpendingCategory.CulturalExpense }]);
        Assert.Equal(13_000_000m, duplicate.Result.EligibleAmount);
        Assert.Single(duplicate.SpendingDecisions);
        Assert.Equal(1_200_000m, duplicate.Result.DeductionAmount);
        Assert.Equal(EligibilityStatus.Unknown, conflict.Result.Eligibility);
        Assert.Null(conflict.Result.DeductionAmount);
    }

    [Fact]
    public void DeclinesExcludedPaymentsAndPreservesLegallyOverlappingMedicalAndUniformPayments()
    {
        var result = Card(40_000_000m,
        [
            Purchase("care", 6_000_000m, kind: CardPurchaseKind.Medical),
            Purchase("uniform", 4_000_000m, kind: CardPurchaseKind.EligibleEducationOrUniform),
            Purchase("vehicle", 20_000_000m, kind: CardPurchaseKind.UsedCar),
            Purchase("tax", 4_000_000m, kind: CardPurchaseKind.TaxOrUtility),
            Purchase("international", 2_000_000m, kind: CardPurchaseKind.Overseas),
            Purchase("before-work", 2_000_000m) with { IsInEmploymentPeriod = false },
        ]);
        Assert.Equal(12_000_000m, result.Result.EligibleAmount);
        Assert.Equal(26_000_000m, result.Result.ExcludedAmount);
        Assert.Equal(300_000m, result.Result.DeductionAmount);
    }

    [Theory]
    [InlineData(1_000_000, false, 0, true)]
    [InlineData(1_000_001, false, 0, false)]
    [InlineData(1_000_001, true, 5_000_000, true)]
    [InlineData(1_000_001, true, 5_000_001, false)]
    public void ChecksSpouseIncomeAndSalaryOnlyAlternatives(int income, bool onlySalary, int salary, bool qualifies)
    {
        var spouse = Person(DeductionRelationship.Spouse) with
        {
            AnnualIncomeAmount = income, HasOnlyEmploymentIncome = onlySalary, GrossEmploymentIncome = salary,
        };
        var result = Personal(PersonalInput([spouse]) with { HasLegalSpouse = true });

        Assert.Equal(qualifies ? 1_500_000m : 0m, result.Single(line => line.Code == "basicFamily").DeductionAmount);
    }

    [Fact]
    public void ChecksAgeDisabilityAndOtherFamilyClaimsWithoutCountingAnIdentityTwice()
    {
        var child = Person(DeductionRelationship.Descendant) with { BirthDate = new DateOnly(2006, 1, 1) };
        var overAge = Person(DeductionRelationship.Descendant) with { BirthDate = new DateOnly(2005, 12, 31) };
        var disabledAdult = overAge with { PersonId = Guid.NewGuid(), HasStatutoryDisability = true };
        var elsewhere = child with { PersonId = Guid.NewGuid(), ClaimedBySomeoneElse = true };
        var result = Personal(PersonalInput([child, child, overAge, disabledAdult, elsewhere]));
        var family = result.Where(item => item.Code == "basicFamily").ToArray();

        Assert.Equal(4, family.Length);
        Assert.Equal(3_000_000m, family.Sum(item => item.DeductionAmount));
        Assert.Equal(2_000_000m, result.Single(item => item.Code == "disability" && item.PersonId == disabledAdult.PersonId).DeductionAmount);
        Assert.Equal(2, new PersonalDeductionCalculator().CountCardLimitDependents(Year, [child, child, elsewhere, disabledAdult], Rules.Personal));
    }

    [Fact]
    public void LeavesUnverifiedFamilyClaimUnknownAndPrioritizesSingleParentOverWomensDeduction()
    {
        var child = Person(DeductionRelationship.Descendant);
        var input = PersonalInput([child]) with { IsWoman = true, HasLegalSpouse = false, IsHeadOfHousehold = true };
        var result = Personal(input, 30_000_000m);
        var unknown = Personal(input with { Dependents = [child with { ClaimedBySomeoneElse = null }] }, 30_000_000m);
        Assert.Equal(1_000_000m, result.Single(item => item.Code == "singleParent").DeductionAmount);
        Assert.Equal(0m, result.Single(item => item.Code == "women").DeductionAmount);
        Assert.Equal(EligibilityStatus.Unknown, unknown.Single(item => item.Code == "basicFamily").Eligibility);
    }

    [Fact]
    public void AppliesSeniorAndWomensThresholdsIndependentlyWhereBothAreAllowed()
    {
        var ascendant = Person(DeductionRelationship.Ascendant) with { BirthDate = new DateOnly(1956, 12, 31) };
        var profile = PersonalInput([ascendant]) with { IsWoman = true, HasLegalSpouse = false };
        var atBoundary = Personal(profile, 30_000_000m);
        var over = Personal(profile, 30_000_001m);
        Assert.Equal(1_000_000m, atBoundary.Single(item => item.Code == "senior" && item.PersonId == ascendant.PersonId).DeductionAmount);
        Assert.Equal(500_000m, atBoundary.Single(item => item.Code == "women").DeductionAmount);
        Assert.Equal(0m, over.Single(item => item.Code == "women").DeductionAmount);
    }

    [Fact]
    public void AppliesHousingSavingsToHeadSpouseAndChecksFullYearNoHome()
    {
        var housing = EmptyHousing() with
        {
            IsHeadAtYearEnd = false, IsSpouseOfHeadAtYearEnd = true,
            HouseholdHadNoHomeAllYear = true, HouseholdHomeCountAtYearEnd = 0,
            SavingsDeposits = 3_200_000m, SavingsProofAndAccountQualified = true,
        };
        var qualified = Housing(housing, 70_000_000m).Single(item => item.Code == "housingSavings");
        var over = Housing(housing, 70_000_001m).Single(item => item.Code == "housingSavings");
        var hadHome = Housing(housing with { HouseholdHadNoHomeAllYear = false }, 70_000_000m)
            .Single(item => item.Code == "housingSavings");
        Assert.Equal(1_200_000m, qualified.DeductionAmount);
        Assert.Equal(200_000m, qualified.ExcludedAmount);
        Assert.Equal(EligibilityStatus.Ineligible, over.Eligibility);
        Assert.Equal(EligibilityStatus.Ineligible, hadHome.Eligibility);
    }

    [Fact]
    public void AppliesTheCombinedRentAndSavingsCapAndRejectsNonqualifyingRental()
    {
        var loan = new RentalDebtInput(8_000_000m)
        {
            Lender = RentalLenderKind.FinancialInstitution,
            BorrowedOn = new DateOnly(2025, 12, 1), QualifyingLeaseDate = new DateOnly(2026, 3, 1),
            QualifyingHomeSizeAndLand = true, HasEvidenceAndIsActualBorrower = true,
            LandlordPaidDirectlyOrQualifiedRefinance = true,
        };
        var housing = EmptyHousing() with
        {
            IsHeadAtYearEnd = true, HouseholdHadNoHomeAllYear = true, HouseholdHomeCountAtYearEnd = 0,
            SavingsDeposits = 3_000_000m, SavingsProofAndAccountQualified = true, Rental = loan,
        };
        var items = Housing(housing, 60_000_000m);
        Assert.Equal(3_200_000m, items.Single(item => item.Code == "rentalDebt").DeductionAmount);
        Assert.Equal(800_000m, items.Single(item => item.Code == "housingSavings").DeductionAmount);
        var rejected = Housing(housing with { Rental = loan with { QualifyingHomeSizeAndLand = false } }, 60_000_000m);
        Assert.Equal(EligibilityStatus.Ineligible, rejected.Single(item => item.Code == "rentalDebt").Eligibility);
    }

    [Theory]
    [InlineData(15, true, true, 20_000_000)]
    [InlineData(15, true, false, 18_000_000)]
    [InlineData(15, false, false, 8_000_000)]
    [InlineData(10, false, true, 6_000_000)]
    [InlineData(10, false, false, 0)]
    public void AppliesLegallyVerifiedMortgageTermAndPaymentLimits(int years, bool fixedRate, bool amortizing, int expected)
    {
        var loan = new MortgageDeductionInput(30_000_000m)
        {
            BorrowedOn = new DateOnly(2026, 1, 2), TitleRegisteredOn = new DateOnly(2026, 1, 1),
            AssessedHomeValueAtAcquisition = 600_000_000m, TermYears = years,
            FixedRateUnderStatute = fixedRate, NonDeferredAmortizationUnderStatute = amortizing,
            IsBorrowerAndHomeOwner = true, IsQualifyingSecuredPurchaseLoanWithEvidence = true,
            UsesSpecialMortgageRegime = false,
        };
        var housing = EmptyHousing() with { IsHeadAtYearEnd = true, HouseholdHomeCountAtYearEnd = 1, Mortgage = loan };
        Assert.Equal(expected, Housing(housing, 50_000_000m).Single(item => item.Code == "mortgage").DeductionAmount);
        Assert.Equal(0m, Housing(housing with { HouseholdHomeCountAtYearEnd = 2 }, 50_000_000m)
            .Single(item => item.Code == "mortgage").DeductionAmount);
    }

    [Fact]
    public void CalculatesTheNewlyEnactedGrowthFundBracketsForAnAdultWithoutPriorYearPay()
    {
        var growth = new OtherDeductionInput("nationalGrowthFund", 60_000_000m, EligibilityStatus.Unknown)
        {
            GrowthFund = new GrowthFundDeductionInput
            {
                SubscriptionDate = new DateOnly(2026, 5, 12), DateOfBirth = new DateOnly(2005, 1, 1),
                HadTaxableEmploymentPreviousYear = false, InvestmentCommitmentYears = 3,
                IsQualifiedAccountAndNewInvestment = true, HasProofForThisTaxYear = true,
            },
        };
        Assert.Equal(17_000_000m, Assert.Single(new OtherIncomeDeductionCalculator().Calculate(100_000_000m, [growth], Rules)).DeductionAmount);
        Assert.Equal(10_000_000m, Assert.Single(new OtherIncomeDeductionCalculator().Calculate(10_000_000m, [growth], Rules)).DeductionAmount);
    }

    [Fact]
    public void ReproducesTheNationalTaxServiceBasicRateExampleFromUnderlyingDeductions()
    {
        // 국세청 2025 귀속 참고 4(게시물 1347723), 인적·연금·건강보험 공식이 같은 2026 규칙으로 회귀 검증.
        var spouse = Person(DeductionRelationship.Spouse) with { AnnualIncomeAmount = 1_000_000m };
        var details = EmptyDetails() with
        {
            Personal = PersonalInput([spouse]) with { HasLegalSpouse = true },
            PublicPension = new PublicPensionDeductionInput(2_500_000m, 0m),
            SocialInsurance = new SocialInsuranceDeductionInput(1_500_000m, 0m, 0m),
        };
        var result = new IncomeDeductionService().Calculate(TaxInput(200_000_000m, 5_000_000m), details);

        Assert.Equal(7_000_000m, result.LimitSummary.AllowedDeduction);
        Assert.Equal(171_350_000m, result.Tax.TaxBase);
        Assert.Equal(45_173_000m, result.Tax.CalculatedIncomeTax);
        Assert.Equal(2_660_000m, result.EstimatedIncomeTaxSavings);
    }

    [Fact]
    public void PassesRawCappedTotalsToPhaseThreeSoTheOverallLimitAppliesOnlyOnce()
    {
        var details = EmptyDetails() with
        {
            Other =
            [
                new("ventureInvestment", 24_000_000m, EligibilityStatus.Eligible),
                new("employeeStockOwnership", 4_000_000m, EligibilityStatus.Eligible),
            ],
            PublicPension = new PublicPensionDeductionInput(1_000_000m, 0m),
        };
        var result = new IncomeDeductionService().Calculate(TaxInput(195_000_000m), details);
        Assert.Equal(28_000_000m, result.LimitSummary.CoveredDeduction);
        Assert.Equal(3_000_000m, result.LimitSummary.Excess);
        Assert.Equal(27_500_000m, result.LimitSummary.AllowedDeduction);
        Assert.Equal(3_000_000m, result.Tax.DeductionLimitExcess);
        Assert.Equal(150_850_000m, result.Tax.TaxBase);
    }

    [Fact]
    public void PreservesIncompleteCalculationWhenActualContributionDataIsMissing()
    {
        var result = new IncomeDeductionService().Calculate(TaxInput(30_000_000m),
            EmptyDetails() with { PublicPension = new PublicPensionDeductionInput(null, 0m) });
        Assert.Equal(TaxCalculationStatus.Incomplete, result.Tax.Status);
        Assert.Null(result.LimitSummary.AllowedDeduction);
        Assert.Null(result.EstimatedIncomeTaxSavings);
        Assert.NotEmpty(result.Items.Single(item => item.Code == "nationalPension").MissingInputs);
    }

    [Fact]
    public void ReducesPensionWhenDeductionsExceedTheEmploymentIncomeUnderArticleFiftyOne()
    {
        var details = EmptyDetails() with
        {
            PublicPension = new PublicPensionDeductionInput(2_000_000m, 0m),
            SocialInsurance = new SocialInsuranceDeductionInput(2_000_000m, 0m, 0m),
        };
        var result = new IncomeDeductionService().Calculate(TaxInput(10_000_000m), details);
        var pension = result.Items.Single(item => item.Code == "nationalPension");
        Assert.Equal(1_000_000m, pension.DeductionAmount);
        Assert.Equal(1_000_000m, pension.UnappliedDeductionAmount);
        Assert.Equal(4_500_000m, result.DeductionAppliedToTaxBase);
        Assert.Equal(0m, result.Tax.TaxBase);
    }

    private static CardDeductionSummary Card(decimal gross, IReadOnlyList<CardPurchaseInput> purchases, int? children = 0) =>
        new CardDeductionCalculator().Calculate(gross, purchases, Rules, children);

    private static CardPurchaseInput Purchase(string id, decimal amount,
        CardSpendingCategory category = CardSpendingCategory.General, CardPaymentMethod method = CardPaymentMethod.CreditCard,
        CardPurchaseKind kind = CardPurchaseKind.OrdinaryEligible) =>
        new(id, new DateOnly(Year, 11, 1), amount, method, category, kind) { IsInEmploymentPeriod = true };

    private static DependentDeductionInput Person(DeductionRelationship relationship) =>
        new(Guid.NewGuid(), relationship)
        {
            BirthDate = relationship == DeductionRelationship.Spouse ? new DateOnly(1990, 1, 1) : new DateOnly(2010, 1, 1),
            AnnualIncomeAmount = 0m, HasOnlyEmploymentIncome = false, HasStatutoryDisability = false,
            MeetsSupportRequirement = true, ClaimedBySomeoneElse = false,
        };

    private static PersonalDeductionInput PersonalInput(IReadOnlyList<DependentDeductionInput> dependents) =>
        new()
        {
            TaxpayerBirthDate = new DateOnly(1990, 1, 1), TaxpayerHasStatutoryDisability = false,
            IsWoman = false, HasLegalSpouse = false, IsHeadOfHousehold = true, Dependents = dependents,
        };

    private static IReadOnlyList<IncomeDeductionResult> Personal(PersonalDeductionInput input, decimal income = 50_000_000m) =>
        new PersonalDeductionCalculator().Calculate(Year, income, input, Rules.Personal);

    private static HousingDeductionInput EmptyHousing() =>
        new()
        {
            AmountsRestrictedToEmploymentPeriod = true, SavingsDeposits = 0m,
            Mortgage = new MortgageDeductionInput(0m), Rental = new RentalDebtInput(0m),
        };

    private static IReadOnlyList<IncomeDeductionResult> Housing(HousingDeductionInput housing, decimal gross) =>
        new HousingDeductionCalculator().Calculate(Year, gross, housing, Rules.Housing);

    private static IncomeDeductionDetails EmptyDetails() =>
        new()
        {
            Personal = PersonalInput([]), PublicPension = new PublicPensionDeductionInput(0m, 0m),
            SocialInsurance = new SocialInsuranceDeductionInput(0m, 0m, 0m),
            Housing = EmptyHousing(), CardPurchases = [], Other = [],
        };

    private static TaxCalculationInput TaxInput(decimal income, decimal exempt = 0m) =>
        new() { TaxYear = Year, IsResident = true, Employments = [new EmploymentIncomeInput(income, exempt)] };
}
