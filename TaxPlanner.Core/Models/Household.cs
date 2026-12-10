namespace TaxPlanner.Core.Models;

public sealed class Household : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public string Name { get; set; } = string.Empty;
}
