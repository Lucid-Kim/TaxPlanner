using TaxPlanner.Core.Models;

namespace TaxPlanner.Simple.ViewModels;

public sealed record StatementSection(string Title, string Explanation, IReadOnlyList<DetailLine> Lines, DetailLine Total);

public sealed partial class MainViewModel
{
    private static IReadOnlyList<StatementSection> BuildStatement(AnnualSettlementResult result)
    {
        if (result.Selected is not { Income: { } income } selected) { return []; }
        var earnings = new List<DetailLine>
        {
            new("총급여", Format(result.GrossSalary)),
            new("− 근로소득공제", Format(result.EmploymentIncomeDeduction)),
            new("근로소득금액", Format(result.EmploymentIncomeAmount)),
            new("− 소득공제 적용액", Format(result.TotalIncomeDeduction)),
        };
        foreach (var item in income.Items.Where(item => item.DeductionAmount > 0m))
        {
            earnings.Add(new("    · " + item.Label, Format(item.DeductionAmount)));
        }

        var taxes = new List<DetailLine>();
        foreach (var bracket in income.Tax.CalculationTrace.Where(step => step.Code == "progressiveTax")
            .SelectMany(step => step.Brackets).Where(row => row.AppliedAmount > 0m))
        {
            taxes.Add(new($"{Format(bracket.AppliedAmount)} × {bracket.Rate:0.##%}", Format(bracket.Result)));
        }
        taxes.Add(new("산출세액", Format(result.CalculatedIncomeTax)));
        if (result.TaxReduction > 0m) { taxes.Add(new("− 세액감면", Format(result.TaxReduction))); }
        taxes.Add(new("− 세액공제 적용액", Format(result.TaxCredits)));
        foreach (var item in selected.Items.Where(item => item.AppliedAmount > 0m && item.Code is not ("sme" or "otherReduction")))
        {
            var label = item.Code switch
            {
                "employment" => "근로소득세액공제", "standard" => "표준세액공제",
                "pensionSavings" => "연금저축", "pensionRetirement" => "IRP", "pension" => "연금계좌",
                "insurance" => "보장성보험", "medical" => "의료비", "education" => "교육비", "rent" => "월세",
                "donationGeneral" => "일반기부금", "donationReligious" => "종교단체 기부금",
                "donationSpecial" => "특례기부금", "donationPolitical" => "정치자금기부금",
                _ when item.Code.StartsWith("donation", StringComparison.Ordinal) => "기부금",
                _ => "기타 세액공제",
            };
            taxes.Add(new("    · " + label, Format(item.AppliedAmount)));
        }

        var balance = result.Balance;
        var reason = balance.Total switch
        {
            > 0m => "이미 낸 세금이 최종 세금보다 많아 차액을 돌려받습니다.",
            < 0m => "이미 낸 세금이 최종 세금보다 적어 차액을 더 냅니다.",
            _ => "이미 낸 세금과 최종 세금이 같아 정산할 금액이 없습니다.",
        };
        return
        [
            new("01   세금을 매길 소득", income.LimitSummary.AllowedDeduction > result.TotalIncomeDeduction
                ? "항목별 공제액 중 근로소득금액까지만 뺐습니다."
                : "총급여에서 근로소득공제와 소득공제를 뺍니다.", earnings, new("과세표준", Format(result.TaxBase))),
            new("02   최종 소득세", "구간별 세금을 더한 뒤 실제 적용된 감면과 세액공제를 뺍니다.",
                taxes, new("소득세 결정세액", Format(result.IncomeTax))),
            new("03   이미 낸 세금과 비교", reason,
            [
                new("이미 낸 소득세", Format(balance.PrepaidIncomeTax)),
                new("− 소득세 결정세액", Format(result.IncomeTax)),
                new("소득세 정산", FormatBalance(balance.IncomeTaxBalance)),
                new("이미 낸 지방소득세", Format(balance.PrepaidLocalIncomeTax)),
                new("− 지방소득세 결정세액", Format(result.LocalIncomeTax)),
                new("지방소득세 정산", FormatBalance(balance.LocalIncomeTaxBalance)),
            ], new("예상 정산 합계", FormatBalance(balance.Total))),
        ];
    }
}
