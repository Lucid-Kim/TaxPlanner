using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Rules;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class TaxBracketCalculatorTests
{
    private const decimal BoundaryDistance = 1_000m;

    [Fact]
    public void MatchesOfficial2026DeveloperGuideEmploymentDeductionExample()
    {
        // 2026년 귀속 국세청 개발자 설명회 자료 p.76 근로소득공제 예시.
        // https://nts.go.kr/comm/nttFileDownload.do?fileKey=ff29de40dd9e8092c03b51ae894c8144
        var rule = TaxRuleFixtures.LoadRules().EmploymentIncomeDeduction;

        Assert.Equal(12_250_000m, new EmploymentIncomeDeductionCalculator().Calculate(50_000_000m, rule));
    }

    [Theory]
    [InlineData(5_000_000, 3_500_000, 70, 40)]
    [InlineData(15_000_000, 7_500_000, 40, 15)]
    [InlineData(45_000_000, 12_000_000, 15, 5)]
    [InlineData(100_000_000, 14_750_000, 5, 2)]
    [InlineData(362_500_000, 20_000_000, 2, 0)]
    public void EmploymentIncomeDeductionUsesMarginalRatesAndTheMaximum(
        int boundary, int expectedDeduction, int previousRate, int nextRate)
    {
        var rule = TaxRuleFixtures.LoadRules().EmploymentIncomeDeduction;
        var calculator = new EmploymentIncomeDeductionCalculator();

        Assert.Equal(expectedDeduction - TaxDifference(previousRate),
            calculator.Calculate(boundary - BoundaryDistance, rule));
        Assert.Equal(expectedDeduction, calculator.Calculate(boundary, rule));
        Assert.Equal(expectedDeduction + TaxDifference(nextRate), calculator.Calculate(boundary + BoundaryDistance, rule));
    }

    [Theory]
    [InlineData(14_000_000, 840_000, 6, 15)]
    [InlineData(50_000_000, 6_240_000, 15, 24)]
    [InlineData(88_000_000, 15_360_000, 24, 35)]
    [InlineData(150_000_000, 37_060_000, 35, 38)]
    [InlineData(300_000_000, 94_060_000, 38, 40)]
    [InlineData(500_000_000, 174_060_000, 40, 42)]
    [InlineData(1_000_000_000, 384_060_000, 42, 45)]
    public void ProgressiveTaxUsesEachMarginalRateAtItsBoundary(
        int boundary, int expectedTax, int previousRate, int nextRate)
    {
        var rule = TaxRuleFixtures.LoadRules().ProgressiveTax;
        var calculator = new ProgressiveTaxCalculator();

        Assert.Equal(expectedTax - TaxDifference(previousRate), calculator.Calculate(boundary - BoundaryDistance, rule));
        Assert.Equal(expectedTax, calculator.Calculate(boundary, rule));
        Assert.Equal(expectedTax + TaxDifference(nextRate), calculator.Calculate(boundary + BoundaryDistance, rule));
    }

    [Fact]
    public void AmountTreatmentCanKeepTruncateOrRoundSubWonTax()
    {
        var rule = TaxRuleFixtures.LoadRules().ProgressiveTax;
        var calculator = new ProgressiveTaxCalculator();
        const decimal taxBase = 14_000_010m;

        // 같은 수학 결과에 세 가지 모드를 대입해 규칙 처리 자체를 단위 검증한다.
        Assert.Equal(840_001.5m, calculator.Calculate(taxBase, rule with { AmountTreatment = AmountTreatment.Exact }));
        Assert.Equal(840_001m, calculator.Calculate(taxBase, rule with { AmountTreatment = AmountTreatment.TruncateToWon }));
        Assert.Equal(840_002m, calculator.Calculate(taxBase, rule with { AmountTreatment = AmountTreatment.RoundToWon }));
    }

    private static decimal TaxDifference(int percent) => BoundaryDistance * percent / 100m;
}
