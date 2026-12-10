using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Interfaces;

public interface IPayrollSummaryService
{
    Task<SalaryAmounts?> GetAsync(
        TaxYearScope scope,
        DataKind dataKind,
        PayrollInputSource source,
        CancellationToken cancellationToken = default);
}
