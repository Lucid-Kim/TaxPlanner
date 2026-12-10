namespace TaxPlanner.Core.Rules;

public sealed class TaxRuleValidationException(string message) : FormatException(message);
