namespace TaxPlanner.Core.Models;

public interface IAnnualRecord
{
    Guid Id { get; init; }
    Guid UserId { get; init; }
    int TaxYear { get; init; }
}
