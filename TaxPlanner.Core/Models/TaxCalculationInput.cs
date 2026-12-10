using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

/// <summary>거주자의 일반 근로소득만 있는 귀속연도에 대한 계산 입력이다.</summary>
public sealed record TaxCalculationInput
{
    public required int TaxYear { get; init; }
    public bool? IsResident { get; init; }
    public DataKind DataKind { get; init; } = DataKind.Actual;
    public IReadOnlyList<EmploymentIncomeInput>? Employments { get; init; }
    public IReadOnlyList<IncomeDeductionInput>? IncomeDeductions { get; init; }
}

/// <param name="TotalIncome">근무지에서 받은 연간 근로소득으로, 비과세 금액을 포함한다.</param>
/// <param name="TaxExemptIncome">연간 근로소득에 포함된 확정 비과세 금액이다.</param>
public sealed record EmploymentIncomeInput(decimal? TotalIncome, decimal? TaxExemptIncome);

/// <param name="Code">종합한도 분류 코드이며, 한도 밖 합계는 VerifiedUncappedCode를 사용한다.</param>
/// <param name="Amount">항목별 자격과 개별 한도를 확인한 후의 공제액이다.</param>
public sealed record IncomeDeductionInput(string Code, decimal? Amount)
{
    public const string VerifiedUncappedCode = "verifiedUncapped";
}
