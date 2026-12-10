using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class CardExpense : IDeductionExpense
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public Guid? FamilyMemberId { get; set; }
    public DateOnly? PaidOn { get; set; }
    public decimal? Amount { get; set; }
    public DataKind DataKind { get; set; }
    public EligibilityStatus Eligibility { get; set; }
    public EvidenceStatus EvidenceStatus { get; set; }
    public string? EvidenceKey { get; set; }
    public CardPaymentMethod PaymentMethod { get; set; }
    public CardSpendingCategory SpendingCategory { get; set; }
    public CardUserKind UserKind { get; set; }
    public string? MerchantName { get; set; }
}
