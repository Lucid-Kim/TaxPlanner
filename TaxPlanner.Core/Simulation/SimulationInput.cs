using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Simulation;

public enum SimulationChangeKind
{
    CreditCard, DebitCard, CashReceipt, CreditToDebit, TraditionalMarket, PublicTransport,
    PensionSavings, RetirementPension, HousingSavings, Rent, Medical, Donation, Bonus, AnnualBasePay, Dependent,
}

public sealed record SimulationInput(IReadOnlyList<SimulationChange> Changes)
{
    public static SimulationInput Empty { get; } = new([]);
}

public sealed record SimulationChange(Guid Id, SimulationChangeKind Kind)
{
    public decimal? Amount { get; init; }
    public DateOnly? PaidOn { get; init; }
    public EligibilityStatus Eligibility { get; init; }
    public CardPaymentMethod? PaymentMethod { get; init; }
    public string? TransactionKey { get; init; }
    public DonationCreditKind? DonationKind { get; init; }
    public MedicalCreditKind? MedicalKind { get; init; }
    public decimal? Reimbursed { get; init; }
    public string? MedicalReference { get; init; }
    public Guid? MedicalBeneficiaryPersonId { get; init; }
    public bool? HasUncappedBeneficiary { get; init; }
    public Guid? EmploymentId { get; init; }
    public decimal? PrepaidIncomeTax { get; init; }
    public decimal? PrepaidLocalIncomeTax { get; init; }
    public decimal? QualifiedSmeGrossAfter { get; init; }
    public DependentDeductionInput? Dependent { get; init; }
    public bool? IncludeDependent { get; init; }
    public bool? ConfirmSingleClaim { get; init; }
    public ChildCreditInput? ChildEvent { get; init; }
    public ScenarioRent? Rent { get; init; }
}

public sealed record ScenarioRent(decimal? PriorActualPaid, decimal? NewActualPaid)
{
    public bool? ConfirmStatutoryConditions { get; init; }
    public bool? IncludedInCardDeduction { get; init; }
    public bool? UsesSeparateResidenceSpouseRule { get; init; }
    public decimal? SpouseLimitUsed { get; init; }
}
