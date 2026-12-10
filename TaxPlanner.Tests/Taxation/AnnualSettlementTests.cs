using System.IO;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class AnnualSettlementTests
{
    private const int Year = 2026;
    private static readonly TaxCreditRules Rules = new TaxCreditRuleProvider().LoadBundled(Year);
    private static readonly DateOnly First = new(Year, 1, 1);
    private static readonly DateOnly June = new(Year, 6, 1);

    [Fact]
    public void OfficialNationalTaxServiceBasicRateExampleMatchesNationalSettlement()
    {
        // 국세청 2025년 귀속 참고 4 (게시물 1347723), 같은 일반 기본세율 산식을 사용하는 2026년 회귀.
        var spouse = Person(1990, DeductionRelationship.Spouse) with { AnnualIncomeAmount = 1_000_000m };
        var result = new FinalTaxCalculator().Calculate(Input(200_000_000m) with
        {
            Employments = [Job(200_000_000m, 5_000_000m, 44_334_000m, null)],
            IncomeDeductions = Deductions() with
            {
                Personal = Personal([spouse]) with { HasLegalSpouse = true },
                PublicPension = new(2_500_000m, 0m),
                SocialInsurance = new(1_500_000m, 0m, 0m),
            },
        });

        Assert.Equal(195_000_000m, result.GrossSalary);
        Assert.Equal(16_650_000m, result.EmploymentIncomeDeduction);
        Assert.Equal(178_350_000m, result.EmploymentIncomeAmount);
        Assert.Equal(7_000_000m, result.TotalIncomeDeduction);
        Assert.Equal(171_350_000m, result.TaxBase);
        Assert.Equal(45_173_000m, result.CalculatedIncomeTax);
        Assert.Equal(200_000m, result.TaxCredits);
        Assert.Equal(44_973_000m, result.IncomeTax);
        Assert.Equal(44_334_000m, result.Balance.PrepaidIncomeTax);
        Assert.Equal(-639_000m, result.Balance.IncomeTaxBalance);
        Assert.Null(result.Balance.Total); // 공식 사례에는 지방소득세 기납부액이 없다.
        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
    }

    [Fact]
    public void OfficialNtsHometownDonationExampleMatchesTheNationalWholeWonAmount()
    {
        // 국세청 근로소득 세액공제 안내(cntntsId=7874): 100,000원 기부, 국세 공제 90,909원.
        var result = new DonationTaxCreditCalculator().Calculate(Year, 10_000_000m, 1_000_000m,
            [Donation("gov", DonationCreditKind.Hometown, Year, 100_000m)], true, Rules["donation"]);
        var item = Assert.Single(result.Items);
        Assert.Equal(90_909m, item.ComputedAmount);
        Assert.Empty(result.Carryforwards);
    }

    [Fact]
    public void MatchesThePublic2026HometaxSimulationForASyntheticSingleEmployee()
    {
        // 2026-12-09 홈택스 공개 모의계산. 본인 기본공제 외 입력 공제 없음.
        // 홈택스는 기납부 국세만 입력받으므로 지방세 300,000원은 동일 비율의 비교 입력으로 둔다.
        var result = new FinalTaxCalculator().Calculate(Input(50_000_000m) with
        {
            Employments = [Job(50_000_000m, prepaid: 3_000_000m, local: 300_000m)],
            Choice = SettlementDeductionChoice.Automatic,
        });

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(12_250_000m, result.EmploymentIncomeDeduction);
        Assert.Equal(37_750_000m, result.EmploymentIncomeAmount);
        Assert.Equal(3_387_500m, result.IncomeTax);
        Assert.Equal(-387_500m, result.Balance.IncomeTaxBalance);
        Assert.Equal(-38_750m, result.Balance.LocalIncomeTaxBalance);
        Assert.Equal(-426_250m, result.Balance.Total);
    }

    [Fact]
    public void ZeroIncomeAndExplicitZeroPrepaidSettleAtZero()
    {
        var result = new FinalTaxCalculator().Calculate(Input(0m));
        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(0m, result.IncomeTax);
        Assert.Equal(0m, result.LocalIncomeTax);
        Assert.Equal(0m, result.Balance.Total);
        Assert.Equal(SettlementBalanceKind.Even, result.Balance.Kind);
    }

    [Fact]
    public void CreditsAreCappedAtAssessedTaxAndDoNotCreateARefundOfUnpaidTaxes()
    {
        var result = new FinalTaxCalculator().Calculate(Input(15_000_000m, TaxCreditDetails.None with
        {
            Pension = new(6_000_000m, 3_000_000m, 0m),
        }));
        Assert.True(result.CalculatedIncomeTax > 0m);
        Assert.Equal(result.CalculatedIncomeTax, result.TaxCredits);
        Assert.Equal(0m, result.IncomeTax);
        Assert.Equal(0m, result.Balance.Total);
        var pension = result.Selected!.Items.Single(item => item.Code == "pensionSavings");
        Assert.True(pension.ComputedAmount > pension.AppliedAmount);
    }

    [Fact]
    public void AutomaticComparesTwoRecomputedTaxBases()
    {
        var input = Input(55_000_000m) with { Choice = SettlementDeductionChoice.Automatic };
        var calculator = new FinalTaxCalculator();
        var standard = calculator.Calculate(input);
        Assert.Equal(SettlementDeductionChoice.Standard, standard.Selected!.Choice);
        Assert.Equal(-standard.IncomeTax - standard.LocalIncomeTax, standard.Balance.Total);
        Assert.Equal(SettlementBalanceKind.AdditionalPayment, standard.Balance.Kind);

        var itemized = calculator.Calculate(input with
        {
            IncomeDeductions = Deductions() with { SocialInsurance = new(2_500_000m, 0m, 0m) },
        });
        Assert.Equal(SettlementDeductionChoice.Itemized, itemized.Selected!.Choice);
        var other = itemized.Options.Single(option => option.Choice == SettlementDeductionChoice.Standard);
        Assert.Equal(2_500_000m, other.Income!.Tax.TaxBase - itemized.TaxBase);
        Assert.True(itemized.IncomeTax < other.IncomeTax);
    }

    [Fact]
    public void SumsPriorAndCurrentPrepaidTaxesIndependently()
    {
        var prior = Job(25_000_000m, 1_000_000m, 500_000m, 41_000m) with { EndedOn = new(Year, 5, 31) };
        var current = Job(30_000_000m, 2_000_000m, 4_000_000m, 370_000m) with { StartedOn = new(Year, 7, 1) };
        var input = Input(0m) with { Employments = [prior, current], DataKind = DataKind.Simulated };
        var result = new FinalTaxCalculator().Calculate(input);
        Assert.Equal(52_000_000m, result.GrossSalary);
        Assert.Equal(4_500_000m, result.Balance.PrepaidIncomeTax);
        Assert.Equal(411_000m, result.Balance.PrepaidLocalIncomeTax);
        Assert.Equal(4_911_000m - result.IncomeTax - result.LocalIncomeTax, result.Balance.Total);
        Assert.Equal(SettlementBalanceKind.Refund, result.Balance.Kind);
        Assert.Equal(DataKind.Simulated, result.DataKind);
        Assert.Equal(result.Balance.Total, result.Trace.Last().Amount);
        Assert.Equal(Enumerable.Range(1, result.Trace.Count), result.Trace.Select(step => step.Step));
    }

    [Fact]
    public void MissingLocalPrepaidTaxRemainsMissingAlongsideKnownZeroNationalPrepaidTax()
    {
        var result = new FinalTaxCalculator().Calculate(Input(55_000_000m) with
        {
            Employments = [Job(55_000_000m, 0m, 0m, null)],
        });
        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Equal(0m, result.Balance.PrepaidIncomeTax);
        Assert.True(result.Balance.IncomeTaxBalance < 0m);
        Assert.Null(result.Balance.LocalIncomeTaxBalance);
        Assert.Equal(SettlementBalanceKind.Incomplete, result.Balance.Kind);
    }

    [Fact]
    public void UnknownSpecialClaimMakesAutomaticSelectionIncomplete()
    {
        var result = new FinalTaxCalculator().Calculate(Input(55_000_000m, TaxCreditDetails.None with { Medical = null })
            with { Choice = SettlementDeductionChoice.Automatic });
        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Null(result.Selected);
        Assert.Null(result.Balance.Total);
        Assert.Contains(result.Options, option => option.Choice == SettlementDeductionChoice.Standard && option.IncomeTax.HasValue);
        Assert.Contains(result.Options, option => option.Choice == SettlementDeductionChoice.Itemized && !option.IncomeTax.HasValue);
    }

    [Fact]
    public void RejectsDuplicateWorkplacesAndNegativePrepaidTaxes()
    {
        var job = Job(40_000_000m);
        var calculator = new FinalTaxCalculator();
        Assert.Equal(TaxCalculationStatus.Invalid, calculator.Calculate(Input(0m) with { Employments = [job, job] }).Status);
        Assert.Equal(TaxCalculationStatus.Invalid, calculator.Calculate(Input(0m) with
        {
            Employments = [job with { PrepaidIncomeTax = -1m }],
        }).Status);
    }

    [Fact]
    public void PensionSharesNineMillionLimitAndKeepsIsaExpansionSeparate()
    {
        var calculator = new PensionTaxCreditCalculator();
        var input = new PensionCreditInput(7_000_000m, 7_000_000m, 35_000_000m)
        {
            IsaTransferredWithin60Days = true, IsTransferSplitAcrossYears = false, IsaTransferredToPensionSavings = false,
        };
        var items = calculator.Calculate(55_000_000m, input, Rules["pension"]);
        Assert.Equal(new[] { 6_000_000m, 3_000_000m, 3_000_000m }, items.Select(item => item.EligibleAmount!.Value));
        Assert.Equal(1_800_000m, items.Sum(item => item.ComputedAmount));
        Assert.Equal(1_440_000m, calculator.Calculate(55_000_001m, input, Rules["pension"]).Sum(item => item.ComputedAmount));
        Assert.Equal(1_000_000m, calculator.Calculate(55_000_000m,
            input with { IsTransferSplitAcrossYears = true, PreviousYearIsaLimitUsed = 2_000_000m }, Rules["pension"])[2].EligibleAmount);
    }

    [Theory]
    [InlineData(55_000_000, 45_000_000, 1_700_000)]
    [InlineData(55_000_001, 45_000_000, 1_500_000)]
    [InlineData(55_000_000, 45_000_001, 1_500_000)]
    [InlineData(80_000_000, 70_000_000, 1_500_000)]
    [InlineData(80_000_001, 70_000_000, 0)]
    [InlineData(80_000_000, 70_000_001, 0)]
    public void RentIncomeAndExpenseLimitBoundaries(int gross, int income, int expected)
    {
        var item = new RentTaxCreditCalculator().Calculate(gross, income, Rent(12_000_000m), Rules["rent"]);
        Assert.Equal((decimal)expected, item.ComputedAmount);
    }

    [Theory]
    [InlineData("rent", true)]
    [InlineData("rent", false)]
    [InlineData(" Ｒｅｎｔ ", false)]
    public void PreventsDoubleClaimForRentCashReceiptsAndUsesSpouseSharedLimit(string receipt, bool declaredIncluded)
    {
        var rent = Rent(9_000_000m) with { UsesSeparateResidenceSpouseRule = true, RelatedSpouseLimitUsed = 4_000_000m };
        var calculator = new RentTaxCreditCalculator();
        Assert.Equal(1_020_000m, calculator.Calculate(50_000_000m, 36_000_000m, rent, Rules["rent"]).ComputedAmount);
        Assert.Null(calculator.Calculate(50_000_000m, 36_000_000m, rent with { IncludedInCardDeduction = true }, Rules["rent"]).ComputedAmount);
        var purchase = new CardPurchaseInput("rent", June, 9_000_000m, CardPaymentMethod.CashReceipt,
            CardSpendingCategory.General, CardPurchaseKind.OrdinaryEligible) { IsInEmploymentPeriod = true };
        var result = new FinalTaxCalculator().Calculate(Input(50_000_000m, TaxCreditDetails.None with
        {
            Rent = rent with { IncludedInCardDeduction = declaredIncluded, CardReceiptIds = [receipt] },
        }) with { IncomeDeductions = Deductions() with { CardPurchases = [purchase] } });
        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Empty(result.Selected!.Income!.Card.SpendingDecisions);
        Assert.Equal(1_020_000m, result.Selected.Items.Single(item => item.Code == "rent").ComputedAmount);
    }

    [Fact]
    public void UnmatchedRentReceiptCannotProduceAConfirmedSettlement()
    {
        var input = Input(50_000_000m, TaxCreditDetails.None with
        {
            Rent = Rent(9_000_000m) with { CardReceiptIds = ["missing"] },
        });

        var result = new FinalTaxCalculator().Calculate(input);

        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Equal(EligibilityStatus.Unknown, result.Selected!.Items.Single(item => item.Code == "rent").Eligibility);
        Assert.Null(result.Balance.Total);
    }

    [Fact]
    public void MedicalFloorUsesExpenseCategoriesInOrderAfterReimbursement()
    {
        var job = Job(50_000_000m);
        var items = new MedicalTaxCreditCalculator().Calculate(Year, 50_000_000m,
        [
            Medical("ordinary", MedicalCreditKind.Ordinary, 950_000m, 350_000m),
            Medical("self", MedicalCreditKind.Uncapped, 550_000m, 50_000m),
            Medical("premature", MedicalCreditKind.PrematureOrCongenital, 1_000_000m),
            Medical("fertility", MedicalCreditKind.Infertility, 800_000m),
        ], [job], Rules["medical"]);
        Assert.Equal(new[] { 0m, 0m, 120_000m, 240_000m }, items.Select(item => item.ComputedAmount!.Value));
    }

    [Fact]
    public void SpecialExpensesExcludeGapsBetweenJobsAndPreventDuplicateReceipts()
    {
        var eligible = new InsuranceCreditInput("covered", 1_100_000m, false, EligibilityStatus.Eligible, new(Year, 7, 2));
        var gap = eligible with { ReceiptId = "gap", IsDisabilityOnly = true, PaidOn = June };
        var old = Job(15_000_000m) with { EndedOn = new(Year, 5, 31) };
        var current = Job(20_000_000m) with { StartedOn = new(Year, 7, 1) };
        var calculator = new InsuranceTaxCreditCalculator();
        Assert.Equal(120_000m, calculator.Calculate(Year, [eligible, gap], [old, current], Rules["insurance"]).Sum(item => item.ComputedAmount));
        Assert.Equal(EligibilityStatus.Unknown, Assert.Single(calculator.Calculate(Year, [eligible, eligible with { ReceiptId = " ＣＯＶＥＲＥＤ " }], [old, current],
            Rules["insurance"])).Eligibility);
    }

    [Fact]
    public void UnrepresentableWithholdingTotalsReturnAnInvalidResult()
    {
        var input = Input(50_000_000m) with
        {
            Employments = [Job(25_000_000m, prepaid: decimal.MaxValue), Job(25_000_000m, prepaid: 1m)],
        };

        var result = new FinalTaxCalculator().Calculate(input);

        Assert.Equal(TaxCalculationStatus.Invalid, result.Status);
        Assert.Null(result.Balance.Total);
        Assert.Contains(result.Warnings, warning => warning.Contains("금액 범위", StringComparison.Ordinal));
    }

    [Fact]
    public void SmeReductionPrecedesAndScalesOrdinaryEmploymentCredit()
    {
        var job = Job(50_000_000m);
        var credits = TaxCreditDetails.None with
        {
            SmeReductions = [new(job.EmploymentId, SmeReductionKind.Youth, 50_000_000m, EligibilityStatus.Eligible,
                First, new DateOnly(Year, 12, 31))],
            Marriage = new(true) { RegisteredOn = June, AlreadyClaimed = false },
        };
        var result = new FinalTaxCalculator().Calculate(Input(0m, credits) with { Employments = [job] });
        Assert.Equal(2_000_000m, result.TaxReduction);
        var employment = result.Selected!.Items.Single(item => item.Code == "employment");
        var original = new EmploymentTaxCreditCalculator().Calculate(50_000_000m, result.CalculatedIncomeTax!.Value, 0m, Rules["employment"]);
        Assert.Equal(original.ComputedAmount * ((result.CalculatedIncomeTax - 2_000_000m) / result.CalculatedIncomeTax), employment.ComputedAmount);
        Assert.True(result.Trace.First(step => step.Code == "sme").Step < result.Trace.First(step => step.Code == "employment").Step);
        Assert.Equal(500_000m, result.Selected.Items.Single(item => item.Code == "marriage").AppliedAmount);
    }

    [Fact]
    public void ChildCreditUsesBasicDeductionAndExcludesThe2017TransitionCohort()
    {
        var older = Person(2016);
        var excludedCohort = Person(2017);
        var birth = Person(2026);
        var alreadyClaimed = Person(2014) with { ClaimedBySomeoneElse = true };
        var result = new FinalTaxCalculator().Calculate(Input(55_000_000m, TaxCreditDetails.None with
        {
            Children = [new(birth.PersonId, true) { BirthOrAdoptionOn = First, BirthOrAdoptionOrder = 2 }],
        }) with { IncomeDeductions = Deductions() with { Personal = Personal([older, excludedCohort, birth, alreadyClaimed]) } });
        Assert.Equal(250_000m, result.Selected!.Items.Single(item => item.Code == "child").ComputedAmount);
        Assert.Equal(500_000m, result.Selected.Items.Single(item => item.Code == "birthAdoption").ComputedAmount);
    }

    [Fact]
    public void DonationRetainsUnclaimedPrincipalByOriginAndDiscardsExpiredBalances()
    {
        var result = new DonationTaxCreditCalculator().Calculate(Year, 10_000_000m, 450_000m,
        [
            Donation("old", DonationCreditKind.General, 2021, 1_000_000m),
            Donation("current", DonationCreditKind.General, Year, 4_000_000m),
            Donation("expired", DonationCreditKind.General, 2015, 2_000_000m),
            Donation("political", DonationCreditKind.Political, Year, 110_000m),
        ], true, Rules["donation"]);
        Assert.Equal(450_000m, result.Items.Sum(item => item.AppliedAmount));
        Assert.Equal(200_000m, result.Items.Where(item => item.Code == "donationGeneral").FirstOrDefault(item => item.Eligibility == EligibilityStatus.Eligible)?.AppliedAmount);
        var carry = Assert.Single(result.Carryforwards);
        Assert.Equal("current", carry.RecordId);
        Assert.Equal(Year + 10, carry.LastClaimYear);
        Assert.Equal(2_949_393m, carry.RemainingPrincipal);
    }

    [Fact]
    public void EligibleDonationAtTheIncomeCapCarriesUnusedPrincipalEvenWithoutTaxCapacity()
    {
        var result = new DonationTaxCreditCalculator().Calculate(Year, 10_000_000m, 0m,
            [Donation("general", DonationCreditKind.General, Year, 4_000_000m)], true, Rules["donation"]);
        var item = Assert.Single(result.Items);
        Assert.Equal(3_000_000m, item.EligibleAmount);
        Assert.Equal(450_000m, item.ComputedAmount);
        Assert.Equal(0m, item.AppliedAmount);
        Assert.Equal(4_000_000m, Assert.Single(result.Carryforwards).RemainingPrincipal);
    }

    [Fact]
    public void MissingOrPendingRuleAndCorruptJsonDoNotProduceFinalTax()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "TaxRules", "2026.credits.json"));
        var loader = new TaxCreditRuleProvider();
        Assert.Throws<TaxRuleValidationException>(() => loader.Parse(json.Replace("\"rate\": 0.1", "\"rate\": 1.1"), Year));
        Assert.Throws<TaxRuleValidationException>(() => loader.Parse(json.Replace("\"taxYear\": 2026", "\"taxYear\": 2026, \"taxYear\": 2025"), Year));
        Assert.Throws<TaxRuleValidationException>(() => loader.Parse("{", Year));
        var policies = new Dictionary<string, TaxCreditPolicy>(Rules.Policies)
        {
            ["local"] = Rules["local"] with { Status = TaxRuleStatus.Pending },
        };
        var calculator = new FinalTaxCalculator();
        var result = calculator.Calculate(Input(55_000_000m), new TaxRuleProvider().LoadBundled(Year),
            new IncomeDeductionRuleProvider().LoadBundled(Year), Rules with { Policies = policies });
        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Null(result.LocalIncomeTax);
        Assert.Null(result.Balance.Total);
        Assert.Equal(TaxCalculationStatus.Incomplete, calculator.Calculate(Input(55_000_000m) with { TaxYear = 2025 }).Status);
    }

    [Fact]
    public void EducationUsesStudentLimitsAndThePrimaryArtsAgeOrGradeRule()
    {
        var entries = new EducationCreditInput[]
        {
            new("school", "one", EducationCreditKind.PreschoolOrSchool, 2_500_000m, EligibilityStatus.Eligible, June),
            new("arts", "one", EducationCreditKind.PrimaryArtsOrSports, 1_000_000m, EligibilityStatus.Eligible, June)
            {
                StudentBirthDate = new(2017, 1, 1), GradeAtYearEnd = 2,
            },
            new("university", "two", EducationCreditKind.University, 10_000_000m, EligibilityStatus.Eligible, June),
            new("self", "self", EducationCreditKind.Self, 10_000_000m, EligibilityStatus.Eligible, June),
        };
        var result = new EducationTaxCreditCalculator().Calculate(Year, entries, [Job(55_000_000m)], Rules["education"]);
        Assert.Equal(3_300_000m, Assert.Single(result).ComputedAmount);
    }

    [Fact]
    public void MarriageCreditIsLimitedToTheRegistrationYearAndOneLifetimeClaim()
    {
        var calculator = new MarriageTaxCreditCalculator();
        var marriage = new MarriageCreditInput(true) { RegisteredOn = new(Year, 12, 31), AlreadyClaimed = false };
        Assert.Equal(500_000m, calculator.Calculate(Year, marriage, Rules["marriage"]).ComputedAmount);
        Assert.Equal(0m, calculator.Calculate(Year + 1, marriage, Rules["marriage"]).ComputedAmount);
        Assert.Equal(0m, calculator.Calculate(Year, marriage with { AlreadyClaimed = true }, Rules["marriage"]).ComputedAmount);
        Assert.Null(calculator.Calculate(Year, marriage with { AlreadyClaimed = null }, Rules["marriage"]).ComputedAmount);
    }

    [Fact]
    public void MedicalPatientAndBirthLimitsAreAppliedBeforeTheGeneralBucketLimit()
    {
        var calculator = new MedicalTaxCreditCalculator();
        var glasses = Medical("glasses-1", MedicalCreditKind.Glasses, 600_000m) with
        {
            BeneficiaryOrBirthId = "family", HasUncappedBeneficiary = true,
        };
        var care = Medical("care", MedicalCreditKind.PostnatalCenter, 2_500_000m) with { HasUncappedBeneficiary = true };
        var items = calculator.Calculate(Year, 40_000_000m,
        [
            glasses, glasses with { ReceiptId = "glasses-2" }, care,
            Medical("ordinary", MedicalCreditKind.Ordinary, 9_000_000m),
        ], [Job(40_000_000m)], Rules["medical"]);

        Assert.Equal(1_050_000m, items[0].ComputedAmount);
        Assert.Equal(375_000m, items[1].ComputedAmount);
    }

    [Fact]
    public void VerifiedAgreementReductionUsesEmploymentIncomeRatio()
    {
        var job = Job(50_000_000m);
        var shares = new OtherWageReductionInput(OtherWageReductionKind.GovernmentAgreement, 10_000_000m, EligibilityStatus.Eligible);
        var result = new TaxReductionCalculator().Calculate(Year, 50_000_000m, 40_000_000m, 4_000_000m,
            [job], [], [shares], Rules["sme"], Rules["otherReduction"]);
        Assert.Equal(1_000_000m, result.Single(item => item.Code == "otherReduction").ComputedAmount);
    }

    [Fact]
    public void StandardChoiceRetainsPoliticalDonationAndPriorCarryforward()
    {
        var input = Input(50_000_000m, TaxCreditDetails.None with
        {
            Donations =
            [
                Donation("political", DonationCreditKind.Political, Year, 100_000m),
                Donation("old", DonationCreditKind.General, 2022, 100_000m),
            ],
        }) with { Choice = SettlementDeductionChoice.Standard };
        var result = new FinalTaxCalculator().Calculate(input);
        var selected = Assert.IsType<SettlementOption>(result.Selected);
        Assert.Equal(90_909m, selected.Items.Single(item => item.Code == "donationPolitical").AppliedAmount);
        Assert.Equal(0m, selected.Items.Single(item => item.Code == "donationGeneral").AppliedAmount);
        Assert.Equal(100_000m, Assert.Single(selected.DonationCarryforwards).RemainingPrincipal);
    }

    [Fact]
    public void PendingMixedHistoricDonationsDoNotAssignUnverifiedTaxOrCarryforward()
    {
        var result = new DonationTaxCreditCalculator().Calculate(Year, 70_000_000m, 4_000_000m,
        [
            Donation("old", DonationCreditKind.Special, 2021, 8_000_000m),
            Donation("current", DonationCreditKind.Special, Year, 8_000_000m),
        ], true, Rules["donation"]);
        Assert.Equal(EligibilityStatus.Unknown, Assert.Single(result.Items).Eligibility);
        Assert.Empty(result.Carryforwards);
    }

    private static AnnualSettlementInput Input(decimal gross, TaxCreditDetails? credits = null) => new()
    {
        TaxYear = Year, IsResident = true, Employments = [Job(gross)], IncomeDeductions = Deductions(),
        Credits = credits ?? TaxCreditDetails.None, Choice = SettlementDeductionChoice.Itemized,
    };

    private static EmploymentSettlementInput Job(decimal total, decimal exempt = 0m, decimal? prepaid = 0m, decimal? local = 0m) =>
        new(Guid.NewGuid(), new(total, exempt), prepaid, local) { StartedOn = First };

    private static IncomeDeductionDetails Deductions() => new()
    {
        Personal = Personal([]), PublicPension = new(0m, 0m), SocialInsurance = new(0m, 0m, 0m),
        Housing = new() { AmountsRestrictedToEmploymentPeriod = true, SavingsDeposits = 0m, Rental = new(0m), Mortgage = new(0m) },
        CardPurchases = [], Other = [],
    };

    private static PersonalDeductionInput Personal(IReadOnlyList<DependentDeductionInput> dependents) => new()
    {
        TaxpayerBirthDate = new(1985, 1, 1), TaxpayerHasStatutoryDisability = false, IsWoman = false,
        HasLegalSpouse = false, IsHeadOfHousehold = true, Dependents = dependents,
    };

    private static DependentDeductionInput Person(int birthYear, DeductionRelationship relationship = DeductionRelationship.Descendant) =>
        new(Guid.NewGuid(), relationship)
        {
            BirthDate = new(birthYear, 1, 1), AnnualIncomeAmount = 0m, HasOnlyEmploymentIncome = false,
            HasStatutoryDisability = false, MeetsSupportRequirement = true, ClaimedBySomeoneElse = false,
        };

    private static RentCreditInput Rent(decimal amount) => new(amount, EligibilityStatus.Eligible)
    {
        HouseholdRentsWithoutOwningAtYearEnd = true, IsHeadOrQualifiedMember = true,
        TenantAndRegisteredAddressMatch = true, MeetsHomeSizeOrValue = true, IncludedInCardDeduction = false,
        UsesSeparateResidenceSpouseRule = false,
    };

    private static MedicalCreditInput Medical(string id, MedicalCreditKind kind, decimal paid, decimal reimbursed = 0m) =>
        new(id, id, kind, paid, reimbursed, EligibilityStatus.Eligible, June);

    private static DonationCreditInput Donation(string id, DonationCreditKind kind, int year, decimal value) =>
        new(id, kind, year, value, EligibilityStatus.Eligible);
}
