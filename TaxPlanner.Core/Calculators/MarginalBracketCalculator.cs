using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

internal static class MarginalBracketCalculator
{
    public static (decimal Amount, IReadOnlyList<TaxBracketCalculation> Brackets) Calculate(
        decimal input,
        IReadOnlyList<TaxBracket> brackets)
    {
        var trace = new List<TaxBracketCalculation>();
        var lowerBound = 0m;
        var total = 0m;
        foreach (var bracket in brackets)
        {
            if (input <= lowerBound)
            {
                break;
            }

            var slice = Math.Min(input, bracket.UpperBound ?? input) - lowerBound;
            var result = slice * bracket.Rate;
            total += result;
            trace.Add(new TaxBracketCalculation(lowerBound, bracket.UpperBound, slice, bracket.Rate, result));
            if (bracket.UpperBound is not decimal nextLowerBound)
            {
                break;
            }

            lowerBound = nextLowerBound;
        }

        return (total, trace.AsReadOnly());
    }

    public static void RequireVerifiedRule(TaxRule rule, string code)
    {
        if (rule.VerificationStatus != TaxRuleStatus.Verified || rule.Code != code)
        {
            throw new TaxDataException("이 계산 단계에서 검증된 해당 세법 규칙이 필요합니다.");
        }
    }

    public static decimal ApplyAmountTreatment(decimal amount, AmountTreatment treatment) =>
        treatment switch
        {
            AmountTreatment.Exact => amount,
            AmountTreatment.TruncateToWon => decimal.Truncate(amount),
            AmountTreatment.RoundToWon => decimal.Round(amount, 0, MidpointRounding.AwayFromZero),
            _ => throw new TaxDataException("지원하지 않는 금액 처리 방식입니다."),
        };
}
