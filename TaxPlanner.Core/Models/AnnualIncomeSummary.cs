using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class AnnualIncomeSummary : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public DataKind DataKind { get; init; }
    public SalaryAmounts Amounts { get; set; } = new();
}
