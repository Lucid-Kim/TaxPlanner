using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Calculators;

internal static class DeductionResultFactory
{
    public static IncomeDeductionResult Eligible(string code, string label, string aggregate, decimal? input,
        decimal? eligible, decimal? rate, decimal? limit, decimal deduction, string reason) =>
        new(code, label, aggregate, EligibilityStatus.Eligible, input, eligible, rate, limit, deduction,
            input - eligible, reason, []);

    public static IncomeDeductionResult Excluded(string code, string label, string aggregate, decimal? input, string reason) =>
        new(code, label, aggregate, EligibilityStatus.Ineligible, input, 0m, null, null, 0m, input, reason, []);

    public static IncomeDeductionResult Unknown(string code, string label, string aggregate, decimal? input,
        string reason, params string[] missing) =>
        new(code, label, aggregate, EligibilityStatus.Unknown, input, null, null, null, null, null, reason,
            Array.AsReadOnly(missing));

    public static IncomeDeductionResult ActualContribution(string code, string label, decimal? paid)
    {
        const string aggregate = IncomeDeductionInput.VerifiedUncappedCode;
        if (paid is null)
        {
            return Unknown(code, label, aggregate, paid, "귀속연도에 납부한 본인 부담금이 필요합니다.", label);
        }

        return paid < 0m
            ? Unknown(code, label, aggregate, paid, "환급·정산 후의 실제 순납부액을 확인해 주세요.", label)
            : Eligible(code, label, aggregate, paid, paid, 1m, null, paid.Value, "귀속연도에 납부한 본인 부담금 전액을 적용했습니다.");
    }

    public static (bool? Eligible, string Reason, string[] Missing) Check(params (bool? Met, string Name)[] tests)
    {
        var failed = tests.Where(test => test.Met is false).Select(test => test.Name).ToArray();
        if (failed.Length != 0)
        {
            return (false, "충족하지 못한 요건 " + string.Join(", ", failed), []);
        }

        var missing = tests.Where(test => test.Met is null).Select(test => test.Name).ToArray();
        return missing.Length != 0
            ? (null, "공제 요건을 확인할 정보가 필요합니다.", missing)
            : (true, "공제 요건을 충족합니다.", []);
    }

    public static IncomeDeductionResult FromDecision(
        string code, string label, string aggregate, (bool? Eligible, string Reason, string[] Missing) decision,
        decimal? input, decimal? rate, decimal? limit, decimal? amount) =>
        decision.Eligible switch
        {
            true => Eligible(code, label, aggregate, input, input, rate, limit, amount!.Value, decision.Reason),
            false => Excluded(code, label, aggregate, input, decision.Reason),
            _ => Unknown(code, label, aggregate, input, decision.Reason, decision.Missing),
        };

    public static void ApplyGroupLimit(List<IncomeDeductionResult> items, IEnumerable<int> indexes, decimal remaining,
        string reason)
    {
        foreach (var index in indexes)
        {
            var item = items[index];
            if (item.DeductionAmount is not decimal proposed || proposed <= 0m)
            {
                continue;
            }

            var allowed = Math.Min(remaining, proposed);
            remaining -= allowed;
            if (allowed < proposed)
            {
                items[index] = item with
                {
                    DeductionAmount = allowed,
                    UnappliedDeductionAmount = proposed - allowed,
                    Reason = reason,
                };
            }
        }
    }
}
