using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class EmploymentRecord : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public string CompanyName { get; set; } = string.Empty;
    public DateOnly? HiredOn { get; set; }
    public DateOnly? LeftOn { get; set; }
    public EmploymentRole Role { get; set; }
}
