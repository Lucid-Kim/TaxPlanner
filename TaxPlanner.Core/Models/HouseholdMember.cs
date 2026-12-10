namespace TaxPlanner.Core.Models;

public enum HouseholdRole { Primary, Spouse }

public sealed class HouseholdMember
{
    public Guid HouseholdId { get; init; }
    public Guid OwnerUserId { get; init; }
    public int TaxYear { get; init; }
    public Guid UserId { get; init; }
    public HouseholdRole Role { get; init; }
    public bool ConfirmedNoIncome { get; set; }
}

public sealed class SharedHouseholdDependent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid HouseholdId { get; init; }
    public int TaxYear { get; init; }
    public Guid PrimaryUserId { get; init; }
    public Guid PrimaryFamilyId { get; init; }
    public Guid SpouseUserId { get; init; }
    public Guid SpouseFamilyId { get; init; }
    public bool NoExternalClaimConfirmed { get; set; }
}
