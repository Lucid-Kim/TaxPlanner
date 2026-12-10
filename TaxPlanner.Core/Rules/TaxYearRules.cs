namespace TaxPlanner.Core.Rules;

public sealed record TaxYearRules
{
    public required int SchemaVersion { get; init; }
    public required int TaxYear { get; init; }
    public required string Version { get; init; }
    public required TaxRule Income { get; init; }
    public required TaxRule EmploymentIncomeDeduction { get; init; }
    public required TaxRule IncomeDeductionLimit { get; init; }
    public required TaxRule TaxableIncome { get; init; }
    public required TaxRule ProgressiveTax { get; init; }
    public required IReadOnlyList<TaxRule> SupplementaryRules { get; init; }
}

public sealed record TaxRule
{
    public required string Code { get; init; }
    public required int TaxYear { get; init; }
    public required string Version { get; init; }
    public required DateOnly EffectiveFrom { get; init; }
    public required DateOnly EffectiveThrough { get; init; }
    public required TaxRuleStatus VerificationStatus { get; init; }
    public required DateOnly? VerifiedOn { get; init; }
    public required string? PendingReason { get; init; }
    public required IReadOnlyList<TaxBracket> Brackets { get; init; }
    public required decimal? Limit { get; init; }
    public required IReadOnlyList<string> CoveredDeductionCodes { get; init; }
    public required string Conditions { get; init; }
    public required AmountTreatment AmountTreatment { get; init; }
    public required IReadOnlyList<TaxRuleSource> Sources { get; init; }
}

public sealed record TaxBracket
{
    public required decimal? UpperBound { get; init; }
    public required decimal Rate { get; init; }
}

public sealed record TaxRuleSource
{
    public required string Url { get; init; }
    public required string Provision { get; init; }
}

public enum TaxRuleStatus
{
    Pending,
    Verified,
    Draft,
    Unsupported,
}

public enum AmountTreatment
{
    Exact,
    TruncateToWon,
    RoundToWon,
}
