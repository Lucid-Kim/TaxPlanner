using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Models;

public sealed record TaxCreditResult(string Code, decimal? EligibleAmount, decimal? Rate, decimal? Limit,
    decimal? ComputedAmount, EligibilityStatus Eligibility, string Reason)
{
    public decimal? AppliedAmount { get; init; }
    public IReadOnlyList<CalculationRateLine> RateLines { get; init; } = [];
}

public sealed record DonationCarryforward(string RecordId, DonationCreditKind Kind, int OriginYear,
    decimal RemainingPrincipal, int LastClaimYear);

public sealed record SettlementOption(SettlementDeductionChoice Choice, TaxCalculationStatus Status,
    IncomeDeductionSummary? Income, decimal? TaxReduction, decimal? TaxCredits, decimal? IncomeTax,
    decimal? LocalIncomeTax, IReadOnlyList<TaxCreditResult> Items,
    IReadOnlyList<DonationCarryforward> DonationCarryforwards, IReadOnlyList<string> Warnings,
    IReadOnlyList<CalculationTraceStep> Trace);

public sealed record SettlementBalance(decimal? PrepaidIncomeTax, decimal? PrepaidLocalIncomeTax,
    decimal? IncomeTaxBalance, decimal? LocalIncomeTaxBalance)
{
    public decimal? Total => IncomeTaxBalance + LocalIncomeTaxBalance;
    public SettlementBalanceKind Kind => Total switch
    {
        > 0m => SettlementBalanceKind.Refund,
        < 0m => SettlementBalanceKind.AdditionalPayment,
        0m => SettlementBalanceKind.Even,
        _ => SettlementBalanceKind.Incomplete,
    };
}

public sealed record AnnualSettlementResult(int TaxYear, DataKind DataKind, TaxCalculationStatus Status,
    string? CreditRuleVersion, SettlementOption? Selected, IReadOnlyList<SettlementOption> Options,
    SettlementBalance Balance, IReadOnlyList<string> Warnings, IReadOnlyList<CalculationTraceStep> Trace)
{
    public decimal? GrossSalary => Selected?.Income?.Tax.GrossSalary;
    public decimal? EmploymentIncomeDeduction => Selected?.Income?.Tax.EmploymentIncomeDeduction;
    public decimal? EmploymentIncomeAmount => Selected?.Income?.Tax.EmploymentIncomeAmount;
    public decimal? TotalIncomeDeduction => Selected?.Income?.DeductionAppliedToTaxBase;
    public decimal? TaxBase => Selected?.Income?.Tax.TaxBase;
    public decimal? CalculatedIncomeTax => Selected?.Income?.Tax.CalculatedIncomeTax;
    public decimal? TaxReduction => Selected?.TaxReduction;
    public decimal? TaxCredits => Selected?.TaxCredits;
    public decimal? IncomeTax => Selected?.IncomeTax;
    public decimal? LocalIncomeTax => Selected?.LocalIncomeTax;
}
