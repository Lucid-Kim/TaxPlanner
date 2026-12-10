namespace TaxPlanner.Core.Models;

public sealed class TaxRuleVersionChange : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public DateTimeOffset ChangedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string? PreviousVersion { get; init; }
    public string SelectedVersion { get; init; } = string.Empty;
}
