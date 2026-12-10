using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Calculators;

public sealed class PublicPensionDeductionCalculator
{
    public IReadOnlyList<IncomeDeductionResult> Calculate(PublicPensionDeductionInput? input) =>
    [
        DeductionResultFactory.ActualContribution("nationalPension", "국민연금 본인 부담금", input?.NationalPension),
        DeductionResultFactory.ActualContribution("otherPublicPension", "기타 공적연금 본인 부담금", input?.OtherPublicPension),
    ];
}
