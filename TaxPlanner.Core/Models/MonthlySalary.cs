using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class MonthlySalary : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public Guid EmploymentRecordId { get; init; }
    public int Month { get; init; }
    public DataKind DataKind { get; init; }
    public SalaryAmounts Amounts { get; set; } = new();
}
