using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

public sealed class EmploymentIncomeDeductionCalculator
{
    public decimal Calculate(decimal grossSalary, TaxRule rule) => CalculateDetailed(grossSalary, rule).Amount;

    internal (decimal Amount, decimal BeforeTreatment, IReadOnlyList<TaxBracketCalculation> Brackets) CalculateDetailed(
        decimal grossSalary,
        TaxRule rule)
    {
        MarginalBracketCalculator.RequireVerifiedRule(rule, "employmentIncomeDeduction");
        if (grossSalary < 0m)
        {
            throw new TaxDataException("총급여액은 0원 이상이어야 합니다.");
        }

        var (amountByBrackets, brackets) = MarginalBracketCalculator.Calculate(grossSalary, rule.Brackets);
        var maximum = Math.Min(grossSalary, rule.Limit
            ?? throw new TaxDataException("근로소득공제 한도가 필요합니다."));
        var beforeTreatment = Math.Min(maximum, amountByBrackets);
        var amount = Math.Min(maximum, MarginalBracketCalculator.ApplyAmountTreatment(beforeTreatment, rule.AmountTreatment));
        return (amount, beforeTreatment, brackets);
    }
}
