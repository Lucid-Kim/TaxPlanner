using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

public sealed class IncomeDeductionLimitCalculator
{
    public IncomeDeductionLimitSummary Calculate(IReadOnlyList<IncomeDeductionResult> deductions, TaxRule rule)
    {
        var total = deductions.Sum(item => item.DeductionAmount.GetValueOrDefault());
        var covered = deductions.Where(item => rule.CoveredDeductionCodes.Contains(item.AggregateCode, StringComparer.Ordinal))
            .Sum(item => item.DeductionAmount.GetValueOrDefault());
        var hasUnknown = deductions.Any(item => item.Eligibility == EligibilityStatus.Unknown
            || (item.DeductionAmount > 0m && item.AggregateCode != IncomeDeductionInput.VerifiedUncappedCode
                && !rule.CoveredDeductionCodes.Contains(item.AggregateCode, StringComparer.Ordinal)));
        if (rule.VerificationStatus != TaxRuleStatus.Verified || hasUnknown)
        {
            return new IncomeDeductionLimitSummary(total, covered, rule.Limit, null, null);
        }

        var excess = new TaxableIncomeCalculator().CalculateDeductionLimitExcess(covered, rule);
        return new IncomeDeductionLimitSummary(total, covered, rule.Limit, excess, total - excess);
    }

    internal static IReadOnlyList<IncomeDeductionInput> ToEngineInputs(IEnumerable<IncomeDeductionResult> deductions) =>
        deductions.Where(item => item.DeductionAmount > 0m)
            .GroupBy(item => item.AggregateCode, StringComparer.Ordinal)
            .Select(group => new IncomeDeductionInput(group.Key, group.Sum(item => item.DeductionAmount!.Value)))
            .ToArray();
}
