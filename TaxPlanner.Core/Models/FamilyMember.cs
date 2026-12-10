using System.Text;
using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed class FamilyMember : IAnnualRecord
{
    private string displayName = string.Empty;

    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public int TaxYear { get; init; }
    public Guid PersonId { get; init; }
    public Guid? HouseholdId { get; set; }

    public string DisplayName
    {
        get => displayName;
        set
        {
            var trimmedName = value?.Trim() ?? string.Empty;
            NormalizedDisplayName = trimmedName.Normalize(NormalizationForm.FormKC).ToUpperInvariant();
            displayName = trimmedName;
        }
    }

    public string NormalizedDisplayName { get; private set; } = string.Empty;
    public FamilyRelationship Relationship { get; set; }
    public DateOnly? BirthDate { get; set; }
    public decimal? IncomeAmount { get; set; }
    public decimal? GrossSalaryIfOnlyEmploymentIncome { get; set; }
    public bool? HasDisability { get; set; }
    public EligibilityStatus Eligibility { get; set; }
    public bool? IsClaimedByAnotherFamilyMember { get; set; }
}
