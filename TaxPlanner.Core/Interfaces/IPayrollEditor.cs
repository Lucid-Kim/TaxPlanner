using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Interfaces;

public interface IPayrollEditor
{
    Task SaveMonthsAsync(TaxYearScope scope, Guid employmentId, DataKind kind,
        IReadOnlyDictionary<int, SalaryAmounts?> months, CancellationToken cancellationToken = default);
    Task SaveAnnualAsync(TaxYearScope scope, DataKind kind, SalaryAmounts? amounts,
        CancellationToken cancellationToken = default);
}
