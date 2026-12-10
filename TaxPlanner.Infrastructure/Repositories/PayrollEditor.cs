using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Repositories;

public sealed partial class TaxDataRepository
{
    public Task SaveMonthsAsync(TaxYearScope scope, Guid employmentId, DataKind kind,
        IReadOnlyDictionary<int, SalaryAmounts?> months, CancellationToken cancellationToken = default)
    {
        ValidateScope(scope);
        if (employmentId == Guid.Empty || !Enum.IsDefined(kind) || months.Keys.Any(month => month is < 1 or > 12))
        {
            throw new TaxDataException("급여를 저장할 근무지, 자료 구분과 월을 확인해 주세요.");
        }

        foreach (var amounts in months.Values) { ValidateAmounts(amounts); }
        return WriteAsync(async (db, token) =>
        {
            if (!await Records<EmploymentRecord>(db, scope).AnyAsync(job => job.Id == employmentId, token).ConfigureAwait(false))
            {
                throw new TaxDataException("현재 귀속연도의 근무지를 선택해 주세요.");
            }

            var existing = await Records<MonthlySalary>(db, scope)
                .Where(row => row.DataKind == kind && row.EmploymentRecordId == employmentId)
                .ToDictionaryAsync(row => row.Month, token).ConfigureAwait(false);
            foreach (var (month, amounts) in months)
            {
                if (existing.TryGetValue(month, out var row))
                {
                    if (amounts is null) { db.Remove(row); }
                    else { row.Amounts = amounts; }
                }
                else if (amounts is not null)
                {
                    db.Add(new MonthlySalary
                    {
                        UserId = scope.UserId, TaxYear = scope.TaxYear, EmploymentRecordId = employmentId,
                        DataKind = kind, Month = month, Amounts = amounts,
                    });
                }
            }

            return true;
        }, cancellationToken);
    }

    public Task SaveAnnualAsync(TaxYearScope scope, DataKind kind, SalaryAmounts? amounts,
        CancellationToken cancellationToken = default)
    {
        ValidateScope(scope);
        if (!Enum.IsDefined(kind))
        {
            throw new TaxDataException("연간 급여의 자료 구분을 확인해 주세요.");
        }

        ValidateAmounts(amounts);
        return WriteAsync(async (db, token) =>
        {
            var row = await Records<AnnualIncomeSummary>(db, scope)
                .SingleOrDefaultAsync(item => item.DataKind == kind, token).ConfigureAwait(false);
            if (row is not null)
            {
                if (amounts is null) { db.Remove(row); }
                else { row.Amounts = amounts; }
            }
            else if (amounts is not null)
            {
                db.Add(new AnnualIncomeSummary
                {
                    UserId = scope.UserId, TaxYear = scope.TaxYear, DataKind = kind, Amounts = amounts,
                });
            }

            return true;
        }, cancellationToken);
    }

    private static void ValidateAmounts(SalaryAmounts? amounts)
    {
        if (amounts is { } value && (value.BasicPay < 0m || value.Bonus < 0m || value.OtherTaxablePay < 0m
            || value.NonTaxablePay < 0m || value.NationalPension < 0m || value.HealthInsurance < 0m
            || value.LongTermCareInsurance < 0m || value.EmploymentInsurance < 0m
            || value.WithheldIncomeTax < 0m || value.WithheldLocalIncomeTax < 0m))
        {
            throw new TaxDataException("급여와 원천징수액에는 0원 이상의 값을 입력해 주세요.");
        }
    }
}
