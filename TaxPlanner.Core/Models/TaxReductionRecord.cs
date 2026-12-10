using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class TaxReductionRecord : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public string DeductionCode { get; set; } = string.Empty;
    public DataKind DataKind { get; init; }
    public decimal? Amount { get; set; }
    public EligibilityStatus Eligibility { get; set; }
    public EvidenceStatus EvidenceStatus { get; set; }
}
