using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Simulation;

public sealed class HouseholdTaxCalculator
{
    private readonly FinalTaxCalculator calculator = new();

    public HouseholdTaxResult Calculate(HouseholdTaxInput input)
    {
        var rules = HouseholdRules.TryLoad(input.TaxYear);
        var taxes = Calculate(input, rules);
        return taxes with { AllocationVerified = DeductionAllocationValidator.ValidateCurrent(input, taxes, rules?.Deductions.Personal).Count == 0 };
    }

    internal HouseholdTaxResult Calculate(HouseholdTaxInput input, HouseholdRules? rules) =>
        new(Calculate(input.Primary, input.TaxYear, rules), Calculate(input.Spouse, input.TaxYear, rules));

    private HouseholdIndividualResult Calculate(HouseholdTaxpayer person, int year, HouseholdRules? rules)
    {
        if (person.InputIssue is not null)
            return new(person.UserId, person.Label, null, false, person.InputIssue);
        if (person.ConfirmedNoIncome && person.Settlement is null)
            return new(person.UserId, person.Label, null, true, "귀속연도 소득과 기납부세액이 없음을 확인했습니다.");
        if (person.Settlement is not { } input || input.TaxYear != year || person.ConfirmedNoIncome)
            return new(person.UserId, person.Label, null, false, "같은 귀속연도의 급여와 기납부세액을 확인해 주세요.");

        var result = rules is null || input.RulePackage is not null ? calculator.Calculate(input)
            : calculator.Calculate(input, rules.Income, rules.Deductions, rules.Credits);
        return new(person.UserId, person.Label, result, false, null);
    }
}

internal sealed record HouseholdRules(TaxYearRules Income, IncomeDeductionRules Deductions, TaxCreditRules Credits)
{
    public static HouseholdRules? TryLoad(int year)
    {
        try
        {
            return new(new TaxRuleProvider().LoadBundled(year), new IncomeDeductionRuleProvider().LoadBundled(year),
                new TaxCreditRuleProvider().LoadBundled(year));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TaxRuleValidationException)
        {
            return null;
        }
    }
}
