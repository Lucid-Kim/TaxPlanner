using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

public sealed class ProgressiveTaxCalculator
{
    public decimal Calculate(decimal taxBase, TaxRule rule) => CalculateDetailed(taxBase, rule).Amount;

    internal (decimal Amount, decimal BeforeTreatment, IReadOnlyList<TaxBracketCalculation> Brackets) CalculateDetailed(
        decimal taxBase,
        TaxRule rule)
    {
        MarginalBracketCalculator.RequireVerifiedRule(rule, "progressiveTax");
        if (taxBase < 0m)
        {
            throw new TaxDataException("과세표준은 0원 이상이어야 합니다.");
        }

        var (beforeTreatment, brackets) = MarginalBracketCalculator.Calculate(taxBase, rule.Brackets);
        var amount = MarginalBracketCalculator.ApplyAmountTreatment(beforeTreatment, rule.AmountTreatment);
        return (amount, beforeTreatment, brackets);
    }
}
