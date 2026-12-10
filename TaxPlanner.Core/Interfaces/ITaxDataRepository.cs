using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Interfaces;

public interface ITaxDataRepository
{
    Task<IReadOnlyList<UserProfile>> ListUsersAsync(CancellationToken cancellationToken = default);
    Task<UserProfile?> GetUserAsync(Guid userId, CancellationToken cancellationToken = default);
    Task SaveUserAsync(UserProfile profile, CancellationToken cancellationToken = default);
    Task<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaxYearProfile>> ListYearsAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<TaxYearProfile?> GetYearAsync(TaxYearScope scope, CancellationToken cancellationToken = default);
    Task SaveYearAsync(TaxYearScope scope, TaxYearProfile profile, CancellationToken cancellationToken = default);
    Task<bool> DeleteYearAsync(TaxYearScope scope, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaxRuleSet>> ListRuleSetsAsync(int taxYear, CancellationToken cancellationToken = default);
    Task<TaxRuleSet?> GetRuleSetAsync(int taxYear, string version, CancellationToken cancellationToken = default);
    Task SaveRuleSetAsync(TaxRuleSet ruleSet, CancellationToken cancellationToken = default);
    Task<bool> DeleteRuleSetAsync(int taxYear, string version, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<T>> ListAsync<T>(TaxYearScope scope, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord;

    Task<T?> GetAsync<T>(TaxYearScope scope, Guid id, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord;

    Task AddAsync<T>(TaxYearScope scope, T record, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord;

    Task AddRangeAsync<T>(TaxYearScope scope, IReadOnlyCollection<T> records, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord;

    Task<bool> UpdateAsync<T>(TaxYearScope scope, T record, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord;

    Task<bool> DeleteAsync<T>(TaxYearScope scope, Guid id, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord;
}
