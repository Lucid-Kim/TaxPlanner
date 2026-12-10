using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.ViewModels;

public sealed partial class WorkspaceViewModel
{
    private int analysisRequest;
    private AnnualSettlementInput? CurrentCalculationInput { get; set; }

    [ObservableProperty] private DashboardAnalysis? dashboard;
    [ObservableProperty] private SettlementBasis analysisBasis;
    [ObservableProperty] private IReadOnlyList<CalculationDetail> calculationSteps = [];
    [ObservableProperty] private string ruleVersions = "";
    [ObservableProperty] private string resultBasisNotice = "";
    [ObservableProperty] private IReadOnlyList<SavedSettlement> savedSettlements = [];
    [ObservableProperty] private SavedSettlement? selectedSnapshot;
    [ObservableProperty] private IReadOnlyList<CalculationDetail> snapshotSteps = [];
    [ObservableProperty] private IReadOnlyList<ComparisonLine> comparison = [];
    [ObservableProperty] private string comparisonBasis = "";

    public bool IsDashboardPage => HasScope && Page == "대시보드";
    public bool IsDetailPage => HasScope && Page == "예상 연말정산";
    public bool CanChooseBasis => HasScope && kind != DataKind.Simulated;
    public bool CanSaveSnapshot => HasScope && Result is not null && Dashboard is not null && !IsBusy;
    public bool IsRecorded => AnalysisBasis == SettlementBasis.Recorded;
    public bool IsForecast => AnalysisBasis == SettlementBasis.Forecast;
    public string AnalysisBasisLabel => kind == DataKind.Simulated ? "시뮬레이션 자료"
        : IsForecast ? "연말 예상 · 실제 급여 우선, 예상 급여 보완" : "현재 입력 · 실제로 입력한 급여";
    public string AnalysisBasisHint => IsForecast
        ? "연말까지의 급여 자료가 필요합니다. 공제는 현재 열어 둔 자료 구분을 사용합니다."
        : "현재 입력한 급여를 연 환산 없이 정산한 잠정치입니다. 공제는 현재 열어 둔 자료 구분을 사용합니다.";
    public IReadOnlyList<ResultLine> DashboardMetrics => Dashboard?.Totals.Lines()
        .Where(line => line.Label != "환급·납부 차액").Select(line => new ResultLine(line.Label, Money(line.Value), "")).ToArray() ?? [];

    partial void OnAnalysisBasisChanged(SettlementBasis value) => NotifyAnalysis();
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanSaveSnapshot));

    [RelayCommand]
    private Task ShowRecordedAsync() => SetBasisAsync(SettlementBasis.Recorded);

    [RelayCommand]
    private Task ShowForecastAsync() => SetBasisAsync(SettlementBasis.Forecast);

    private async Task SetBasisAsync(SettlementBasis value)
    {
        if (IsBusy || !CanChooseBasis || AnalysisBasis == value || !await FlushAsync(true)) { return; }
        await RunBusy(async () =>
        {
            var previous = AnalysisBasis;
            AnalysisBasis = value;
            try { await RecalculateAsync(); }
            catch
            {
                AnalysisBasis = previous;
                throw;
            }
        });
    }

    [RelayCommand]
    private async Task SaveSnapshotAsync()
    {
        if (!CanSaveSnapshot || !await FlushAsync(true) || Result is not { } result) { return; }
        await RunBusy(async () =>
        {
            await historyStore.SaveAsync(Scope, AnalysisBasis, result, CurrentCalculationInput);
            await ReloadHistoryAsync();
            SaveStatus = "현재 계산 결과를 스냅샷으로 저장했습니다.";
        });
    }

    private async Task ReloadHistoryAsync()
    {
        var oldId = SelectedSnapshot?.Record.Id;
        SavedSettlements = await historyStore.ListAsync(Scope);
        SelectedSnapshot = SavedSettlements.FirstOrDefault(item => item.Record.Id == oldId)
            ?? SavedSettlements.FirstOrDefault(item => item.Record.DataKind == kind);
        UpdateComparison();
    }

    partial void OnSelectedSnapshotChanged(SavedSettlement? value)
    {
        SnapshotSteps = value?.Detail is { } detail ? CalculationDetail.From(detail) : [];
        UpdateComparison();
    }

    private void UpdateComparison()
    {
        if (SelectedSnapshot is not { } before || Dashboard is not { } current)
        {
            Comparison = [];
            ComparisonBasis = "";
            return;
        }

        var different = before.Basis != AnalysisBasis || before.Record.DataKind != kind
            || before.IsFiled || (before.BaseVersion, before.IncomeRuleVersion, before.CreditRuleVersion)
                != (Result?.Selected?.Income?.Tax.AppliedTaxRuleVersion ?? Result?.Options.FirstOrDefault()?.Income?.Tax.AppliedTaxRuleVersion,
                Result?.Selected?.Income?.AppliedDeductionRuleVersion ?? Result?.Options.FirstOrDefault()?.Income?.AppliedDeductionRuleVersion,
                Result?.CreditRuleVersion);
        ComparisonBasis = different
            ? "현재 결과와 스냅샷의 급여 범위·자료 구분·규칙 버전을 확인해 주세요."
            : "같은 급여 범위·자료 구분·규칙 버전의 비교";
        Comparison = SettlementHistory.Compare(before.Totals, current.Totals).Select(row => new ComparisonLine(row.Label,
            Money(row.Before), Money(row.After), row.Difference is > 0m ? $"+{Money(row.Difference)}" : Money(row.Difference))).ToArray();
    }

    private void NotifyAnalysis()
    {
        foreach (var property in new[] { nameof(IsDashboardPage), nameof(IsDetailPage), nameof(CanChooseBasis),
            nameof(IsRecorded), nameof(IsForecast), nameof(AnalysisBasisLabel), nameof(AnalysisBasisHint),
            nameof(CanSaveSnapshot), nameof(DashboardMetrics) })
        {
            OnPropertyChanged(property);
        }
    }
}

public sealed record ComparisonLine(string Label, string Previous, string Current, string Change);
