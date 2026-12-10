namespace TaxPlanner.Core.Models;

public sealed class UserProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string DisplayName { get; set; } = string.Empty;
    public DateOnly? BirthDate { get; set; }
    public bool? IsMarried { get; set; }
    public DateOnly? MarriageRegisteredOn { get; set; }
}
