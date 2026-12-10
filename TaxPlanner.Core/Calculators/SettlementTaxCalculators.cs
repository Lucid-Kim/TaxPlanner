using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Calculators.SettlementCredit;

namespace TaxPlanner.Core.Calculators;

public sealed class TaxReductionCalculator
{
    public IReadOnlyList<TaxCreditResult> Calculate(int year, decimal gross, decimal income, decimal assessed,
        IReadOnlyList<EmploymentSettlementInput> employments, IReadOnlyList<SmeReductionInput>? sme,
        IReadOnlyList<OtherWageReductionInput>? other, TaxCreditPolicy smeRule, TaxCreditPolicy otherRule)
    {
        var smeResult = CalculateSme(year, gross, assessed, employments, sme, smeRule);
        var otherResult = CalculateOther(income, assessed, other, otherRule);
        if (smeResult.ComputedAmount > 0m && otherResult.ComputedAmount > 0m)
        {
            return [smeResult, Unknown("otherReduction", "중소기업 감면소득과 그 밖의 감면소득을 동시에 적용하는 경우의 배분을 확인해 주세요.")];
        }

        return [smeResult, otherResult];
    }

    private static TaxCreditResult CalculateSme(int year, decimal gross, decimal assessed,
        IReadOnlyList<EmploymentSettlementInput> employments, IReadOnlyList<SmeReductionInput>? entries, TaxCreditPolicy rule)
    {
        const string code = "sme";
        if (rule.Status != TaxRuleStatus.Verified || entries is null || gross < 0m || assessed < 0m
            || employments.Select(job => job.EmploymentId).Distinct().Count() != employments.Count)
        {
            return Unknown(code, "중소기업 감면 대상 근무지와 검증된 규칙을 확인해 주세요.");
        }

        var jobs = employments.ToDictionary(job => job.EmploymentId);
        var amount = 0m;
        var qualifiedTotal = 0m;
        var claimed = new HashSet<Guid>();
        var rateLines = new List<CalculationRateLine>();
        foreach (var entry in entries)
        {
            if (entry.Eligibility == EligibilityStatus.Ineligible || entry.QualifiedGrossSalary == 0m)
            {
                continue;
            }

            if (entry.Eligibility != EligibilityStatus.Eligible || !jobs.TryGetValue(entry.EmploymentId, out var job)
                || !claimed.Add(entry.EmploymentId) || !Enum.IsDefined(entry.Kind)
                || entry.QualifiedGrossSalary is not decimal qualified || qualified < 0m
                || qualified > job.Income.TotalIncome - job.Income.TaxExemptIncome
                || gross <= 0m || entry.QualifiedStart is not DateOnly start || entry.QualifiedThrough is not DateOnly through
                || job.StartedOn is null || through < start)
            {
                return Unknown(code, "중복 없는 근무지 ID, 감면요건, 감면기간, 근무기간 및 해당 기간 총급여를 확인해 주세요.");
            }

            var applicableYears = (int)(entry.Kind == SmeReductionKind.Youth ? rule["youthYears"] : rule["otherYears"]);
            if (start.Year > rule["lastEntryYear"] || start.Year > 9998 - applicableYears)
            {
                return Unknown(code, "감면이 적용되는 취업일 범위를 확인해 주세요.");
            }

            var anniversary = start.AddYears(applicableYears);
            var limitDate = new DateOnly(anniversary.Year, anniversary.Month,
                DateTime.DaysInMonth(anniversary.Year, anniversary.Month));
            if (through > limitDate || entry.UsesMilitaryReturnExtension == true)
            {
                return Unknown(code, "일반 감면기간을 초과한 병역 복귀 등 특례는 추가 검증이 필요합니다.");
            }

            var qualifiedFrom = start > job.StartedOn ? start : job.StartedOn.Value;
            var qualifiedThrough = job.EndedOn < through ? job.EndedOn!.Value : through;
            if (qualifiedFrom > qualifiedThrough || qualifiedFrom.Year > year || qualifiedThrough.Year < year)
            {
                return Unknown(code, "입력한 감면대상 총급여가 귀속연도 근무 기간과 겹치지 않습니다.");
            }

            qualifiedTotal += qualified;
            var allocated = assessed * (qualified / gross);
            var rate = entry.Kind == SmeReductionKind.Youth ? rule["youthRate"] : rule["otherRate"];
            var reduction = allocated * rate;
            amount += reduction;
            rateLines.Add(new(allocated, rate, reduction));
        }

        return Known(code, Math.Min(amount, rule["limit"]), "감면대상 총급여 비율, 유형별 감면율과 연간 감면한도를 적용했습니다.",
            qualifiedTotal, limit: rule["limit"]) with { RateLines = rateLines.AsReadOnly() };
    }

    private static TaxCreditResult CalculateOther(decimal income, decimal assessed,
        IReadOnlyList<OtherWageReductionInput>? entries, TaxCreditPolicy rule)
    {
        const string code = "otherReduction";
        if (rule.Status != TaxRuleStatus.Verified || entries is null || income < 0m || assessed < 0m)
        {
            return Unknown(code, "그 밖의 감면 신고 여부와 검증된 규칙을 확인해 주세요.");
        }

        var claimed = entries.Where(entry => entry.Eligibility != EligibilityStatus.Ineligible && entry.QualifiedEmploymentIncome != 0m).ToArray();
        if (claimed.Any(entry => entry.Eligibility != EligibilityStatus.Eligible
            || entry.QualifiedEmploymentIncome is not >= 0m || !Enum.IsDefined(entry.Kind))
            || claimed.Select(entry => entry.Kind).Distinct().Count() != claimed.Length)
        {
            return Unknown(code, "협정/상호주의에 따라 확인된 감면 근로소득금액의 중복 및 자격을 확인해 주세요.");
        }

        var basis = claimed.Sum(entry => entry.QualifiedEmploymentIncome!.Value);
        return basis > income
            ? Unknown(code, "감면 근로소득금액이 근로소득금액을 초과합니다.")
            : Known(code, income == 0m ? 0m : assessed * basis / income,
                "검증한 감면 근로소득금액이 전체 근로소득금액에서 차지하는 비율을 적용했습니다.", basis);
    }
}

public sealed class LocalIncomeTaxCalculator
{
    public decimal? Calculate(decimal? incomeTax, TaxCreditPolicy rule) =>
        rule.Status == TaxRuleStatus.Verified && incomeTax is >= 0m ? Treat(incomeTax.Value * rule["rate"], rule) : null;
}

public sealed class RefundCalculator
{
    public SettlementBalance Calculate(IReadOnlyList<EmploymentSettlementInput>? employments, decimal? incomeTax, decimal? localTax)
    {
        if (employments is null || employments.Any(job => job.EmploymentId == Guid.Empty)
            || employments.Select(job => job.EmploymentId).Distinct().Count() != employments.Count)
        {
            return new(null, null, null, null);
        }

        decimal? national = employments.All(job => job.PrepaidIncomeTax is >= 0m)
            ? employments.Sum(job => job.PrepaidIncomeTax!.Value) : null;
        decimal? local = employments.All(job => job.PrepaidLocalIncomeTax is >= 0m)
            ? employments.Sum(job => job.PrepaidLocalIncomeTax!.Value) : null;
        // 대시보드와 이력에서 표시하는 합계도 decimal 범위에 있어야 한다.
        _ = national + local;
        return new(national, local, national - incomeTax, local - localTax);
    }
}
