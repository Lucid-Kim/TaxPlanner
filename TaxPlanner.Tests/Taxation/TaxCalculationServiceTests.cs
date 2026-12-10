using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class TaxCalculationServiceTests
{
    private const string Uncapped = IncomeDeductionInput.VerifiedUncappedCode;

    private readonly TaxCalculationService calculator = new();

    [Fact]
    public void ExplicitZeroIncomeProducesCompleteZeroResults()
    {
        var result = calculator.Calculate(Input(0m), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(0m, result.AnnualIncome);
        Assert.Equal(0m, result.TaxExemptIncome);
        Assert.Equal(0m, result.GrossSalary);
        Assert.Equal(0m, result.EmploymentIncomeDeduction);
        Assert.Equal(0m, result.EmploymentIncomeAmount);
        Assert.Equal(0m, result.IncomeDeductionTotal);
        Assert.Equal(0m, result.DeductionLimitExcess);
        Assert.Equal(0m, result.TaxBase);
        Assert.Equal(0m, result.CalculatedIncomeTax);
    }

    [Fact]
    public void CombinesEmploymentsBeforeTakingOneEmploymentIncomeDeduction()
    {
        var rules = TaxRuleFixtures.LoadRules();
        var input = new TaxCalculationInput
        {
            TaxYear = TaxRuleFixtures.TaxYear,
            IsResident = true,
            DataKind = DataKind.Estimated,
            Employments = [new(60_000_000m, 2_400_000m), new(15_400_000m, 1_000_000m)],
            IncomeDeductions = [],
        };

        var result = calculator.Calculate(input, rules);

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(DataKind.Estimated, result.DataKind);
        Assert.Equal(rules.Version, result.AppliedTaxRuleVersion);
        Assert.Equal(75_400_000m, result.AnnualIncome);
        Assert.Equal(3_400_000m, result.TaxExemptIncome);
        Assert.Equal(72_000_000m, result.GrossSalary);
        Assert.Equal(13_350_000m, result.EmploymentIncomeDeduction);
        Assert.Equal(58_650_000m, result.EmploymentIncomeAmount);
        Assert.Equal(58_650_000m, result.TaxBase);
        Assert.Equal(8_316_000m, result.CalculatedIncomeTax);
        Assert.Equal(
            new[]
            {
                "annualIncome", "taxExemptIncome", "grossSalary", "employmentIncomeDeduction",
                "employmentIncomeAmount", "incomeDeductionTotal", "deductionLimitExcess", "taxBase",
                "progressiveTax", "calculatedIncomeTax",
            },
            result.CalculationTrace.Select(step => step.Code));
        Assert.All(result.CalculationTrace, step => Assert.NotEmpty(step.Sources));
        var taxStep = Assert.Single(result.CalculationTrace, step => step.Code == "calculatedIncomeTax");
        Assert.Equal(8_316_000m, taxStep.Amount);
        Assert.Equal(rules.ProgressiveTax.Code, taxStep.RuleCode);
    }

    [Fact]
    public void MatchesOfficial2026DeveloperGuideMultipleEmploymentsExample()
    {
        // 2026년 귀속 국세청 개발자 설명회 자료 p.35 Q-1의 두 근무지 총급여 입력.
        // https://nts.go.kr/comm/nttFileDownload.do?fileKey=ff29de40dd9e8092c03b51ae894c8144
        var input = new TaxCalculationInput
        {
            TaxYear = TaxRuleFixtures.TaxYear,
            IsResident = true,
            Employments = [new(20_000_000m, 0m), new(25_000_000m, 0m)],
        };

        var result = calculator.Calculate(input, TaxRuleFixtures.LoadRules());

        Assert.Equal(45_000_000m, result.GrossSalary);
        // 사례의 공제금액 입력이 없어 감면 설명용으로 제시한 산출세액은 비교에서 제외한다.
        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Null(result.CalculatedIncomeTax);
    }

    [Fact]
    public void MatchesOfficialNationalTaxServiceBasicRateExample()
    {
        // 국세청 2025년 귀속 외국인 안내의 기본세율 사례와 동일한 단계·입력 금액을 검증한다.
        // 2026년 귀속 규칙을 적용하며, 외국인 단일세율과 결정세액은 비교하지 않는다.
        // https://www.nts.go.kr/nts/na/ntt/selectNttInfo.do?mi=&nttSn=1347723
        var result = calculator.Calculate(
            Input(200_000_000m, 5_000_000m, [new IncomeDeductionInput(Uncapped, 7_000_000m)]),
            TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(200_000_000m, result.AnnualIncome);
        Assert.Equal(5_000_000m, result.TaxExemptIncome);
        Assert.Equal(195_000_000m, result.GrossSalary);
        Assert.Equal(16_650_000m, result.EmploymentIncomeDeduction);
        Assert.Equal(178_350_000m, result.EmploymentIncomeAmount);
        Assert.Equal(7_000_000m, result.IncomeDeductionTotal);
        Assert.Equal(0m, result.DeductionLimitExcess);
        Assert.Equal(171_350_000m, result.TaxBase);
        Assert.Equal(45_173_000m, result.CalculatedIncomeTax);
    }

    [Fact]
    public void AddsBackOnlyExcessOfDeductionsSubjectToTheTotalLimit()
    {
        // 입력은 개별 규칙에서 이미 산정한 공제금액이며 지출 원본이 아니다.
        IncomeDeductionInput[] deductions =
        [
            new("housingDebt", 20_000_000m),
            new("cardUse", 5_000_000m),
            new("housingSavings", 2_000_000m),
            new(Uncapped, 3_000_000m),
        ];

        var result = calculator.Calculate(Input(100_000_000m, 0m, deductions), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(85_250_000m, result.EmploymentIncomeAmount);
        Assert.Equal(30_000_000m, result.IncomeDeductionTotal);
        Assert.Equal(2_000_000m, result.DeductionLimitExcess);
        Assert.Equal(57_250_000m, result.TaxBase);
        Assert.Equal(7_980_000m, result.CalculatedIncomeTax);
    }

    [Fact]
    public void DeductionsAboveEmploymentIncomeDoNotProduceANegativeTaxBase()
    {
        var result = calculator.Calculate(
            Input(500_000m, 0m, [new IncomeDeductionInput(Uncapped, 1_500_000m)]),
            TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(150_000m, result.EmploymentIncomeAmount);
        Assert.Equal(1_500_000m, result.IncomeDeductionTotal);
        Assert.Equal(0m, result.TaxBase);
        Assert.Equal(0m, result.CalculatedIncomeTax);
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData(100, null)]
    public void MissingIncomeIsIncompleteInsteadOfZero(int? income, int? taxExempt)
    {
        var result = calculator.Calculate(Input(income, taxExempt), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Null(result.GrossSalary);
        Assert.Null(result.CalculatedIncomeTax);
        Assert.NotEmpty(result.CalculationWarnings);
    }

    [Fact]
    public void MissingDeductionsStillPreserveVerifiedEmploymentIncome()
    {
        var input = new TaxCalculationInput
        {
            TaxYear = TaxRuleFixtures.TaxYear,
            IsResident = true,
            Employments = [new(5_000_000m, 0m)],
        };

        var result = calculator.Calculate(input, TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Equal(1_500_000m, result.EmploymentIncomeAmount);
        Assert.Null(result.IncomeDeductionTotal);
        Assert.Null(result.CalculatedIncomeTax);
    }

    [Theory]
    [InlineData("unclassifiedDeduction", 1_000_000)]
    [InlineData("cardUse", null)]
    public void DoesNotAssumeThatAnUnclassifiedOrMissingDeductionIsZero(string code, int? amount)
    {
        var result = calculator.Calculate(
            Input(5_000_000m, 0m, [new IncomeDeductionInput(code, amount)]), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Equal(1_500_000m, result.EmploymentIncomeAmount);
        Assert.Null(result.CalculatedIncomeTax);
        Assert.NotEmpty(result.CalculationWarnings);
    }

    [Fact]
    public void MissingResidencyDoesNotApplyTheResidentRules()
    {
        var input = new TaxCalculationInput
        {
            TaxYear = TaxRuleFixtures.TaxYear,
            Employments = [new(5_000_000m, 0m)],
            IncomeDeductions = [],
        };

        var result = calculator.Calculate(input, TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Null(result.CalculatedIncomeTax);
        Assert.NotEmpty(result.CalculationWarnings);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(100, -1)]
    [InlineData(100, 101)]
    public void RejectsInvalidIncome(int income, int taxExempt)
    {
        var result = calculator.Calculate(Input(income, taxExempt), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Invalid, result.Status);
        Assert.Null(result.CalculatedIncomeTax);
        Assert.NotEmpty(result.CalculationWarnings);
    }

    [Fact]
    public void RejectsNegativeAndDuplicateDeductions()
    {
        var rules = TaxRuleFixtures.LoadRules();
        var negative = calculator.Calculate(
            Input(5_000_000m, 0m, [new IncomeDeductionInput(Uncapped, -1m)]), rules);
        var duplicate = calculator.Calculate(
            Input(5_000_000m, 0m, [new IncomeDeductionInput("cardUse", 1m), new IncomeDeductionInput("cardUse", 2m)]), rules);

        Assert.Equal(TaxCalculationStatus.Invalid, negative.Status);
        Assert.Equal(TaxCalculationStatus.Invalid, duplicate.Status);
        Assert.Null(negative.CalculatedIncomeTax);
        Assert.Null(duplicate.CalculatedIncomeTax);
    }

    [Fact]
    public void RejectsAReportingYearUsedWithThePreviousYearsRules()
    {
        var input = new TaxCalculationInput
        {
            TaxYear = TaxRuleFixtures.TaxYear + 1,
            IsResident = true,
            Employments = [new(40_000_000m, 0m)],
            IncomeDeductions = [],
        };

        var result = calculator.Calculate(input, TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Invalid, result.Status);
        Assert.Null(result.CalculatedIncomeTax);
    }

    [Theory]
    [InlineData(TaxRuleStatus.Pending, "검증 대기")]
    [InlineData(TaxRuleStatus.Draft, "미확정")]
    [InlineData(TaxRuleStatus.Unsupported, "미지원")]
    public void UnverifiedMandatoryRuleKeepsTheVerifiedTaxBaseAndWarns(TaxRuleStatus status, string statusLabel)
    {
        var rules = TaxRuleFixtures.LoadRules();
        rules = rules with
        {
            ProgressiveTax = rules.ProgressiveTax with
            {
                VerificationStatus = status,
                VerifiedOn = null,
                PendingReason = "테스트용 확인 대기",
                Brackets = [],
                AmountTreatment = AmountTreatment.Exact,
            },
        };

        var result = calculator.Calculate(Input(5_000_000m), rules);

        Assert.Equal(TaxCalculationStatus.Incomplete, result.Status);
        Assert.Equal(1_500_000m, result.TaxBase);
        Assert.Null(result.CalculatedIncomeTax);
        Assert.Contains(result.CalculationWarnings, warning => warning.Contains(statusLabel, StringComparison.Ordinal));
    }

    [Fact]
    public void TaxableIncomeTruncatesTheTaxBaseBelowOneWon()
    {
        var result = calculator.Calculate(Input(5_000_001m), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(1_500_000.6m, result.EmploymentIncomeAmount);
        Assert.Equal(1_500_000m, result.TaxBase);
        Assert.Equal(90_000m, result.CalculatedIncomeTax);
    }

    [Fact]
    public void PendingIntermediateTreatmentDoesNotRoundAnInternalTaxAmount()
    {
        var result = calculator.Calculate(Input(5_000_005m), TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(1_500_003m, result.TaxBase);
        Assert.Equal(90_000.18m, result.CalculatedIncomeTax);
        Assert.Contains(result.CalculationWarnings,
            warning => warning.Contains("intermediateWonTreatment", StringComparison.Ordinal));
    }

    [Fact]
    public void SameInputAndRuleVersionProduceTheSameAmountsAndTrace()
    {
        var input = Input(56_000_000m, 500_000m, [new IncomeDeductionInput("cardUse", 1_060_000m)]);
        var first = calculator.Calculate(input, TaxRuleFixtures.LoadRules());
        var second = calculator.Calculate(input, TaxRuleFixtures.LoadRules());

        Assert.Equal(TaxCalculationStatus.Complete, first.Status);
        Assert.Equal(first.Status, second.Status);
        Assert.Equal(first.AppliedTaxRuleVersion, second.AppliedTaxRuleVersion);
        Assert.Equal(first.CalculatedIncomeTax, second.CalculatedIncomeTax);
        Assert.Equal(first.CalculationWarnings, second.CalculationWarnings);
        Assert.Equal(
            first.CalculationTrace.Select(step => (step.Step, step.Code, step.Amount, step.RuleCode)),
            second.CalculationTrace.Select(step => (step.Step, step.Code, step.Amount, step.RuleCode)));
    }

    private static TaxCalculationInput Input(
        decimal? income,
        decimal? taxExempt = 0m,
        IReadOnlyList<IncomeDeductionInput>? deductions = null) => new()
    {
        TaxYear = TaxRuleFixtures.TaxYear,
        IsResident = true,
        Employments = [new EmploymentIncomeInput(income, taxExempt)],
        IncomeDeductions = deductions ?? [],
    };
}
