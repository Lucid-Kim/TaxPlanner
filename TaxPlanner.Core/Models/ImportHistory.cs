using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class ImportHistory : IAnnualRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public DateTimeOffset ImportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? SourceType { get; set; }
    public string? ContentHash { get; set; }
    public ImportStatus Status { get; set; }
    public int? RecordCount { get; set; }
    public DataKind? DataKind { get; set; }
    public DateTimeOffset? ReversedAtUtc { get; set; }
    public string? UndoDocument { get; set; }
    public string? Provenance { get; set; }
}
