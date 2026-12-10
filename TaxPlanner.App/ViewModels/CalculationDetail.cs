using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.App.ViewModels;

public sealed record CalculationDetail(int Number, string Label, string Formula, string Amount, string Values,
    IReadOnlyList<TaxRuleSource> Sources)
{
    public static IReadOnlyList<CalculationDetail> From(AnnualSettlementResult result)
    {
        var candidate = result.Options.FirstOrDefault();
        var steps = result.Selected is null && candidate is not null
            ? candidate.Trace.Concat(result.Trace).ToArray()
            : result.Trace;
        return steps.Select((step, index) => new CalculationDetail(index + 1, LabelFor(step.Code), FormulaFor(step),
            WorkspaceViewModel.Money(step.Amount), ValuesFor(step), step.Sources)).ToArray();
    }

    private static string LabelFor(string code) => code switch
    {
        "annualIncome" => "연간 근로소득",
        "taxExemptIncome" => "비과세 근로소득",
        "grossSalary" => "총급여",
        "employmentIncomeDeduction" => "근로소득공제",
        "employmentIncomeAmount" => "근로소득금액",
        "incomeDeductionTotal" => "소득공제 합계",
        "deductionLimitExcess" => "소득공제 종합한도 초과액",
        "taxBase" => "과세표준",
        "progressiveTax" => "누진세율 적용",
        "calculatedIncomeTax" => "산출세액",
        "decidedIncomeTax" => "결정소득세",
        "decidedLocalTax" => "결정지방소득세",
        "prepaidIncomeTax" => "기납부 소득세",
        "prepaidLocalIncomeTax" => "기납부 지방소득세",
        "incomeTaxBalance" => "소득세 정산 차액",
        "localIncomeTaxBalance" => "지방소득세 정산 차액",
        "totalBalance" => "최종 환급·납부 차액",
        _ => WorkspaceViewModel.CreditLabel(code),
    };

    private static string FormulaFor(CalculationTraceStep step) => step.Code switch
    {
        "annualIncome" => "Σ 근무지별 연간 근로소득",
        "taxExemptIncome" => "Σ 근무지별 인정 비과세 근로소득",
        "grossSalary" => "연간 근로소득 − 비과세 근로소득",
        "employmentIncomeDeduction" => "구간별 (대상 총급여 × 공제율) 합계에 공제한도 적용",
        "employmentIncomeAmount" => "총급여 − 근로소득공제",
        "incomeDeductionTotal" => "Σ 자격과 개별 한도를 적용한 소득공제",
        "deductionLimitExcess" => "최댓값(0, 종합한도 대상 합계 − 종합한도)",
        "taxBase" => "최댓값(0, 근로소득금액 − 소득공제 합계 + 종합한도 초과액)의 원 미만 절사",
        "progressiveTax" => "Σ (과세표준의 구간 적용액 × 해당 구간 세율)",
        "calculatedIncomeTax" => "구간별 세액 합계에 산출세액 금액 처리 적용",
        "decidedIncomeTax" => "최댓값(0, 산출세액 − 세액감면 − 세액공제)의 원 미만 절사",
        "decidedLocalTax" => "결정소득세 × 특별징수율의 원 미만 절사",
        "prepaidIncomeTax" => "Σ 현·종전근무지 기납부 소득세",
        "prepaidLocalIncomeTax" => "Σ 현·종전근무지 기납부 지방소득세",
        "incomeTaxBalance" => "기납부 소득세 − 결정소득세",
        "localIncomeTaxBalance" => "기납부 지방소득세 − 결정지방소득세",
        "totalBalance" => "소득세 정산 차액 + 지방소득세 정산 차액",
        _ => step.Description,
    };

    private static string ValuesFor(CalculationTraceStep step)
    {
        var lines = step.Inputs.Select(input => $"{InputLabel(input.Key, step.Code)} {InputValue(input.Key, input.Value, step.Code)}").ToList();
        lines.AddRange(step.Brackets.Where(bracket => bracket.AppliedAmount > 0m).Select(bracket =>
            $"{WorkspaceViewModel.Money(bracket.AppliedAmount)} × {bracket.Rate:P2} = {WorkspaceViewModel.Money(bracket.Result)}"));
        lines.AddRange(step.RateLines.Where(line => line.Basis > 0m).Select(line =>
            $"{WorkspaceViewModel.Money(line.Basis)} × {line.Rate:0.##%} = {WorkspaceViewModel.Money(line.Amount)}"));
        if (step.AmountBeforeTreatment is decimal raw && raw != step.Amount)
        {
            lines.Add($"한도·끝수 처리 전 {WorkspaceViewModel.Money(raw)}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string InputLabel(string key, string code) => key switch
    {
        "limit" => "한도",
        "eligibleAmount" when code is "child" or "birthAdoption" => "대상 인원",
        "eligibleAmount" => "산정 대상액",
        "rate" when code == "employment" => "중소기업 감면 조정 비율",
        "rate" => "적용률",
        "coveredDeductions" => "종합한도 대상 합계",
        "assessedTax" => "산출세액",
        "taxReduction" => "세액감면",
        "taxCredits" => "세액공제",
        _ => LabelFor(key),
    };

    private static string InputValue(string key, decimal value, string code) => key switch
    {
        "rate" => value.ToString("0.##%"),
        "eligibleAmount" when code is "child" or "birthAdoption" => $"{value:0}명",
        _ => WorkspaceViewModel.Money(value),
    };
}
