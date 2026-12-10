using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Validators;
using static TaxPlanner.Core.Calculators.SettlementCredit;

namespace TaxPlanner.Core.Calculators;

internal static class SettlementCredit
{
    internal static TaxCreditResult Unknown(string code, string reason) =>
        new(code, null, null, null, null, EligibilityStatus.Unknown, reason);

    internal static TaxCreditResult Excluded(string code, string reason) =>
        new(code, 0m, null, null, 0m, EligibilityStatus.Ineligible, reason);

    internal static TaxCreditResult Known(string code, decimal amount, string reason,
        decimal? basis = null, decimal? rate = null, decimal? limit = null) =>
        new(code, basis, rate, limit, amount, EligibilityStatus.Eligible, reason);

    internal static TaxCreditResult AtRate(string code, decimal basis, decimal rate, decimal? limit, string reason)
    {
        var allowed = Math.Min(basis, limit ?? basis);
        return Known(code, allowed * rate, reason, allowed, rate, limit);
    }

    internal static decimal Treat(decimal amount, TaxCreditPolicy rule) => rule.AmountTreatment switch
    {
        AmountTreatment.TruncateToWon => decimal.Truncate(amount),
        AmountTreatment.RoundToWon => decimal.Round(amount, 0, MidpointRounding.AwayFromZero),
        _ => amount,
    };

    internal static bool UniqueReceiptIds(IEnumerable<string> ids)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        return ids.Select(EvidenceIdentifier.Normalize).All(id => id.Length > 0 && unique.Add(id));
    }

    internal static bool? InEmployment(DateOnly? paidOn, int year, IReadOnlyList<EmploymentSettlementInput>? employments,
        bool isConfirmedEmploymentPeriodTotal)
    {
        if (isConfirmedEmploymentPeriodTotal && paidOn is null) { return true; }
        if (paidOn is not DateOnly paid || employments is null)
        {
            return null;
        }

        if (paid.Year != year)
        {
            return false;
        }

        if (employments.Any(job => job.StartedOn is DateOnly start && start <= paid
            && (job.EndedOn is null || job.EndedOn >= paid)))
        {
            return true;
        }

        return employments.Any(job => job.StartedOn is null) ? null : false;
    }
}

public sealed class EmploymentTaxCreditCalculator
{
    public TaxCreditResult Calculate(decimal gross, decimal assessedTax, decimal smeReduction, TaxCreditPolicy rule)
    {
        const string code = "employment";
        if (rule.Status != TaxRuleStatus.Verified || gross < 0m || assessedTax < 0m
            || smeReduction < 0m || smeReduction > assessedTax)
        {
            return Unknown(code, "총급여, 산출세액, 감면액 또는 검증된 근로소득세액공제 규칙을 확인해 주세요.");
        }

        var lower = Math.Min(assessedTax, rule["taxCut"]);
        var higher = Math.Max(0m, assessedTax - rule["taxCut"]);
        var rates = new CalculationRateLine[]
        {
            new(lower, rule["lowRate"], lower * rule["lowRate"]),
            new(higher, rule["highRate"], higher * rule["highRate"]),
        };
        var formula = rates[0].Amount + rates[1].Amount;
        var limit = gross <= rule["gross1"] ? rule["cap1"]
            : gross <= rule["gross2"] ? Math.Max(rule["cap2"], rule["cap1"] - (gross - rule["gross1"]) * rule["slope1"])
            : gross <= rule["gross3"] ? Math.Max(rule["cap3"], rule["cap2"] - (gross - rule["gross2"]) * rule["slope2"])
            : Math.Max(rule["cap4"], rule["cap3"] - (gross - rule["gross3"]) * rule["slope2"]);
        var factor = assessedTax == 0m ? 1m : (assessedTax - smeReduction) / assessedTax;
        return Known(code, Math.Min(formula, limit) * factor,
            "산출세액 구간별 공제에 총급여 한도를 적용하고 중소기업 감면 비율을 제외했습니다.",
            assessedTax, factor, limit) with { RateLines = Array.AsReadOnly(rates) };
    }
}

public sealed class ChildTaxCreditCalculator
{
    public IReadOnlyList<TaxCreditResult> Calculate(int year, IReadOnlyList<ChildCreditInput>? claims,
        IReadOnlyList<DependentDeductionInput>? dependents, IReadOnlyList<IncomeDeductionResult> deductions, TaxCreditPolicy rule)
    {
        if (rule.Status != TaxRuleStatus.Verified || claims is null || dependents is null
            || claims.Any(claim => claim.PersonId == Guid.Empty)
            || claims.Select(claim => claim.PersonId).Distinct().Count() != claims.Count)
        {
            return [Unknown("child", "검증된 규칙과 자녀의 중복 없는 인물 ID 및 부양가족 정보를 확인해 주세요.")];
        }

        var qualified = deductions.Where(item => item.Code == "basicFamily" && item.Eligibility == EligibilityStatus.Eligible
            && item.PersonId.HasValue).Select(item => item.PersonId!.Value).ToHashSet();
        var regular = 0;
        foreach (var family in dependents.Where(item => qualified.Contains(item.PersonId)
            && item.Relationship is DeductionRelationship.Descendant or DeductionRelationship.AdoptedChild or DeductionRelationship.FosterChild))
        {
            if (family.BirthDate is not DateOnly born)
            {
                return [Unknown("child", "기본공제 자녀 또는 손자녀의 생년월일을 확인해 주세요.")];
            }

            var ageLimit = born.Year == rule["excludedCohort"] ? rule["regularAge"] : rule["minAge"];
            if (year - born.Year >= ageLimit)
            {
                regular++;
            }
        }

        var birth = 0m;
        var orders = new HashSet<int>();
        foreach (var claim in claims)
        {
            var family = dependents.FirstOrDefault(item => item.PersonId == claim.PersonId);
            if (family is null)
            {
                return [Unknown("child", "자녀 공제의 인물 ID와 기본공제 부양가족이 일치하는지 확인해 주세요.")];
            }

            if (family.Relationship is not (DeductionRelationship.Descendant or DeductionRelationship.AdoptedChild)
                || !qualified.Contains(claim.PersonId))
            {
                continue;
            }

            if (claim.BirthOrAdoptionOn?.Year != year)
            {
                continue;
            }

            if (claim.IsChildOrAdoptee is null || family.BirthDate is null || claim.BirthOrAdoptionOn < family.BirthDate)
            {
                return [Unknown("birthAdoption", "본인의 출산·입양 여부와 일자를 확인해 주세요.")];
            }

            if (claim.IsChildOrAdoptee == false)
            {
                continue;
            }

            if (claim.BirthOrAdoptionOrder is not int order || order <= 0 || !orders.Add(order))
            {
                return [Unknown("birthAdoption", "출산·입양한 자녀의 순서를 중복 없이 확인해 주세요.")];
            }

            birth += order switch { 1 => rule["firstEvent"], 2 => rule["secondEvent"], _ => rule["laterEvent"] };
        }

        var regularAmount = regular switch
        {
            0 => 0m,
            1 => rule["first"],
            _ => rule["secondTotal"] + (regular - 2) * rule["later"],
        };
        return
        [
            Known("child", regularAmount, "기본공제 자녀·손자녀의 연령과 2026년 경과규정을 반영했습니다.", regular),
            Known("birthAdoption", birth, "귀속연도에 출산·입양한 기본공제 자녀의 순서를 반영했습니다.", orders.Count),
        ];
    }
}

public sealed class MarriageTaxCreditCalculator
{
    public TaxCreditResult Calculate(int year, MarriageCreditInput? input, TaxCreditPolicy rule)
    {
        const string code = "marriage";
        if (rule.Status != TaxRuleStatus.Verified || input?.HasRegistration is null)
        {
            return Unknown(code, "검증된 규칙과 혼인신고 여부를 확인해 주세요.");
        }

        if (!input.HasRegistration.Value || year < rule["firstYear"] || year > rule["lastYear"]
            || input.RegisteredOn is DateOnly registration && registration.Year != year || input.AlreadyClaimed == true)
        {
            return Excluded(code, "귀속연도 적용 기간에 처음 청구하는 혼인신고 건이 없습니다.");
        }

        return input.RegisteredOn is null || input.AlreadyClaimed is null
            ? Unknown(code, "혼인신고일과 기존 혼인 세액공제 사용 여부를 확인해 주세요.")
            : Known(code, rule["amount"], "해당 귀속연도 혼인신고에 생애 1회 한도를 적용했습니다.", limit: rule["amount"]);
    }
}

public sealed class PensionTaxCreditCalculator
{
    public IReadOnlyList<TaxCreditResult> Calculate(decimal gross, PensionCreditInput? input, TaxCreditPolicy rule)
    {
        if (rule.Status != TaxRuleStatus.Verified || input?.Savings is not decimal savings
            || input.Retirement is not decimal retirement || input.IsaTransfer is not decimal transfer
            || savings < 0m || retirement < 0m || transfer < 0m)
        {
            return [Unknown("pension", "검증된 규칙과 연금저축·퇴직연금·ISA의 적격 납입액을 확인해 주세요.")];
        }

        var priorUse = input.PreviousYearIsaLimitUsed ?? 0m;
        if (transfer > 0m && (input.IsaTransferredWithin60Days is null || input.IsTransferSplitAcrossYears is null
            || input.IsaTransferredToPensionSavings is null || input.IsTransferSplitAcrossYears.Value && input.PreviousYearIsaLimitUsed is null
            || priorUse < 0m || priorUse > rule["isaLimit"] || !input.IsTransferSplitAcrossYears.Value && priorUse > 0m))
        {
            return [Unknown("pensionIsa", "ISA 만기 전환기한과 입금 계좌, 직전 연도 한도 사용액을 확인해 주세요.")];
        }

        var rate = gross <= rule["grossCut"] ? rule["lowRate"] : rule["highRate"];
        var savingsBase = Math.Min(savings, rule["savingsLimit"]);
        var retirementBase = Math.Min(retirement, rule["combinedLimit"] - savingsBase);
        var isa = input.IsaTransferredWithin60Days == true ? transfer : 0m;
        var expansion = Math.Min(isa * rule["isaRate"], rule["isaLimit"] - priorUse);
        var unusedCombined = rule["combinedLimit"] - savingsBase - retirementBase;
        var unusedAccount = input.IsaTransferredToPensionSavings == true
            ? Math.Min(unusedCombined, rule["savingsLimit"] - savingsBase) : unusedCombined;
        return
        [
            AtRate("pensionSavings", savings, rate, rule["savingsLimit"], "연금저축 납입 한도를 적용했습니다."),
            AtRate("pensionRetirement", retirement, rate, rule["combinedLimit"] - savingsBase, "연금저축 적용액을 뺀 통합한도를 적용했습니다."),
            transfer > 0m && isa == 0m
                ? Excluded("pensionIsa", "적격 ISA 만기 전환기한을 충족하지 않았습니다.")
                : AtRate("pensionIsa", isa, rate, unusedAccount + expansion, "남은 계좌 한도와 ISA 만기 전환 추가한도를 적용했습니다."),
        ];
    }
}
