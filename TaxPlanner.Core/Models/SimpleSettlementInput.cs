namespace TaxPlanner.Core.Models;

public enum SimpleAmount
{
    GrossSalary, IncomeTaxPaid, LocalIncomeTaxPaid,
    NationalPension, OtherPublicPension, HealthInsurance, LongTermCareInsurance, EmploymentInsurance,
    CreditCard, DebitCard, CashReceipt, Market, Transit, CultureCredit, CultureOther,
    PensionSavings, RetirementPension, Insurance, Medical, MedicalReimbursements, Education,
    Rent, GeneralDonation, ReligiousDonation, HometownDonation,
}

public sealed record SimpleSettlementInput(int TaxYear, IReadOnlyDictionary<SimpleAmount, decimal?> Amounts)
{
    public bool BasicScopeConfirmed { get; init; }
    public bool EmptyClaimsAreOmitted { get; init; }
    public bool EligibleTotalsConfirmed { get; init; }
    public bool? RentRequirementsMet { get; init; }
    public bool RentExcludedFromCards { get; init; }

    public decimal? Get(SimpleAmount field) => Amounts.GetValueOrDefault(field);
}

public sealed record SimpleSettlementIssue(SimpleAmount? Field, string Message);

public sealed record SimpleSettlementResult(AnnualSettlementResult? Settlement, string? RuleVersion,
    IReadOnlyList<SimpleSettlementIssue> Issues);
