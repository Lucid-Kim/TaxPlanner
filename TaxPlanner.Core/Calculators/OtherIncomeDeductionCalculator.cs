using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Calculators.DeductionResultFactory;

namespace TaxPlanner.Core.Calculators;

public sealed class OtherIncomeDeductionCalculator
{
    private const string GrowthFund = "nationalGrowthFund";

    public IReadOnlyList<IncomeDeductionResult> Calculate(decimal? employmentIncome,
        IReadOnlyList<OtherDeductionInput>? input, IncomeDeductionRules rules)
    {
        if (input is null)
        {
            return [Unknown("other", "그 밖의 소득공제", IncomeDeductionInput.VerifiedUncappedCode,
                null, "그 밖의 공제 신청 항목을 확인해 주세요.", "추가 공제 목록")];
        }

        var result = new List<IncomeDeductionResult>();
        foreach (var group in input.GroupBy(item => item.Code, StringComparer.Ordinal))
        {
            var item = group.First();
            if (group.Skip(1).Any())
            {
                result.Add(Unknown("other", "그 밖의 소득공제", IncomeDeductionInput.VerifiedUncappedCode,
                    null, "같은 공제 분류가 중복되었습니다.", "분류별 한도 적용 후 한 건으로 입력"));
                continue;
            }

            result.Add(item.Code == GrowthFund
                ? CalculateGrowthFund(employmentIncome, item, rules)
                : ReadCertifiedAmount(item));
        }

        return result.AsReadOnly();
    }

    private static IncomeDeductionResult CalculateGrowthFund(decimal? employmentIncome, OtherDeductionInput item,
        IncomeDeductionRules rules)
    {
        const string label = "국민참여형 국민성장집합투자증권저축";
        var fund = item.GrowthFund;
        var policy = rules.GrowthFund;
        if (item.Eligibility == EligibilityStatus.Ineligible || item.Amount is 0m)
        {
            return Excluded(GrowthFund, label, GrowthFund, item.Amount, "공제 대상이거나 양수인 투자액이 없습니다.");
        }

        if (fund is null || policy is null)
        {
            return Unknown(GrowthFund, label, GrowthFund, item.Amount, "적용 귀속연도나 투자 요건의 근거를 확인해 주세요.", "가입과 투자 증빙");
        }

        var subscription = fund.SubscriptionDate;
        bool? inPeriod = subscription is DateOnly date
            ? date >= policy.SubscriptionFrom && date <= policy.SubscriptionThrough && date.Year <= rules.TaxYear : null;
        bool? ageAndEmployment = subscription is DateOnly at
            ? PersonalDeductionCalculator.IsAtLeast(fund.DateOfBirth, at, policy.AdultAge)
                | (PersonalDeductionCalculator.IsAtLeast(fund.DateOfBirth, at, policy.MinimumAge) & fund.HadTaxableEmploymentPreviousYear)
            : null;
        var decision = Check((item.Amount is > 0m ? true : null, "해당 연도 양수 투자액"),
            (employmentIncome is decimal income ? income >= 0m : null, "종합소득금액"),
            (inPeriod, "시행 이후 법정 기간 내 가입"),
            (ageAndEmployment, "19세 이상 또는 15세 이상으로 직전 과세기간 과세 근로소득이 있는 가입자"),
            (fund.InvestmentCommitmentYears is int years ? years >= policy.MinimumInvestmentYears : null, "법정 투자 기간"),
            (fund.IsQualifiedAccountAndNewInvestment, "전용계좌와 적격 증권 신규 투자"),
            (fund.HasProofForThisTaxYear, "해당 귀속연도 납입증명서"));
        if (decision.Eligible is not true)
        {
            return FromDecision(GrowthFund, label, GrowthFund, decision, item.Amount, null, null, null);
        }

        var maximum = Math.Min(policy.Limit, employmentIncome!.Value);
        var calculated = MarginalBracketCalculator.Calculate(item.Amount!.Value, policy.Brackets).Amount;
        return Eligible(GrowthFund, label, GrowthFund, item.Amount, item.Amount, null, maximum,
            Math.Min(calculated, maximum), "법정 누진 공제율, 항목 한도 및 종합소득금액 한도를 적용했습니다.");
    }

    private static IncomeDeductionResult ReadCertifiedAmount(OtherDeductionInput item)
    {
        var label = item.Code switch
        {
            "ventureInvestment" => "종합한도 적용 벤처·투자조합 출자",
            "smallBusinessMutualAid" => "소기업·소상공인 공제부금",
            "employeeStockOwnership" => "우리사주조합 출자",
            "longTermCollectiveInvestment" => "장기집합투자증권저축",
            "personalPension" => "구 개인연금저축",
            "youthLongTermInvestment" => "청년형 장기집합투자증권저축",
            "excludedVentureInvestment" => "종합한도 제외 벤처기업 출자",
            "employmentMaintenance" => "고용유지중소기업 근로자",
            _ => null,
        };
        var separatelyCapped = item.Code is "ventureInvestment" or "smallBusinessMutualAid"
            or "employeeStockOwnership" or "longTermCollectiveInvestment";
        var aggregate = separatelyCapped ? item.Code : IncomeDeductionInput.VerifiedUncappedCode;
        if (label is null)
        {
            return Unknown("other", "그 밖의 소득공제", aggregate, item.Amount,
                "적용 가능한 공제 분류와 개별 자격 근거가 필요합니다.", "귀속연도의 법정 공제 코드");
        }

        if (item.Eligibility == EligibilityStatus.Ineligible)
        {
            return Excluded(item.Code, label, aggregate, item.Amount, "개별 자격을 충족하지 못한 공제액입니다.");
        }

        return item.Eligibility == EligibilityStatus.Eligible && item.Amount is decimal amount && amount >= 0m
            ? Eligible(item.Code, label, aggregate, amount, amount, null, null, amount, "자격과 개별 한도를 확인한 공제액을 반영했습니다.")
            : Unknown(item.Code, label, aggregate, item.Amount, "개별 자격과 한도를 확인한 공제액이 필요합니다.", "공제 증빙과 확인 금액");
    }
}
