using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class TaxYearProfile
{
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public bool? IsHeadOfHousehold { get; set; }
    public bool? IsWithoutHomeOwnership { get; set; }
    public EmploymentType EmploymentType { get; set; }
    public bool? IsResident { get; set; }
    public string? TaxRuleVersion { get; set; }
    public TaxFilingStatus FilingStatus { get; set; }
}
