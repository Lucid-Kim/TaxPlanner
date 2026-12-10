using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Validators;
using static TaxPlanner.Core.Calculators.DeductionResultFactory;

namespace TaxPlanner.Core.Calculators;

public sealed class CardDeductionCalculator
{
    private const string Code = "cardUse";
    private const string Label = "신용카드 등 사용금액 소득공제";

    public CardDeductionSummary Calculate(decimal? grossSalary, IReadOnlyList<CardPurchaseInput>? purchases,
        IncomeDeductionRules rules, int? qualifyingChildren = null,
        IReadOnlyList<DependentDeductionInput>? dependents = null)
    {
        var policy = rules.Card;
        var decisions = new List<IncomeDeductionResult>();
        var buckets = new decimal[5];
        if (grossSalary is < 0m || qualifyingChildren is < 0)
        {
            return Unavailable(Excluded(Code, Label, Code, null, "총급여 또는 공제대상 자녀 수가 음수입니다."));
        }

        if (purchases is null || grossSalary is null)
        {
            return Unavailable(Unknown(Code, Label, Code, null, "총급여 및 카드 사용 자료가 필요합니다.", "총급여 또는 카드 사용금액"));
        }

        var useCulture = grossSalary <= policy.CultureSalaryLimit;
        var minimum = grossSalary.Value * policy.ThresholdRate;
        var input = 0m;
        var conflictingAmounts = false;
        foreach (var group in purchases.GroupBy(purchase => EvidenceIdentifier.Normalize(purchase.TransactionKey), StringComparer.Ordinal))
        {
            var purchase = group.First();
            if (group.Key.Length == 0 || group.Select(item => item with { TransactionKey = group.Key }).Distinct().Skip(1).Any())
            {
                conflictingAmounts = true;
                decisions.Add(Unknown("cardPurchase", "카드 거래", Code, purchase.Amount,
                    "거래 식별자가 없거나 한 거래의 분류가 서로 다릅니다.", "중복되지 않는 거래 식별자와 하나의 사용처"));
                continue;
            }

            input += purchase.Amount.GetValueOrDefault();
            var decision = Classify(purchase, rules, dependents);
            decisions.Add(decision);
            if (decision.EligibleAmount is not decimal amount || amount == 0m)
            {
                continue;
            }

            var ordinaryBucket = purchase.PaymentMethod == CardPaymentMethod.CreditCard ? 0 : 1;
            if (purchase.QualifiedSportsAmount is decimal sport)
            {
                var special = useCulture && purchase.PaidOn >= policy.SportsFacilityFrom ? sport : 0m;
                buckets[2] += special;
                buckets[ordinaryBucket] += amount - special;
            }
            else
            {
                var bucket = purchase.SpendingCategory switch
                {
                    CardSpendingCategory.TraditionalMarket => 3,
                    CardSpendingCategory.PublicTransport => 4,
                    CardSpendingCategory.CulturalExpense when useCulture => 2,
                    _ => ordinaryBucket,
                };
                buckets[bucket] += amount;
            }
        }

        if (decisions.Any(decision => decision.Eligibility == EligibilityStatus.Unknown))
        {
            return Unavailable(Unknown(Code, Label, Code, conflictingAmounts ? null : input,
                "카드 사용액 중 귀속연도의 자격 또는 분류를 확인할 수 없는 거래가 있습니다.", "거래별 필요 항목"),
                minimum, decisions);
        }

        decimal[] rates = [policy.CreditRate, policy.DebitRate, policy.CultureRate, policy.MarketRate, policy.TransitRate];
        string[] names = ["일반 신용카드", "일반 직불카드·현금영수증", "문화체육", "전통시장", "대중교통"];
        var parts = new List<CardRateBreakdown>(buckets.Length);
        var thresholdReduction = 0m;
        var remaining = minimum;
        for (var index = 0; index < buckets.Length; index++)
        {
            // 일반 신용 → 직불·문화(동일율) → 시장·교통(동일율)의 3단계 법정 차감.
            var used = Math.Min(remaining, buckets[index]);
            thresholdReduction += used * rates[index];
            remaining -= used;
            parts.Add(new CardRateBreakdown(names[index], buckets[index], rates[index], buckets[index] * rates[index]));
        }

        var eligible = buckets.Sum();
        var calculated = Math.Max(0m, parts.Sum(part => part.BeforeThresholdDeduction) - thresholdReduction);
        var basicLimits = useCulture ? policy.LowerSalaryBaseLimits : policy.HigherSalaryBaseLimits;
        var supplementaryLimit = useCulture ? policy.LowerSalaryAdditionalLimit : policy.HigherSalaryAdditionalLimit;
        if (qualifyingChildren is null && basicLimits[0] != basicLimits[^1] && calculated > basicLimits[0])
        {
            return new CardDeductionSummary(
                Unknown(Code, Label, Code, input, "공제한도 산정에 자녀등의 자격 확인이 필요합니다.", "카드 공제한도 대상 자녀등"),
                minimum, null, supplementaryLimit, thresholdReduction, null, parts.AsReadOnly(), decisions.AsReadOnly());
        }

        var basicLimit = basicLimits[Math.Min(qualifyingChildren.GetValueOrDefault(), basicLimits.Count - 1)];
        // §126조의2⑪은 차감 후의 특별 사용분이 아닌 각 호별 공제율을 곱한 금액을 비교한다.
        var specialWeighted = parts.Skip(2).Sum(part => part.BeforeThresholdDeduction);
        var additional = Math.Min(Math.Max(0m, calculated - basicLimit), Math.Min(supplementaryLimit, specialWeighted));
        var deduction = Math.Min(basicLimit, calculated) + additional;
        var knownBase = qualifyingChildren is not null || basicLimits[0] == basicLimits[^1] ? (decimal?)basicLimit : null;
        var reason = eligible <= minimum
            ? "공제대상 사용액이 총급여에 따른 최저사용금액을 초과하지 않았습니다."
            : "사용처와 결제수단별 공제율, 최저사용금액 차감 및 기본·추가 한도를 적용했습니다.";
        var result = Eligible(Code, Label, Code, input, eligible, null, knownBase + supplementaryLimit, deduction, reason);

        return new CardDeductionSummary(result, minimum, knownBase, supplementaryLimit, thresholdReduction,
            additional, parts.AsReadOnly(), decisions.AsReadOnly());
    }

    private static IncomeDeductionResult Classify(CardPurchaseInput purchase, IncomeDeductionRules rules,
        IReadOnlyList<DependentDeductionInput>? dependents)
    {
        const string code = "cardPurchase";
        const string label = "카드 거래";
        if ((purchase.ConfirmedAggregateYear ?? purchase.PaidOn.Year) != rules.TaxYear || purchase.IsInEmploymentPeriod is false)
        {
            return Excluded(code, label, Code, purchase.Amount, "귀속연도 또는 근로 제공 기간 밖의 지출입니다.");
        }

        if (purchase.Amount < 0m)
        {
            return Unknown(code, label, Code, purchase.Amount, "취소·환불을 원 거래와 대사한 순사용액이 필요합니다.", "취소·환불 반영 순사용액");
        }

        if (purchase.Amount is 0m)
        {
            return Eligible(code, label, Code, 0m, 0m, null, null, 0m, "순사용액이 0원입니다.");
        }

        switch (purchase.PurchaseKind)
        {
            case CardPurchaseKind.Unknown:
                return Unknown(code, label, Code, purchase.Amount, "법정 제외 여부를 판단할 지출 구분이 필요합니다.", "지출 종류");
            case CardPurchaseKind.OrdinaryEligible:
            case CardPurchaseKind.Medical:
            case CardPurchaseKind.EligibleEducationOrUniform:
            case CardPurchaseKind.UsedCar:
                break;
            default:
                return Excluded(code, label, Code, purchase.Amount, "카드 등 사용금액 소득공제의 법정 제외 지출입니다.");
        }

        var member = FamilyEligibility(purchase.FamilyMemberId, dependents, rules.Personal, rules.TaxYear);
        var sportsValid = purchase.QualifiedSportsAmount is not decimal sport
            || (purchase.ConfirmedAggregateYear is null && sport >= 0m && sport <= purchase.Amount
                && (purchase.SpendingCategory is CardSpendingCategory.General or CardSpendingCategory.CulturalExpense)
                && purchase.PurchaseKind != CardPurchaseKind.UsedCar);
        var paymentOptionalForAggregate = purchase.ConfirmedAggregateYear is not null
            && purchase.SpendingCategory is CardSpendingCategory.TraditionalMarket or CardSpendingCategory.PublicTransport;
        var paymentKnown = Enum.IsDefined(purchase.PaymentMethod)
            && (purchase.PaymentMethod != CardPaymentMethod.Unknown || paymentOptionalForAggregate);
        var decision = Check((member, "법정 가족 및 다른 거주자 공제 여부"), (purchase.IsInEmploymentPeriod, "근로 제공 기간"),
            (purchase.Amount is null ? null : true, "사용금액"),
            (paymentKnown ? true : null, "결제수단"),
            (purchase.SpendingCategory == CardSpendingCategory.Unknown || !Enum.IsDefined(purchase.SpendingCategory)
                ? null : true, "중복 없는 공제 사용처"),
            (sportsValid ? true : null, "체육시설 이용료 구분 증빙"));
        if (decision.Eligible is not true)
        {
            return FromDecision(code, label, Code, decision, purchase.Amount, null, null, null);
        }

        var eligibleAmount = purchase.Amount!.Value * (purchase.PurchaseKind == CardPurchaseKind.UsedCar ? rules.Card.UsedCarEligibleRate : 1m);
        var reason = purchase.PurchaseKind is CardPurchaseKind.Medical or CardPurchaseKind.EligibleEducationOrUniform
            ? "카드 소득공제 대상으로 유지합니다. 해당 의료비·교육비 세액공제는 별도로 판단합니다."
            : purchase.PurchaseKind == CardPurchaseKind.UsedCar
                ? "중고차 구매액 중 법정 비율에 해당하는 금액만 사용액에 반영합니다."
                : "카드 공제대상 사용액에 포함합니다.";
        return Eligible(code, label, Code, purchase.Amount, eligibleAmount, null, null, 0m, reason) with { DeductionAmount = null };
    }

    private static bool? FamilyEligibility(Guid? id, IReadOnlyList<DependentDeductionInput>? dependents,
        PersonalDeductionRules? rules, int year)
    {
        if (id is null)
        {
            return true;
        }

        var matches = dependents?.Where(person => person.PersonId == id).Distinct().ToArray();
        if (id == Guid.Empty || rules is null || matches?.Length != 1)
        {
            return null;
        }

        var person = matches[0];
        if (person.DiedOn is DateOnly died && died.Year < year)
        {
            return false;
        }

        return person.Relationship switch
        {
            DeductionRelationship.Unknown => null,
            DeductionRelationship.Spouse or DeductionRelationship.Descendant =>
                !person.ClaimedBySomeoneElse & PersonalDeductionCalculator.IncomeEligible(person, rules),
            DeductionRelationship.AdoptedChild =>
                !person.ClaimedBySomeoneElse & PersonalDeductionCalculator.IncomeEligible(person, rules)
                & person.MeetsSupportRequirement & person.MeetsSpecialRelationshipRequirement,
            DeductionRelationship.Ascendant =>
                !person.ClaimedBySomeoneElse & PersonalDeductionCalculator.IncomeEligible(person, rules) & person.MeetsSupportRequirement,
            _ => false,
        };
    }


    private static CardDeductionSummary Unavailable(IncomeDeductionResult result, decimal? minimum = null,
        List<IncomeDeductionResult>? decisions = null) =>
        new(result, minimum, null, null, null, null, [], decisions is null ? [] : decisions.AsReadOnly());
}
