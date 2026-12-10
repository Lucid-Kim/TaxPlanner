using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Simulation;

public sealed record HouseholdTaxpayer(Guid UserId, string Label, AnnualSettlementInput? Settlement,
    bool ConfirmedNoIncome = false, string? InputIssue = null);

public sealed record HouseholdDependent(Guid Id, string Label, DependentDeductionInput Primary,
    DependentDeductionInput Spouse, bool NoExternalClaimConfirmed,
    ChildCreditInput? PrimaryChild = null, ChildCreditInput? SpouseChild = null)
{
    public bool PrimaryExcluded { get; init; }
    public bool SpouseExcluded { get; init; }
}

public sealed record HouseholdTaxInput(int TaxYear, DataKind DataKind, HouseholdTaxpayer Primary,
    HouseholdTaxpayer Spouse, IReadOnlyList<HouseholdDependent> Dependents, IReadOnlyList<string>? InputIssues = null);

public sealed record HouseholdIndividualResult(Guid UserId, string Label, AnnualSettlementResult? Settlement,
    bool ConfirmedNoIncome, string? Issue)
{
    public decimal? DecidedTax => ConfirmedNoIncome ? 0m : Settlement?.IncomeTax + Settlement?.LocalIncomeTax;
    public decimal? Balance => ConfirmedNoIncome ? 0m : Settlement?.Balance.Total;
    public bool IsComplete => ConfirmedNoIncome || Settlement?.Status == TaxCalculationStatus.Complete;
}

public sealed record HouseholdTaxResult(HouseholdIndividualResult Primary, HouseholdIndividualResult Spouse,
    bool AllocationVerified = true)
{
    public decimal? DecidedTax => AllocationVerified ? Primary.DecidedTax + Spouse.DecidedTax : null;
    public decimal? Balance => AllocationVerified ? Primary.Balance + Spouse.Balance : null;
    public bool IsComplete => AllocationVerified && Primary.IsComplete && Spouse.IsComplete;
}

public sealed record DeductionAssignment(Guid DependentId, string DependentLabel, Guid? ClaimantId, string ClaimantLabel);

public sealed record HouseholdAllocationResult(IReadOnlyList<DeductionAssignment> Assignments, HouseholdTaxResult Taxes,
    IReadOnlyList<string> Conditions, decimal? AdditionalSavings, bool IsBest);

public sealed record HouseholdAllocationIssue(string Combination, string Reason, EligibilityStatus Status);

public sealed record HouseholdComparisonResult(HouseholdTaxResult Current, IReadOnlyList<HouseholdAllocationResult> Verified,
    IReadOnlyList<HouseholdAllocationIssue> Issues, bool SearchTruncated, int EvaluatedCount);
