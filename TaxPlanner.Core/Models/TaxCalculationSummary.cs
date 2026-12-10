using System.Collections.ObjectModel;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Models;

public sealed record TaxCalculationSummary
{
    public required int TaxYear { get; init; }
    public DataKind DataKind { get; init; }
    public TaxCalculationStatus Status { get; init; }
    public decimal? AnnualIncome { get; init; }
    public decimal? TaxExemptIncome { get; init; }
    public decimal? GrossSalary { get; init; }
    public decimal? EmploymentIncomeDeduction { get; init; }
    public decimal? EmploymentIncomeAmount { get; init; }
    public decimal? IncomeDeductionTotal { get; init; }
    public decimal? DeductionLimitExcess { get; init; }
    public decimal? TaxBase { get; init; }
    public decimal? CalculatedIncomeTax { get; init; }
    public string? AppliedTaxRuleVersion { get; init; }
    public IReadOnlyList<string> CalculationWarnings { get; init; } = [];
    public IReadOnlyList<CalculationTraceStep> CalculationTrace { get; init; } = [];
}

public sealed record CalculationTraceStep(
    int Step,
    string Code,
    string Description,
    decimal Amount,
    string RuleCode,
    IReadOnlyList<TaxRuleSource> Sources)
{
    public decimal? AmountBeforeTreatment { get; init; }
    public IReadOnlyList<TaxBracketCalculation> Brackets { get; init; } = [];
    public IReadOnlyList<CalculationRateLine> RateLines { get; init; } = [];
    public IReadOnlyDictionary<string, decimal> Inputs { get; init; } = ReadOnlyDictionary<string, decimal>.Empty;
}

public sealed record CalculationRateLine(decimal Basis, decimal Rate, decimal Amount);

public sealed record TaxBracketCalculation(
    decimal LowerBound,
    decimal? UpperBound,
    decimal AppliedAmount,
    decimal Rate,
    decimal Result);
