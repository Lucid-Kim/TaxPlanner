using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.App.Services;

public sealed record AnnualComparison(IReadOnlyList<SettlementDelta> Amounts, SettlementDelta EffectiveRate, string Basis);

public sealed class AnnualComparisonService
{
    public AnnualComparison Compare(SavedSettlement before, SavedSettlement after)
    {
        if (before.Record.UserId != after.Record.UserId)
            throw new TaxDataException("같은 사용자 프로필의 기록만 비교할 수 있습니다.");
        var sameBasis = before.IsFiled == after.IsFiled && before.Basis == after.Basis && before.Record.DataKind == after.Record.DataKind;
        var basis = $"{before.Record.TaxYear}년 귀속 → {after.Record.TaxYear}년 귀속 · "
            + (sameBasis ? "같은 종류의 기록" : "서로 다른 기록 종류 또는 급여 범위를 비교합니다.");
        return Compare(before.Totals, after.Totals, basis);
    }

    public AnnualComparison CompareRules(SavedSettlement original, TaxRulePackage alternative)
    {
        if (original.Input is not { RulePackage: { } prior } input || prior.TaxYear != alternative.TaxYear)
            throw new TaxDataException("당시 입력이 저장된 기록과 같은 귀속연도의 세법 버전을 선택해 주세요.");
        var validator = new TaxRuleValidator();
        validator.Validate(prior);
        validator.Validate(alternative);
        if (prior.Version == alternative.Version)
            throw new TaxDataException("이 귀속연도의 서로 다른 세법 버전이 필요합니다.");
        var engine = new FinalTaxCalculator();
        var after = engine.Calculate(input with { RulePackage = alternative });
        var before = engine.Calculate(input);
        return Compare(ResultTotals.From(before), ResultTotals.From(after), $"같은 입력에서 세법만 변경 · {prior.Version} → {alternative.Version}");
    }

    private static AnnualComparison Compare(ResultTotals before, ResultTotals after, string basis) => new(
        SettlementHistory.Compare(before, after), new SettlementDelta("실효세율", before.EffectiveTaxRate, after.EffectiveTaxRate), basis);
}
