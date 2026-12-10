using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class TaxCalculationResult : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public DataKind DataKind { get; init; }
    public Guid? SimulationScenarioId { get; set; }
    public string? TaxRuleVersion { get; set; }
    public DateTimeOffset CalculatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public decimal? TotalSalary { get; set; }
    public decimal? TaxableIncome { get; set; }
    public decimal? AssessedIncomeTax { get; set; }
    public decimal? DeterminedIncomeTax { get; set; }
    public decimal? DeterminedLocalIncomeTax { get; set; }
    public decimal? WithheldIncomeTax { get; set; }
    public decimal? WithheldLocalIncomeTax { get; set; }
    // 양수는 환급, 음수는 추가 납부 금액을 나타낸다.
    public decimal? SettlementBalance { get; set; }
    public string? CalculationBasisJson { get; set; }
}
