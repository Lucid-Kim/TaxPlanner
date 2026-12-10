using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Simulation;

public sealed record SimulationResult(AnnualSettlementResult Before, AnnualSettlementResult? After, TaxComparison Comparison,
    IReadOnlyList<DeductionOpportunity> Opportunities, IReadOnlyList<string> Warnings)
{
    public bool IsComplete => Before.Status == TaxCalculationStatus.Complete && After?.Status == TaxCalculationStatus.Complete;
    public IReadOnlyList<DeductionOpportunity> BeforeOpportunities { get; init; } = [];
}

public sealed record SimulationCashFlow(decimal? Spending, decimal Deposits)
{
    public decimal? Total => Spending + Deposits;
}

public sealed record TaxComparison(decimal? BeforeDecidedTax, decimal? AfterDecidedTax, decimal? BeforeBalance, decimal? AfterBalance,
    decimal? BeforePrepaidTax, decimal? AfterPrepaidTax, SimulationCashFlow? CashFlow, decimal? TaxSavings, decimal? RefundIncrease,
    decimal? NetBurden, decimal? SavingsPerOutflow);

public enum DeductionLimitState { Unknown, Available, Reached, Exceeded, ItemSpecific }

public sealed record DeductionOpportunity(string Label, EligibilityStatus Eligibility, decimal? InputAmount, decimal? AppliedAmount,
    decimal? Limit, decimal? Remaining, string Unit, DeductionLimitState LimitState, string Reason,
    IReadOnlyList<TaxRuleSource> Sources);
