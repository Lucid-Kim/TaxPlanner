using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Models;

public sealed record IncomeDeductionResult(
    string Code,
    string Label,
    string AggregateCode,
    EligibilityStatus Eligibility,
    decimal? InputAmount,
    decimal? EligibleAmount,
    decimal? Rate,
    decimal? MaximumDeduction,
    decimal? DeductionAmount,
    decimal? ExcludedAmount,
    string Reason,
    IReadOnlyList<string> MissingInputs)
{
    public Guid? PersonId { get; init; }
    public decimal? RemainingLimit => MaximumDeduction - DeductionAmount;
    public decimal? UnappliedDeductionAmount { get; init; }
    public bool? IsApplied => DeductionAmount is decimal amount ? amount > 0m : null;
    public decimal? EstimatedIncomeTaxSavings { get; init; }
}

public sealed record CardRateBreakdown(
    string Bucket,
    decimal EligibleSpending,
    decimal Rate,
    decimal BeforeThresholdDeduction);

public sealed record CardDeductionSummary(
    IncomeDeductionResult Result,
    decimal? MinimumSpending,
    decimal? BasicDeductionLimit,
    decimal? AdditionalDeductionLimit,
    decimal? ThresholdReduction,
    decimal? AdditionalDeduction,
    IReadOnlyList<CardRateBreakdown> RateBreakdown,
    IReadOnlyList<IncomeDeductionResult> SpendingDecisions);

public sealed record IncomeDeductionLimitSummary(
    decimal GrossDeduction,
    decimal CoveredDeduction,
    decimal? Limit,
    decimal? Excess,
    decimal? AllowedDeduction)
{
    public decimal? RemainingCoveredLimit => Limit - (CoveredDeduction - Excess);
}

public sealed record IncomeDeductionSummary(
    string AppliedDeductionRuleVersion,
    IReadOnlyList<IncomeDeductionResult> Items,
    CardDeductionSummary Card,
    IncomeDeductionLimitSummary LimitSummary,
    TaxCalculationSummary Tax,
    decimal? EstimatedIncomeTaxSavings)
{
    public IReadOnlyList<TaxRuleSource> Sources { get; init; } = [];
    public decimal? DeductionAppliedToTaxBase { get; init; }
}
