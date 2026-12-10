using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public interface IDeductionExpense : IAnnualRecord
{
    Guid? FamilyMemberId { get; set; }
    DateOnly? PaidOn { get; set; }
    decimal? Amount { get; set; }
    DataKind DataKind { get; set; }
    EligibilityStatus Eligibility { get; set; }
    EvidenceStatus EvidenceStatus { get; set; }
    string? EvidenceKey { get; set; }
}
