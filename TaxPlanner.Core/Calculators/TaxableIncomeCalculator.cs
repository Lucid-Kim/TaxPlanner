using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

public sealed class TaxableIncomeCalculator
{
    public decimal CalculateDeductionLimitExcess(decimal coveredDeductions, TaxRule rule)
    {
        MarginalBracketCalculator.RequireVerifiedRule(rule, "incomeDeductionLimit");
        if (coveredDeductions < 0m)
        {
            throw new TaxDataException("종합한도 대상 공제액은 0원 이상이어야 합니다.");
        }

        var limit = rule.Limit ?? throw new TaxDataException("소득공제 종합한도가 필요합니다.");
        return MarginalBracketCalculator.ApplyAmountTreatment(Math.Max(0m, coveredDeductions - limit), rule.AmountTreatment);
    }

    public decimal Calculate(decimal employmentIncomeAmount, decimal deductionTotal, decimal limitExcess, TaxRule rule) =>
        CalculateDetailed(employmentIncomeAmount, deductionTotal, limitExcess, rule).Amount;

    internal (decimal Amount, decimal BeforeTreatment) CalculateDetailed(
        decimal employmentIncomeAmount,
        decimal deductionTotal,
        decimal limitExcess,
        TaxRule rule)
    {
        MarginalBracketCalculator.RequireVerifiedRule(rule, "taxableIncome");
        if (employmentIncomeAmount < 0m || deductionTotal < 0m || limitExcess < 0m || limitExcess > deductionTotal)
        {
            throw new TaxDataException("근로소득금액과 차감할 소득공제액을 확인해 주세요.");
        }

        var beforeTreatment = Math.Max(0m, employmentIncomeAmount - (deductionTotal - limitExcess));
        return (MarginalBracketCalculator.ApplyAmountTreatment(beforeTreatment, rule.AmountTreatment), beforeTreatment);
    }
}
