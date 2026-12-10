using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.Services;

public sealed record PayColumn(string Label, Func<SalaryAmounts, decimal?> Get, Action<SalaryAmounts, decimal?> Set);
public sealed record PayrollMonth(int Month, bool InEmploymentPeriod, MonthlySalary? Record);
public enum SettlementBasis { Recorded, Forecast }

public static class PayrollSheet
{
    public static IReadOnlyList<PayColumn> Columns { get; } =
    [
        new("기본급", x => x.BasicPay, (x, v) => x.BasicPay = v),
        new("상여금", x => x.Bonus, (x, v) => x.Bonus = v),
        new("기타 과세급여", x => x.OtherTaxablePay, (x, v) => x.OtherTaxablePay = v),
        new("비과세 급여", x => x.NonTaxablePay, (x, v) => x.NonTaxablePay = v),
        new("국민연금", x => x.NationalPension, (x, v) => x.NationalPension = v),
        new("건강보험", x => x.HealthInsurance, (x, v) => x.HealthInsurance = v),
        new("장기요양보험", x => x.LongTermCareInsurance, (x, v) => x.LongTermCareInsurance = v),
        new("고용보험", x => x.EmploymentInsurance, (x, v) => x.EmploymentInsurance = v),
        new("원천징수 소득세", x => x.WithheldIncomeTax, (x, v) => x.WithheldIncomeTax = v),
        new("원천징수 지방소득세", x => x.WithheldLocalIncomeTax, (x, v) => x.WithheldLocalIncomeTax = v),
    ];

    public static SalaryAmounts Copy(SalaryAmounts? amounts) => Sum(amounts is null ? [] : [amounts], false);
    public static bool HasValues(SalaryAmounts? amounts) => amounts is not null && Columns.Any(column => column.Get(amounts).HasValue);

    public static SalaryAmounts Sum(IReadOnlyList<SalaryAmounts?> rows, bool requireAll)
    {
        var result = new SalaryAmounts();
        foreach (var column in Columns)
        {
            var values = rows.Select(row => row is null ? null : column.Get(row)).ToArray();
            if (values.Any(value => value.HasValue) && (!requireAll || values.All(value => value.HasValue)))
            {
                column.Set(result, values.Sum(value => value.GetValueOrDefault()));
            }
        }

        return result;
    }

    public static IReadOnlyDictionary<int, SalaryAmounts> ParsePaste(string text, IReadOnlyList<SalaryRow> current)
    {
        var rows = new Dictionary<int, SalaryAmounts>();
        var lines = text.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries);
        foreach (var (line, index) in lines.Select((line, index) => (line, index)))
        {
            var cells = line.Split('\t');
            var monthText = cells[0].Trim().TrimEnd('월');
            if (index == 0 && monthText.Length == 0 && cells[0].Trim() == "월") { continue; }
            if (cells.Length is < 2 || cells.Length > Columns.Count + 1
                || !int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
                || month is < 1 or > 12 || rows.ContainsKey(month))
            {
                throw new TaxDataException($"붙여넣기 {index + 1}행의 월, 중복 또는 열 개수를 확인해 주세요.");
            }

            var amounts = Copy(current.FirstOrDefault(row => row.Month == month)?.Amounts);
            for (var column = 1; column < cells.Length; column++)
            {
                if (!FieldEditor.TryMoney(cells[column], out var amount))
                {
                    throw new TaxDataException($"붙여넣기 {index + 1}행 ‘{Columns[column - 1].Label}’ 금액을 확인해 주세요.");
                }

                Columns[column - 1].Set(amounts, amount);
            }

            rows.Add(month, amounts);
        }

        if (rows.Count == 0) { throw new TaxDataException("붙여넣을 급여 행이 없습니다."); }
        return rows;
    }

    public static IReadOnlyDictionary<int, decimal> SplitAnnual(decimal annual, IReadOnlyList<int> months)
    {
        if (months.Count == 0)
        {
            throw new TaxDataException("연봉을 배분할 근로기간이 없습니다.");
        }

        var whole = decimal.Truncate(annual / months.Count);
        var remaining = annual;
        var amounts = new Dictionary<int, decimal>();
        foreach (var month in months)
        {
            var share = amounts.Count == months.Count - 1 ? remaining : whole;
            amounts.Add(month, share);
            remaining -= share;
        }

        return amounts;
    }

    public static IReadOnlyList<int> Months(EmploymentRecord job, int year) =>
        Enumerable.Range(1, 12).Where(month =>
        {
            var start = new DateOnly(year, month, 1);
            var end = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
            return !(job.HiredOn > end || job.LeftOn < start);
        }).ToArray();

    public static SalaryAmounts GetMonthlyTotals(EmploymentRecord job, int year, DataKind kind,
        IReadOnlyList<MonthlySalary> salaries, bool requireUnenteredMonths = true)
    {
        var rows = SelectMonths(job, year, kind, salaries)
            .Where(row => row.Record is not null && HasValues(row.Record.Amounts) || requireUnenteredMonths && row.InEmploymentPeriod)
            .Select(row => row.Record?.Amounts).ToArray();
        return Sum(rows, true);
    }

    public static IReadOnlyList<PayrollMonth> SelectMonths(EmploymentRecord job, int year, DataKind kind,
        IReadOnlyList<MonthlySalary> salaries)
    {
        var required = Months(job, year).ToHashSet();
        var rows = salaries.Where(row => row.EmploymentRecordId == job.Id).ToLookup(row => row.Month);
        return Enumerable.Range(1, 12).Select(month =>
        {
            var entries = rows[month];
            var chosen = kind == DataKind.Estimated
                ? entries.FirstOrDefault(row => row.DataKind == DataKind.Actual && HasValues(row.Amounts))
                    ?? entries.FirstOrDefault(row => row.DataKind == DataKind.Estimated)
                : entries.FirstOrDefault(row => row.DataKind == kind);
            return new PayrollMonth(month, required.Contains(month), chosen);
        }).ToArray();
    }

    public static DataKind SettlementPayrollKind(DataKind source, SettlementBasis basis) => source == DataKind.Simulated
        ? source : basis == SettlementBasis.Forecast ? DataKind.Estimated : DataKind.Actual;

    public static decimal? Gross(SalaryAmounts salary) => salary.BasicPay + salary.Bonus + salary.OtherTaxablePay;
    public static decimal? Withheld(SalaryAmounts salary) => salary.WithheldIncomeTax + salary.WithheldLocalIncomeTax;
    public static bool Complete(SalaryAmounts? salary) => salary is not null && Columns.All(column => column.Get(salary) is >= 0m);
}

public sealed class SalaryRow : ObservableObject
{
    public SalaryRow(int month, SalaryAmounts? amounts)
    {
        Month = month;
        Amounts = PayrollSheet.Copy(amounts);
    }

    public int Month { get; }
    public string Label => Month == 0 ? "연간 합계" : $"{Month}월";
    public SalaryAmounts Amounts { get; private set; }
    public event EventHandler? Edited;
    public decimal? this[int index]
    {
        get => PayrollSheet.Columns[index].Get(Amounts);
        set
        {
            var column = PayrollSheet.Columns[index];
            if (column.Get(Amounts) == value) { return; }
            column.Set(Amounts, value);
            OnPropertyChanged("Item[]");
            Edited?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Replace(SalaryAmounts? amounts)
    {
        Amounts = PayrollSheet.Copy(amounts);
        OnPropertyChanged("Item[]");
    }
}
