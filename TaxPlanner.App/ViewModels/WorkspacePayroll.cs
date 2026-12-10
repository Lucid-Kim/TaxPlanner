using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.ViewModels;

public sealed partial class WorkspaceViewModel
{
    private EmploymentRecord? payrollJob;
    private readonly HashSet<int> dirtyMonths = [];
    private readonly Dictionary<int, SalaryAmounts?> monthBaseline = [];
    private SalaryAmounts? annualBaseline;
    private bool dirtyAnnual;
    private IReadOnlyList<int> selectedMonths = [];

    [ObservableProperty] private EmploymentRecord? requestedJob;
    [ObservableProperty] private IReadOnlyList<SalaryRow> salaryRows = [];
    [ObservableProperty] private IReadOnlyList<SalaryRow> salaryTotals = [];
    [ObservableProperty] private string annualSalaryText = "";
    [ObservableProperty] private string? payrollError;
    public bool AnnualPay => worksheet.AnnualPayroll;
    public bool MonthlyPay => !AnnualPay;
    public bool HasPayrollTarget => HasScope && payrollJob is not null;
    private bool AnnualByJob => Jobs.Count > 1 || worksheet.AnnualPerJob;
    public string PayrollCaption => AnnualPay && !AnnualByJob ? "귀속연도 전체 급여"
        : payrollJob?.CompanyName ?? "근무지를 먼저 등록해 주세요";
    public bool ShowPerJobAnnualHint => AnnualPay && AnnualByJob;

    public void SetMonths(IEnumerable<int> months) => selectedMonths = months.Where(month => month > 0).Distinct().Order().ToArray();

    [RelayCommand]
    private async Task OpenJobAsync()
    {
        if (IsBusy || RequestedJob is not { } job || !await FlushAsync(true)) { return; }
        await RunBusy(async () =>
        {
            payrollJob = job;
            await ReloadPayrollAsync();
        });
    }

    [RelayCommand]
    private async Task TogglePayrollSourceAsync()
    {
        if (IsBusy || !HasScope || !await FlushAsync(true)) { return; }
        var before = worksheet.AnnualPayroll;
        await RunBusy(async () =>
        {
            var change = new Change(() => SetPayrollModeAsync(before), () => SetPayrollModeAsync(!before));
            await change.Redo();
            Track(change);
            await ReloadPayrollAsync();
            await RecalculateAsync();
            SaveStatus = "급여 입력 방식을 저장했습니다.";
        });
    }

    private async Task SetPayrollModeAsync(bool direct)
    {
        var document = CopyDocument();
        document.AnnualPayroll = direct;
        await StoreDocumentAsync(document);
    }

    [RelayCommand]
    private async Task CopyPreviousAsync()
    {
        if (!await CanBatchAsync()) { return; }
        var firstMonth = selectedMonths[0];
        if (firstMonth <= 1 || !PayrollSheet.HasValues(SalaryRows[firstMonth - 2].Amounts))
        {
            PayrollError = "선택한 첫 달의 이전 달에 복사할 자료가 필요합니다.";
            return;
        }

        var original = SalaryRows[firstMonth - 2].Amounts;
        await ApplyBatchAsync(selectedMonths.ToDictionary(month => month, _ => PayrollSheet.Copy(original)));
    }

    [RelayCommand]
    private async Task ApplyToMonthsAsync()
    {
        if (!await CanBatchAsync()) { return; }
        var source = SalaryRows[selectedMonths[0] - 1].Amounts;
        if (selectedMonths.Count < 2 || !PayrollSheet.HasValues(source))
        {
            PayrollError = "값이 입력된 첫 달과 적용할 다른 달을 함께 선택해 주세요.";
            return;
        }

        await ApplyBatchAsync(selectedMonths.Skip(1).ToDictionary(month => month, _ => PayrollSheet.Copy(source)));
    }

    [RelayCommand]
    private async Task GenerateAnnualSalaryAsync()
    {
        if (IsBusy || AnnualPay || payrollJob is null || !await FlushAsync(true)) { return; }
        if (!FieldEditor.TryMoney(AnnualSalaryText, out var annual) || !annual.HasValue)
        {
            PayrollError = "배분할 0원 이상의 연봉을 입력해 주세요.";
            return;
        }

        try
        {
            var expected = PayrollSheet.Months(payrollJob, Scope.TaxYear);
            var shares = PayrollSheet.SplitAnnual(annual.Value, expected);
            await ApplyBatchAsync(shares.ToDictionary(item => item.Key, item =>
            {
                var amounts = PayrollSheet.Copy(SalaryRows[item.Key - 1].Amounts);
                amounts.BasicPay = item.Value;
                return amounts;
            }));
        }
        catch (TaxDataException error) { PayrollError = error.Message; }
    }

    [RelayCommand]
    private async Task FillZeroAsync()
    {
        if (AnnualPay && SalaryRows.Count == 1 && !IsBusy)
        {
            foreach (var index in Enumerable.Range(0, PayrollSheet.Columns.Count).Where(index => SalaryRows[0][index] is null))
            {
                SalaryRows[0][index] = 0m;
            }

            await FlushAsync(true);
            return;
        }

        if (!await CanBatchAsync()) { return; }
        await ApplyBatchAsync(selectedMonths.ToDictionary(month => month, month =>
        {
            var amounts = PayrollSheet.Copy(SalaryRows[month - 1].Amounts);
            foreach (var column in PayrollSheet.Columns.Where(column => column.Get(amounts) is null)) { column.Set(amounts, 0m); }
            return amounts;
        }));
    }

    [RelayCommand]
    private async Task ClearPayrollRowsAsync()
    {
        if (AnnualPay && SalaryRows.Count == 1 && !IsBusy)
        {
            SalaryRows[0].Replace(null);
            dirtyAnnual = true;
            await FlushAsync(true);
            return;
        }

        if (!await CanBatchAsync()) { return; }
        await ApplyBatchAsync(selectedMonths.ToDictionary(month => month, _ => new SalaryAmounts()));
    }

    public async Task PastePayrollAsync(string text)
    {
        if (IsBusy || AnnualPay || payrollJob is null || !await FlushAsync(true)) { return; }
        try
        {
            var parsed = PayrollSheet.ParsePaste(text, SalaryRows);
            await ApplyBatchAsync(parsed);
        }
        catch (TaxDataException error) { PayrollError = error.Message; }
    }

    private async Task<bool> CanBatchAsync()
    {
        if (IsBusy || AnnualPay || payrollJob is null || !await FlushAsync(true)) { return false; }
        if (selectedMonths.Count > 0) { return true; }
        PayrollError = "급여 표에서 적용할 월을 먼저 선택해 주세요.";
        return false;
    }

    private async Task ApplyBatchAsync(IReadOnlyDictionary<int, SalaryAmounts> amounts)
    {
        PayrollError = null;
        foreach (var row in SalaryRows.Where(row => amounts.ContainsKey(row.Month)))
        {
            row.Replace(amounts[row.Month]);
            dirtyMonths.Add(row.Month);
        }

        RefreshTotals();
        await FlushAsync(true);
    }

    private void ResetPayroll()
    {
        dirtyMonths.Clear();
        monthBaseline.Clear();
        dirtyAnnual = false;
        annualBaseline = null;
        selectedMonths = [];
        payrollJob = null;
        RequestedJob = null;
    }

    private async Task ReloadPayrollAsync()
    {
        if (!HasScope) { return; }
        payrollJob = Jobs.FirstOrDefault(job => job.Id == payrollJob?.Id) ?? Jobs.FirstOrDefault();
        RequestedJob = payrollJob;
        PayrollError = null;
        foreach (var row in SalaryRows) { row.Edited -= SalaryEdited; }
        dirtyMonths.Clear();
        dirtyAnnual = false;
        selectedMonths = [];
        monthBaseline.Clear();
        if (AnnualPay)
        {
            if (AnnualByJob)
            {
                annualBaseline = payrollJob is null ? null : worksheet.AnnualByJob.GetValueOrDefault(payrollJob.Id);
                SalaryRows = payrollJob is null ? [] : [new SalaryRow(0, annualBaseline)];
            }
            else
            {
                var annual = await repository.ListAsync<AnnualIncomeSummary>(Scope);
                annualBaseline = annual.FirstOrDefault(item => item.DataKind == kind)?.Amounts;
                SalaryRows = [new SalaryRow(0, annualBaseline)];
            }
        }
        else if (payrollJob is not null)
        {
            var months = (await repository.ListAsync<MonthlySalary>(Scope))
                .Where(item => item.EmploymentRecordId == payrollJob.Id && item.DataKind == kind)
                .ToDictionary(item => item.Month, item => item.Amounts);
            SalaryRows = Enumerable.Range(1, 12).Select(month =>
            {
                monthBaseline[month] = months.GetValueOrDefault(month);
                return new SalaryRow(month, monthBaseline[month]);
            }).ToArray();
        }
        else
        {
            SalaryRows = [];
        }

        foreach (var row in SalaryRows) { row.Edited += SalaryEdited; }
        foreach (var property in new[] { nameof(AnnualPay), nameof(MonthlyPay), nameof(HasPayrollTarget), nameof(PayrollCaption), nameof(ShowPerJobAnnualHint) })
        {
            OnPropertyChanged(property);
        }

        RefreshTotals();
    }

    private void SalaryEdited(object? sender, EventArgs args)
    {
        if (sender is not SalaryRow row) { return; }
        if (row.Month == 0) { dirtyAnnual = true; }
        else { dirtyMonths.Add(row.Month); }
        RefreshTotals();
        QueueSave();
    }

    private void RefreshTotals()
    {
        try
        {
            SalaryTotals = SalaryRows.Count == 0 ? [] :
                [new SalaryRow(0, PayrollSheet.Sum(SalaryRows.Select(row => (SalaryAmounts?)row.Amounts).ToArray(), false))];
        }
        catch (OverflowException)
        {
            PayrollError = "급여 합계가 표시 범위를 초과했습니다.";
            SalaryTotals = [];
        }
    }

    private async Task<bool> SavePayrollChangesAsync()
    {
        if (!dirtyAnnual && dirtyMonths.Count == 0) { return true; }
        SaveStatus = "급여 저장 중";
        var scope = Scope;
        var dataKind = kind;
        if (dirtyAnnual)
        {
            var before = annualBaseline;
            var after = Snapshot(SalaryRows.Single());
            var change = AnnualByJob && payrollJob is { } item
                ? new Change(() => PutAnnualJobAsync(item.Id, before), () => PutAnnualJobAsync(item.Id, after))
                : new Change(() => payroll.SaveAnnualAsync(scope, dataKind, before), () => payroll.SaveAnnualAsync(scope, dataKind, after));
            dirtyAnnual = false;
            try { await change.Redo(); }
            catch { dirtyAnnual = true; throw; }
            annualBaseline = after;
            Track(change);
        }
        else if (payrollJob is { } job)
        {
            var months = dirtyMonths.ToArray();
            var before = months.ToDictionary(month => month, month => monthBaseline.GetValueOrDefault(month));
            var after = months.ToDictionary(month => month, month => Snapshot(SalaryRows.Single(row => row.Month == month)));
            var change = new Change(() => payroll.SaveMonthsAsync(scope, job.Id, dataKind, before),
                () => payroll.SaveMonthsAsync(scope, job.Id, dataKind, after));
            dirtyMonths.Clear();
            try { await change.Redo(); }
            catch { dirtyMonths.UnionWith(months); throw; }
            foreach (var (month, data) in after) { monthBaseline[month] = data; }
            Track(change);
        }

        await RecalculateAsync();
        SaveStatus = dirtyAnnual || dirtyMonths.Count > 0 ? "저장 대기 중" : "급여 저장 완료";
        return !dirtyAnnual && dirtyMonths.Count == 0;
    }

    private static SalaryAmounts? Snapshot(SalaryRow row) => PayrollSheet.HasValues(row.Amounts) ? PayrollSheet.Copy(row.Amounts) : null;

    private async Task PutAnnualJobAsync(Guid jobId, SalaryAmounts? amounts)
    {
        var document = CopyDocument();
        document.AnnualPerJob = true;
        if (amounts is null) { document.AnnualByJob.Remove(jobId); }
        else { document.AnnualByJob[jobId] = amounts; }
        await StoreDocumentAsync(document);
    }
}
