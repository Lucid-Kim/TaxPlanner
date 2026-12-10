using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Calculators;

public sealed class PayrollSummaryService(ITaxDataRepository repository) : IPayrollSummaryService
{
    public async Task<SalaryAmounts?> GetAsync(
        TaxYearScope scope,
        DataKind dataKind,
        PayrollInputSource source,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(dataKind))
        {
            throw new TaxDataException("유효한 급여 데이터 구분을 선택해 주세요.");
        }

        switch (source)
        {
            case PayrollInputSource.Annual:
                var yearly = await repository.ListAsync<AnnualIncomeSummary>(scope, cancellationToken);
                return yearly.SingleOrDefault(record => record.DataKind == dataKind)?.Amounts;
            case PayrollInputSource.Monthly:
                var monthly = await repository.ListAsync<MonthlySalary>(scope, cancellationToken);
                return SumMonthlyAmounts(monthly.Where(record => record.DataKind == dataKind));
            default:
                throw new TaxDataException("월별 입력 또는 연간 직접 입력을 선택해 주세요.");
        }
    }

    private static SalaryAmounts? SumMonthlyAmounts(IEnumerable<MonthlySalary> records)
    {
        SalaryAmounts? total = null;

        try
        {
            foreach (var record in records)
            {
                total ??= new SalaryAmounts();
                var amounts = record.Amounts;
                total.BasicPay = Add(total.BasicPay, amounts.BasicPay);
                total.Bonus = Add(total.Bonus, amounts.Bonus);
                total.OtherTaxablePay = Add(total.OtherTaxablePay, amounts.OtherTaxablePay);
                total.NonTaxablePay = Add(total.NonTaxablePay, amounts.NonTaxablePay);
                total.NationalPension = Add(total.NationalPension, amounts.NationalPension);
                total.HealthInsurance = Add(total.HealthInsurance, amounts.HealthInsurance);
                total.LongTermCareInsurance = Add(total.LongTermCareInsurance, amounts.LongTermCareInsurance);
                total.EmploymentInsurance = Add(total.EmploymentInsurance, amounts.EmploymentInsurance);
                total.WithheldIncomeTax = Add(total.WithheldIncomeTax, amounts.WithheldIncomeTax);
                total.WithheldLocalIncomeTax = Add(total.WithheldLocalIncomeTax, amounts.WithheldLocalIncomeTax);
            }
        }
        catch (OverflowException)
        {
            throw new TaxDataException("급여 합계가 저장할 수 있는 금액 범위를 초과했습니다.");
        }

        return total;
    }

    private static decimal? Add(decimal? left, decimal? right) =>
        right is null ? left : left.GetValueOrDefault() + right.Value;
}
