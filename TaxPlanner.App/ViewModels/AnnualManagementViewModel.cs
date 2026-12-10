using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.App.ViewModels;

public sealed partial class AnnualManagementViewModel(ITaxDataRepository repository, TaxYearService years,
    TaxRuleVersionManager versions, SettlementHistory history, AnnualComparisonService comparison) : ObservableObject
{
    private TaxYearScope? scope;
    public Func<int?, Task>? RefreshWorkspace { private get; set; }
    public string? PreparedVersion => PreparedPackage?.Version;
    private TaxRulePackage? PreparedPackage { get; set; }

    [ObservableProperty] private bool busy;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private IReadOnlyList<int> priorYears = [];
    [ObservableProperty] private int? copyYear;
    [ObservableProperty] private string newYear = "";
    [ObservableProperty] private IReadOnlyList<TaxRuleRelease> releases = [];
    [ObservableProperty] private TaxRuleRelease? selectedRelease;
    [ObservableProperty] private string activeVersion = "";
    [ObservableProperty] private IReadOnlyList<string> releaseDetails = [];
    [ObservableProperty] private IReadOnlyList<string> changeHistory = [];
    [ObservableProperty] private IReadOnlyList<SavedSettlement> records = [];
    [ObservableProperty] private SavedSettlement? before;
    [ObservableProperty] private SavedSettlement? after;
    [ObservableProperty] private IReadOnlyList<ComparisonLine> lines = [];
    [ObservableProperty] private string comparisonCaption = "";
    [ObservableProperty] private string filedGross = "";
    [ObservableProperty] private string filedPrepaidIncome = "";
    [ObservableProperty] private string filedPrepaidLocal = "";
    [ObservableProperty] private string filedDecidedIncome = "";
    [ObservableProperty] private string filedDecidedLocal = "";
    [ObservableProperty] private string filedDeductions = "";
    [ObservableProperty] private string filedCredits = "";
    [ObservableProperty] private string filedBalance = "";
    [ObservableProperty] private SavedSettlement? correction;

    public async Task SetContextAsync(TaxYearScope selected)
    {
        if (scope != selected)
        {
            scope = selected;
            NewYear = (selected.TaxYear + 1).ToString(CultureInfo.InvariantCulture);
            ClearFiled();
            Lines = [];
            ComparisonCaption = "";
        }
        await ReloadAsync(selected);
    }

    private async Task ReloadAsync(TaxYearScope selected)
    {
        var available = await repository.ListYearsAsync(selected.UserId);
        PriorYears = available.Select(row => row.TaxYear).OrderDescending().ToArray();
        CopyYear = PriorYears.FirstOrDefault(year => year <= selected.TaxYear) is var newest && newest != 0 ? newest : null;
        Releases = versions.Catalog.Where(release => release.TaxYear == selected.TaxYear).ToArray();
        var current = available.SingleOrDefault(row => row.TaxYear == selected.TaxYear);
        SelectedRelease = Releases.FirstOrDefault(row => row.Version == current?.TaxRuleVersion) ?? TaxRuleVersionManager.InitialVersion(Releases);
        ActiveVersion = current?.TaxRuleVersion is { } selectedVersion ? $"선택한 세법 · {selectedVersion}"
            : SelectedRelease is { } release ? $"기본 세법 · {release.Caption}" : "배포된 세법 없음";
        ChangeHistory = (await versions.ChangesAsync(selected)).OrderByDescending(row => row.ChangedAtUtc)
            .Select(row => $"{row.ChangedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} · {row.PreviousVersion ?? "기본값"} → {row.SelectedVersion}").ToArray();

        var previousId = Before?.Record.Id;
        var afterId = After?.Record.Id;
        var lists = await Task.WhenAll(PriorYears.Select(year => history.ListAsync(new TaxYearScope(selected.UserId, year))));
        Records = lists.SelectMany(items => items).ToArray();
        After = Records.FirstOrDefault(row => row.Record.Id == afterId) ?? Records.FirstOrDefault(row => row.Record.TaxYear == selected.TaxYear);
        Before = Records.FirstOrDefault(row => row.Record.Id == previousId) ?? Records.FirstOrDefault(row => row.Record.TaxYear < selected.TaxYear);
    }

    partial void OnSelectedReleaseChanged(TaxRuleRelease? value)
    {
        PreparedPackage = null;
        ReleaseDetails = value is null ? [] : [$"적용기간 {value.EffectiveFrom:yyyy-MM-dd}~{value.EffectiveThrough:yyyy-MM-dd} · 배포 {value.PublishedOn:yyyy-MM-dd}", .. value.Changes];
        if (value is not null)
        {
            try
            {
                var rules = new TaxRuleValidator().Validate(versions.Load(value));
                var sources = rules.Basic.ProgressiveTax.Sources.Select(item => $"{item.Provision} · {item.Url}");
                var brackets = string.Join(" · ", rules.Basic.ProgressiveTax.Brackets.Select(row =>
                    $"{(row.UpperBound is decimal amount ? WorkspaceViewModel.Money(amount) + " 이하" : "최고 구간")} {row.Rate:P0}"));
                ReleaseDetails = [.. ReleaseDetails, $"근로소득공제 한도 {WorkspaceViewModel.Money(rules.Basic.EmploymentIncomeDeduction.Limit)} · 종합한도 {WorkspaceViewModel.Money(rules.Basic.IncomeDeductionLimit.Limit)}",
                    brackets, .. sources];
            }
            catch (Exception error) when (error is TaxRuleValidationException or IOException or UnauthorizedAccessException)
            { ReleaseDetails = [.. ReleaseDetails, "배포 파일의 무결성을 확인해 주세요."]; }
        }
    }

    public Task InspectRulesAsync(string path) => RunAsync(async selected =>
    {
        var package = await versions.InspectExternalAsync(path);
        if (package.TaxYear != selected.TaxYear) { throw new TaxDataException("외부 파일과 현재 귀속연도가 일치하지 않습니다."); }
        SelectedRelease = Releases.First(row => row.Version == package.Version);
        PreparedPackage = package;
        Status = "공식 배포 목록과 일치합니다. 세법 적용을 확인해 주세요.";
    });

    public Task ApplyConfirmedAsync() => RunAsync(async selected =>
    {
        var release = SelectedRelease ?? throw new TaxDataException("적용할 세법 버전을 선택해 주세요.");
        await versions.SelectAsync(selected, PreparedPackage ?? versions.Load(release));
        if (RefreshWorkspace is not null) { await RefreshWorkspace(null); }
        await ReloadAsync(selected);
        Status = "선택한 귀속연도에 세법 버전을 적용했습니다.";
    });

    [RelayCommand]
    private Task CreateYearAsync() => RunAsync(async selected =>
    {
        if (!int.TryParse(NewYear, NumberStyles.None, CultureInfo.InvariantCulture, out var target))
            throw new TaxDataException("새 귀속연도를 올바르게 입력해 주세요.");
        await years.CreateAsync(selected.UserId, target, CopyYear);
        if (RefreshWorkspace is not null) { await RefreshWorkspace(target); }
        Status = $"{target}년 귀속 기록을 만들었습니다.";
    });

    [RelayCommand]
    private Task CompareAsync() => RunAsync(_ =>
    {
        if (Before is null || After is null) { throw new TaxDataException("비교할 기록 두 개를 선택해 주세요."); }
        Display(comparison.Compare(Before, After));
        return Task.CompletedTask;
    });

    [RelayCommand]
    private Task CompareRulesAsync() => RunAsync(async _ =>
    {
        if (After is null || SelectedRelease is null) { throw new TaxDataException("재현할 기록과 비교 세법 버전을 선택해 주세요."); }
        var snapshot = After;
        var rules = PreparedPackage ?? versions.Load(SelectedRelease);
        Display(await Task.Run(() => comparison.CompareRules(snapshot, rules)));
    });

    [RelayCommand]
    private Task ReplayAsync() => RunAsync(async _ =>
    {
        var record = After ?? throw new TaxDataException("재현할 기록을 선택해 주세요.");
        var result = await Task.Run(() => history.Replay(record));
        var totals = ResultTotals.From(result);
        var basis = totals == record.Totals ? "저장한 입력과 세법으로 재계산한 금액이 일치합니다."
            : "저장한 금액과 현재 엔진의 재계산 금액에 차이가 있습니다. 당시 기록은 보관됩니다.";
        Display(new(SettlementHistory.Compare(record.Totals, totals),
            new("실효세율", record.Totals.EffectiveTaxRate, totals.EffectiveTaxRate), basis));
    });

    [RelayCommand]
    private void PrepareCorrection()
    {
        if (scope is not { } selected || After is not { IsFiled: true } record || record.Record.TaxYear != selected.TaxYear)
        { Status = "현재 열린 귀속연도의 실제 정산 기록을 선택해 주세요."; return; }
        Correction = record;
        FiledGross = Text(record.Totals.Gross);
        FiledPrepaidIncome = Text(record.Record.WithheldIncomeTax);
        FiledPrepaidLocal = Text(record.Record.WithheldLocalIncomeTax);
        FiledDecidedIncome = Text(record.Record.DeterminedIncomeTax);
        FiledDecidedLocal = Text(record.Record.DeterminedLocalIncomeTax);
        FiledDeductions = Text(record.Totals.IncomeDeductions);
        FiledCredits = Text(record.Totals.Credits);
        FiledBalance = Text(record.Totals.Balance);
        Status = "수정값을 새 정정 기록으로 저장할 수 있습니다.";
    }

    [RelayCommand]
    private async Task SaveFiledAsync() => await RunAsync(async selected =>
    {
        decimal? balance = null;
        if (!string.IsNullOrWhiteSpace(FiledBalance))
        {
            if (!decimal.TryParse(FiledBalance, NumberStyles.Number, CultureInfo.GetCultureInfo("ko-KR"), out var value))
                throw new TaxDataException("실제 환급은 양수, 추가 납부는 음수로 입력해 주세요.");
            balance = value;
        }
        await history.SaveFiledAsync(selected, new(Required(FiledGross, "총급여"), Required(FiledPrepaidIncome, "기납부 소득세"),
            Required(FiledPrepaidLocal, "기납부 지방소득세"), Required(FiledDecidedIncome, "결정소득세"),
            Required(FiledDecidedLocal, "결정지방소득세"), Optional(FiledDeductions, "소득공제"), Optional(FiledCredits, "세액공제"), balance),
            Correction?.Record.Id);
        ClearFiled();
        await ReloadAsync(selected);
        Status = "실제 정산 기록을 보관했습니다.";
    });

    [RelayCommand]
    private void ClearFiled()
    {
        Correction = null;
        FiledGross = FiledPrepaidIncome = FiledPrepaidLocal = FiledDecidedIncome = FiledDecidedLocal = "";
        FiledDeductions = FiledCredits = FiledBalance = "";
    }

    private void Display(AnnualComparison value)
    {
        ComparisonCaption = value.Basis;
        Lines = [.. value.Amounts.Select(row => new ComparisonLine(row.Label, WorkspaceViewModel.Money(row.Before),
            WorkspaceViewModel.Money(row.After), WorkspaceViewModel.Money(row.Difference))),
            new(value.EffectiveRate.Label, Rate(value.EffectiveRate.Before), Rate(value.EffectiveRate.After),
                value.EffectiveRate.Difference is decimal rate ? $"{rate * 100m:N2}%p" : "—")];
    }

    private async Task RunAsync(Func<TaxYearScope, Task> action)
    {
        if (Busy || scope is not { } selected) { return; }
        Busy = true;
        try { await action(selected); }
        catch (TaxDataException error) { Status = error.Message; }
        catch (TaxRuleValidationException error) { Status = error.Message; }
        catch (Exception) { Status = "연도 기록 또는 세법 파일을 처리하지 못했습니다."; }
        finally { Busy = false; }
    }

    private static string Rate(decimal? value) => value is decimal rate ? rate.ToString("P2", CultureInfo.GetCultureInfo("ko-KR")) : "—";
    private static string Text(decimal? value) => value is decimal amount ? FieldEditor.Format(amount) : "";
    private static decimal Required(string value, string label) => Optional(value, label)
        ?? throw new TaxDataException($"{label}을 입력해 주세요. 0원은 0으로 입력합니다.");
    private static decimal? Optional(string value, string label) => FieldEditor.TryMoney(value, out var amount) ? amount
        : throw new TaxDataException($"{label}에 0원 이상의 금액을 입력해 주세요.");
}
