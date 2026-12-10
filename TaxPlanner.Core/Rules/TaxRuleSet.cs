namespace TaxPlanner.Core.Rules;

public sealed class TaxRuleSet
{
    public int TaxYear { get; init; }
    public string Version { get; init; } = string.Empty;
    public string JsonContent { get; set; } = string.Empty;
    public string? SourceReference { get; set; }
}
