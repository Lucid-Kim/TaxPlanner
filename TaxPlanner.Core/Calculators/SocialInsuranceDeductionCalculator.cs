using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Calculators;

public sealed class SocialInsuranceDeductionCalculator
{
    public IReadOnlyList<IncomeDeductionResult> Calculate(SocialInsuranceDeductionInput? input) =>
    [
        DeductionResultFactory.ActualContribution("healthInsurance", "건강보험료 본인 부담금", input?.HealthInsurance),
        DeductionResultFactory.ActualContribution("longTermCareInsurance", "장기요양보험료 본인 부담금", input?.LongTermCareInsurance),
        DeductionResultFactory.ActualContribution("employmentInsurance", "고용보험료 본인 부담금", input?.EmploymentInsurance),
    ];
}
