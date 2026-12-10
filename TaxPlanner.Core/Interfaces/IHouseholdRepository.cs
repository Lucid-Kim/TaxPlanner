using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Interfaces;

public sealed record HouseholdRegistration(Household Household, HouseholdMember Primary, HouseholdMember Spouse,
    IReadOnlyList<SharedHouseholdDependent> Dependents);

public interface IHouseholdRepository
{
    Task<HouseholdRegistration?> GetAsync(TaxYearScope scope, CancellationToken token = default);
    Task SaveAsync(TaxYearScope scope, Guid spouseId, string name, bool ownNoIncome, bool otherNoIncome,
        CancellationToken token = default);
    Task UnlinkAsync(TaxYearScope scope, CancellationToken token = default);
    Task SaveDependentAsync(TaxYearScope scope, Guid ownFamilyId, Guid otherFamilyId, bool confirmed,
        CancellationToken token = default);
    Task RemoveDependentAsync(TaxYearScope scope, Guid linkId, CancellationToken token = default);
}
