using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Simulation;

public sealed class DeductionOpportunityAnalyzer
{
    public static IReadOnlyList<TaxRuleSource> RetirementSources { get; } = Array.AsReadOnly(new TaxRuleSource[]
    {
        new() { Provision = "개인형퇴직연금 중도인출 요건", Url = "https://www.law.go.kr/lsLinkCommonInfo.do?lsJoLnkSeq=1032589681" },
        new() { Provision = "국세청 연금계좌의 연금 외 수령", Url = "https://www.nts.go.kr/nts/cm/cntnts/cntntsView.do?cntntsId=7885&mi=6449" },
    });

    public IReadOnlyList<DeductionOpportunity> Analyze(AnnualSettlementInput input, AnnualSettlementResult result)
    {
        var selected = result.Selected;
        var itemized = result.Options.FirstOrDefault(option => option.Choice == SettlementDeductionChoice.Itemized) ?? selected;
        var baseDeductions = (selected ?? itemized)?.Income;
        var card = baseDeductions?.Card;
        var housing = baseDeductions?.Items.FirstOrDefault(item => item.Code == "housingSavings");
        var pensions = input.Credits?.Pension;
        var needsDecision = selected is null;
        return
        [
            CardOpportunity(),
            Credit("연금저축", pensions?.Savings, "연금 납입액", ["pensionSavings"], true, false, RetirementSources),
            Credit("IRP", pensions?.Retirement, "연금저축 반영 후 합산 납입액", ["pensionRetirement"], true, false, RetirementSources),
            Income("주택청약", housing, input.IncomeDeductions?.Housing?.SavingsDeposits, housing?.MaximumDeduction,
                "월세와 별개인 주택임차차입금 공제 후의 청약 공제액 한도입니다."),
            Credit("월세", input.Credits?.Rent?.EligiblePaid, "세대 합산 적격 월세액", ["rent"], true, true),
            Credit("보장성보험", SumKnown(input.Credits?.Insurance?.Select(item => item.Paid)), "보험 유형별 한도",
                ["insurance", "insuranceDisability"], false, true),
            Credit("의료비", SumKnown(input.Credits?.Medical?.Select(item => item.Paid)), "보전액·최저 지출·유형별 한도",
                ["medical", "medicalUncapped", "medicalPremature", "medicalInfertility"], false, true),
            Credit("교육비", SumKnown(input.Credits?.Education?.Select(item => item.NetPaid)), "학생별 한도", ["education"], false, true),
            Credit("기부금", SumKnown(input.Credits?.Donations?.Select(item => item.Principal)), "유형·소득·이월별 한도",
                (itemized?.Items ?? []).Concat(selected?.Items ?? []).Where(item => item.Code.StartsWith("donation", StringComparison.Ordinal))
                    .Select(item => item.Code).Distinct().ToArray(), false, true),
        ];

        DeductionOpportunity CardOpportunity()
        {
            var reason = "기본한도와 특별사용처 추가한도를 각각 적용합니다. 추가 사용의 공제 효과는 전체 계산으로 비교합니다.";
            if (!needsDecision && card is { BasicDeductionLimit: { } basic, AdditionalDeductionLimit: { } additional,
                AdditionalDeduction: { } usedAdditional, Result.DeductionAmount: { } used })
            {
                var usedBasic = used - usedAdditional;
                reason += $" 공제액 잔여 기본 {Math.Max(0m, basic - usedBasic):N0}원 · 추가 {Math.Max(0m, additional - usedAdditional):N0}원.";
            }

            return Income("카드", card?.Result, SumKnown(input.IncomeDeductions?.CardPurchases?.Select(purchase => purchase.Amount)), null, reason);
        }

        DeductionOpportunity Income(string label, IncomeDeductionResult? item, decimal? entered, decimal? effectiveLimit, string explanation)
        {
            var status = item?.Eligibility ?? EligibilityStatus.Unknown;
            var deduction = needsDecision ? null : item?.DeductionAmount;
            var progress = status == EligibilityStatus.Eligible && !needsDecision && effectiveLimit.HasValue
                ? Measure(effectiveLimit, deduction, item?.EligibleAmount * item?.Rate > effectiveLimit)
                : (Remaining: (decimal?)null, State: effectiveLimit is null && status == EligibilityStatus.Eligible
                    ? DeductionLimitState.ItemSpecific : DeductionLimitState.Unknown);
            return new(label, status, entered, deduction, needsDecision ? null : effectiveLimit, progress.Remaining, "공제액",
                progress.State, Describe(status, $"{item?.Reason} {explanation}", result), baseDeductions?.Sources ?? []);
        }

        DeductionOpportunity Credit(string label, decimal? amount, string unit, IReadOnlyList<string> codes,
            bool simple, bool mayBeExcludedByStandard, IReadOnlyList<TaxRuleSource>? additionalSources = null)
        {
            var comparable = (itemized?.Items ?? []).Where(item => codes.Contains(item.Code)).ToArray();
            var applied = selected?.Items.Where(item => codes.Contains(item.Code)).ToArray();
            var credits = applied is { Length: > 0 } ? applied : comparable;
            var status = credits.Length == 0 || credits.Any(item => item.Eligibility == EligibilityStatus.Unknown)
                ? EligibilityStatus.Unknown : credits.Any(item => item.Eligibility == EligibilityStatus.Eligible)
                    ? EligibilityStatus.Eligible : EligibilityStatus.Ineligible;
            var limit = simple && credits.Length == 1 && status == EligibilityStatus.Eligible ? credits[0].Limit : null;
            var used = simple && credits.Length == 1 ? credits[0].EligibleAmount : null;
            var progress = status != EligibilityStatus.Eligible || needsDecision
                ? (Remaining: (decimal?)null, State: DeductionLimitState.Unknown)
                : simple ? Measure(limit, used, amount > limit) : (Remaining: (decimal?)null, State: DeductionLimitState.ItemSpecific);
            var reason = credits.Length > 0 ? string.Join(" ", credits.Select(item => item.Reason).Distinct())
                : amount is null ? "기준 자료 확인이 필요합니다." : "공제 대상과 적용 조건을 확인해 주세요.";
            var sources = (itemized?.Trace ?? []).Concat(selected?.Trace ?? [])
                .Where(step => codes.Contains(step.Code)).SelectMany(step => step.Sources)
                .Concat(additionalSources ?? []).Distinct().ToArray();
            if (mayBeExcludedByStandard && selected?.Choice == SettlementDeductionChoice.Standard && applied is { Length: 0 })
            {
                return new(label, status, amount, 0m, limit, null, unit, DeductionLimitState.Unknown,
                    Describe(status, $"표준세액공제 경로에서 적용하지 않습니다. {reason}", result), sources);
            }

            return new(label, status, amount, SumKnown(applied?.Select(item => item.AppliedAmount)), needsDecision ? null : limit,
                progress.Remaining, unit, progress.State, Describe(status, reason, result), sources);
        }
    }

    private static string Describe(EligibilityStatus status, string explanation, AnnualSettlementResult result) =>
        status == EligibilityStatus.Eligible && result.IncomeTax == 0m
            ? $"{explanation.Trim()} 현재 소득세 결정세액은 0원입니다."
            : explanation.Trim();

    private static (decimal? Remaining, DeductionLimitState State) Measure(decimal? limit, decimal? used, bool exceeded)
    {
        if (limit is not >= 0m || used is not >= 0m) { return (null, DeductionLimitState.Unknown); }
        var remainder = Math.Max(0m, limit.Value - used.Value);
        return (remainder, exceeded ? DeductionLimitState.Exceeded
            : remainder == 0m ? DeductionLimitState.Reached : DeductionLimitState.Available);
    }

    private static decimal? SumKnown(IEnumerable<decimal?>? source) =>
        source is null ? null : source.Aggregate((decimal?)0m, (sum, value) => sum + value);
}
