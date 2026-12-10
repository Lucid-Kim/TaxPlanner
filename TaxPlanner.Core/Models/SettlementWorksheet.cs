using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class SettlementWorksheet : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public DataKind DataKind { get; init; }
    public string Document { get; set; } = "{}";
    public Guid Revision { get; set; }
}
