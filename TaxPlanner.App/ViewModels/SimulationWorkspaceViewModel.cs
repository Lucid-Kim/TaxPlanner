using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;
using static TaxPlanner.App.ViewModels.WorkspaceViewModel;

namespace TaxPlanner.App.ViewModels;

public sealed record OpportunityLine(DeductionOpportunity Opportunity)
{
    public string Label => Opportunity.Label;
    public string Input => Money(Opportunity.InputAmount);
    public string Applied => Money(Opportunity.AppliedAmount);
    public string Limit => Money(Opportunity.Limit);
    public string Remaining => Money(Opportunity.Remaining);
    public string Eligibility => Opportunity.Eligibility switch
    {
        EligibilityStatus.Eligible => Opportunity.AppliedAmount > 0m ? "공제 적용"
            : Opportunity.InputAmount == 0m ? "입력 0원" : "자격 확인됨",
        EligibilityStatus.Ineligible => "공제 제외",
        _ => Opportunity.InputAmount is null ? "입력·자격 확인 필요" : "자격 확인 필요",
    };
    public string LimitStatus => Opportunity.LimitState switch
    {
        DeductionLimitState.Available => "잔여 한도 있음",
        DeductionLimitState.Reached => "한도 도달",
        DeductionLimitState.Exceeded => "한도 초과",
        DeductionLimitState.ItemSpecific => "항목별 기준 적용",
        _ => "한도 확인 대기",
    };
}

public sealed record ScenarioComparisonLine(string Name, string Before, string After, string RefundChange, string TaxSavings,
    string Outflow, string NetBurden, string Basis, string State);

public sealed partial class SimulationWorkspaceViewModel(SimulationStore store, SimulationService service) : ObservableObject
{
    private TaxYearScope? scope;
    private SimulationBaseline? live;
    private SimulationBaseline? basis;
    private Guid? activeId;
    private SimulationLine? editing;
    private CancellationTokenSource? previewDelay;
    private int previewVersion;
    private bool inOperation;
    private bool active;

    [ObservableProperty] private string scenarioName = "새 시나리오";
    [ObservableProperty] private SimulationKindOption? newKind = SimulationEditor.Kinds[0];
    [ObservableProperty] private SavedScenario? selectedSaved;
    [ObservableProperty] private SimulationLine? selectedLine;
    [ObservableProperty] private IReadOnlyList<SavedScenario> saved = [];
    [ObservableProperty] private IReadOnlyList<FieldEditor> fields = [];
    [ObservableProperty] private string status = "대시보드에서 기준에 사용할 귀속연도를 열어 주세요.";
    [ObservableProperty] private string? editError;
    [ObservableProperty] private SimulationResult? result;
    [ObservableProperty] private IReadOnlyList<ResultLine> summary = [];
    [ObservableProperty] private IReadOnlyList<ComparisonLine> taxLines = [];
    [ObservableProperty] private IReadOnlyList<OpportunityLine> opportunities = [];
    [ObservableProperty] private IReadOnlyList<OpportunityLine> beforeOpportunities = [];
    [ObservableProperty] private IReadOnlyList<CalculationDetail> steps = [];
    [ObservableProperty] private IReadOnlyList<ScenarioComparisonLine> comparisons = [];
    [ObservableProperty] private string comparisonNote = "";
    [ObservableProperty] private AnalysisChart? taxChart;
    [ObservableProperty] private string basisCaption = "기준 자료 미확인";
    [ObservableProperty] private string ruleNotice = "";
    [ObservableProperty] private bool hasPensionChange;

    public ObservableCollection<SimulationLine> Lines { get; } = [];
    public IReadOnlyList<SimulationKindOption> Kinds => SimulationEditor.Kinds;
    public bool CanEdit => basis is not null && scope.HasValue;
    public bool HasEditor => editing is not null;
    public bool HasResult => Result?.After is not null;
    public IReadOnlyList<TaxPlanner.Core.Rules.TaxRuleSource> RetirementSources => DeductionOpportunityAnalyzer.RetirementSources;

    public async Task SetContextAsync(TaxYearScope? nextScope, SimulationBaseline? current)
    {
        live = current;
        if (scope == nextScope)
        {
            if (activeId is null && Lines.Count == 0 && editing is null)
            {
                ChangeBasis(live);
                QueuePreview();
            }
            return;
        }

        scope = nextScope;
        Saved = [];
        SelectedSaved = null;
        Start(null, "새 시나리오", live, []);
        Status = live is null ? "대시보드에서 기준 급여와 공제 자료를 확인해 주세요." : "가상 변경을 추가하면 기준과 비교합니다.";
        if (nextScope is not { } selected) { return; }
        try { await ReloadAsync(selected); }
        catch (Exception) { Status = "현재 범위에서 저장된 시나리오를 읽지 못했습니다."; }
    }

    public void SetActive(bool value)
    {
        if (active == value) { return; }
        active = value;
        if (active && CaptureEditor()) { QueuePreview(); }
        else { StopPreview(); }
    }

    [RelayCommand]
    private void NewScenario()
    {
        if (inOperation || live is null)
        {
            Status = "대시보드에서 사용 가능한 기준 자료를 먼저 확인해 주세요.";
            return;
        }

        Start(null, "새 시나리오", live, []);
        Status = "현재 대시보드 입력을 기준으로 새 시나리오를 시작했습니다.";
    }

    [RelayCommand]
    private void OpenScenario()
    {
        if (inOperation || SelectedSaved is not { } entry) { return; }
        if (entry.Baseline is not { } baseline || entry.Input is not { } input)
        {
            Status = "이 기록의 저장 형식을 읽을 수 없습니다. 기존 기록은 보존되어 있습니다.";
            return;
        }

        Start(entry.Record.Id, entry.Record.Title, baseline, input.Changes);
        Status = "저장 당시 기준과 가상 변경을 열었습니다.";
    }

    [RelayCommand]
    private async Task SaveScenarioAsync()
    {
        if (inOperation || scope is not { } target || basis is not { } baseline || !CaptureEditor()) { return; }
        StopPreview();
        var preview = await EvaluateAsync();
        if (scope != target || basis != baseline || preview?.After is null)
        {
            if (scope == target) { Status = "가상 변경을 저장하려면 입력 오류를 먼저 확인해 주세요."; }
            return;
        }

        await ManageAsync(async () =>
        {
            var row = await store.SaveAsync(target, activeId, ScenarioName, baseline, CaptureInput());
            if (scope != target) { return; }
            activeId = row.Record.Id;
            ScenarioName = row.Record.Title;
            await ReloadAsync(target, row.Record.Id);
            Status = "시나리오와 기준 입력을 저장했습니다.";
        });
    }

    [RelayCommand]
    private async Task DuplicateScenarioAsync()
    {
        if (scope is not { } target || SelectedSaved is not { Baseline: { } baseline, Input: { } input } original) { return; }
        await ManageAsync(async () =>
        {
            var title = original.Record.Title[..Math.Min(original.Record.Title.Length, 96)] + " 복사본";
            var row = await store.SaveAsync(target, null, title, baseline, input);
            if (scope != target) { return; }
            await ReloadAsync(target, row.Record.Id);
            Start(row.Record.Id, row.Record.Title, baseline, input.Changes);
            Status = "별도의 시나리오로 복제했습니다.";
        });
    }

    [RelayCommand]
    private async Task DeleteScenarioAsync()
    {
        if (scope is not { } target || SelectedSaved is not { } entry) { return; }
        await ManageAsync(async () =>
        {
            if (!await store.DeleteAsync(target, entry.Record.Id))
            {
                throw new TaxDataException("삭제할 시나리오를 찾을 수 없습니다.");
            }

            if (scope != target) { return; }
            if (activeId == entry.Record.Id) { Start(null, "새 시나리오", live, []); }
            await ReloadAsync(target);
            Comparisons = [];
            ComparisonNote = "";
            Status = "선택한 시나리오를 삭제했습니다.";
        });
    }

    [RelayCommand]
    private void ResetScenario()
    {
        if (!CanEdit || inOperation) { return; }
        Start(activeId, ScenarioName, basis, []);
        Status = "가상 변경을 초기화했습니다. 저장하면 수정 내용이 기록됩니다.";
    }

    [RelayCommand]
    private void AddLine()
    {
        if (!CanEdit || inOperation || NewKind is not { } kind || !CaptureEditor()) { return; }
        var line = new SimulationLine(new(Guid.NewGuid(), kind.Kind));
        Lines.Add(line);
        SelectedLine = line;
        OpenEditor(line);
        EditorChanged(this, new(nameof(FieldEditor.Value)));
    }

    [RelayCommand]
    private void EditLine()
    {
        if (!CanEdit || inOperation || SelectedLine is not { } line || !CaptureEditor()) { return; }
        OpenEditor(line);
    }

    [RelayCommand]
    private void DeleteLine()
    {
        if (inOperation || SelectedLine is not { } line || editing != line && !CaptureEditor()) { return; }
        if (editing == line) { CloseEditor(); }
        Lines.Remove(line);
        SelectedLine = null;
        EditError = null;
        ClearResult();
        QueuePreview();
    }

    public async Task CompareAsync(IReadOnlyList<SavedScenario> selected)
    {
        if (scope is not { } target) { return; }
        var candidates = selected.Where(row => row.Baseline is not null && row.Input is not null
            && row.Record.UserId == target.UserId && row.Record.TaxYear == target.TaxYear).DistinctBy(row => row.Record.Id).ToArray();
        if (candidates.Length < 2)
        {
            Status = "비교할 저장 시나리오를 두 개 이상 선택해 주세요.";
            return;
        }

        await ManageAsync(async () =>
        {
            var compared = await Task.Run(() => candidates.Select(row =>
            {
                var result = service.Calculate(row.Baseline!.Income, row.Input!);
                var values = result.Comparison;
                return new ScenarioComparisonLine(row.Record.Title, Money(values.BeforeDecidedTax),
                    Money(values.AfterDecidedTax), Signed(values.RefundIncrease), Signed(values.TaxSavings),
                    Signed(values.CashFlow?.Total), Signed(values.NetBurden), row.Baseline.Label,
                    result.IsComplete
                        ? row.Baseline.RuleVersions == SimulationBaseline.Versions(result.Before) ? "계산 완료" : "세법 버전 변경"
                        : "계산 불완전");
            }).ToArray());
            if (scope != target) { return; }
            Comparisons = compared;
            var same = candidates.Select(row => SimulationStore.BaselineKey(row.Baseline!)).Distinct(StringComparer.Ordinal).Count() == 1;
            ComparisonNote = same ? "같은 기준 자료의 가상 변경 비교입니다." : "시나리오마다 저장 당시 기준이 다릅니다. 각각의 기준 대비 차이를 확인해 주세요.";
            Status = $"{compared.Length}개 시나리오를 비교했습니다.";
        });
    }

    private void Start(Guid? id, string name, SimulationBaseline? source, IReadOnlyList<SimulationChange> changes)
    {
        CloseEditor();
        activeId = id;
        ScenarioName = name;
        ChangeBasis(source);
        Lines.Clear();
        foreach (var change in changes) { Lines.Add(new SimulationLine(change)); }
        Comparisons = [];
        ComparisonNote = "";
        SelectedLine = null;
        EditError = null;
        QueuePreview();
    }

    private void ChangeBasis(SimulationBaseline? value)
    {
        basis = value;
        BasisCaption = value?.Label ?? "기준 자료 미확인";
        OnPropertyChanged(nameof(CanEdit));
    }

    private async Task ReloadAsync(TaxYearScope target, Guid? select = null)
    {
        var rows = await store.ListAsync(target);
        if (scope != target) { return; }
        Saved = rows;
        SelectedSaved = rows.FirstOrDefault(row => row.Record.Id == select);
    }

    private void OpenEditor(SimulationLine line)
    {
        CloseEditor();
        editing = line;
        Fields = SimulationEditor.Create(line.Change, basis!, Lines);
        SetVisibility();
        foreach (var field in Fields) { field.PropertyChanged += EditorChanged; }
        OnPropertyChanged(nameof(HasEditor));
    }

    private void CloseEditor()
    {
        foreach (var field in Fields) { field.PropertyChanged -= EditorChanged; }
        Fields = [];
        editing = null;
        OnPropertyChanged(nameof(HasEditor));
    }

    private void SetVisibility()
    {
        foreach (var field in Fields.Where(field => field.Field.DependsOn is not null))
        {
            var source = Fields.FirstOrDefault(item => item.Field.Key == field.Field.DependsOn);
            field.Visible = field.Field.ShowWhen?.Split('|').Contains(source?.Value) == true;
        }
    }

    private void EditorChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(FieldEditor.Value)) { return; }
        SetVisibility();
        if (CaptureEditor()) { QueuePreview(); }
        else
        {
            StopPreview();
            ClearResult();
        }
    }

    private bool CaptureEditor()
    {
        if (editing is not { } row || basis is null) { return true; }
        var data = EntryData.New();
        bool valid = true;
        foreach (var field in Fields)
        {
            if (!field.Normalize(out var parsed)) { valid = false; }
            if (parsed is not null) { data.Values.Add(field.Field.Key, parsed); }
        }

        EditError = valid ? null : "표시된 변경 입력을 확인해 주세요.";
        if (!valid) { return false; }
        row.Change = SimulationEditor.ToChange(row.Change.Id, row.Change.Kind, data, basis);
        return true;
    }

    private SimulationInput CaptureInput() => new(Lines.Select(row => row.Change).ToArray());

    private void QueuePreview()
    {
        StopPreview();
        if (basis is null) { ClearResult(); return; }
        if (!active) { return; }
        previewDelay = new CancellationTokenSource();
        _ = PreviewSoonAsync(previewDelay.Token);
    }

    private void StopPreview()
    {
        previewVersion++;
        previewDelay?.Cancel();
        previewDelay?.Dispose();
        previewDelay = null;
    }

    private async Task PreviewSoonAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(190, token);
            await EvaluateAsync(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!token.IsCancellationRequested) { Status = "기준 자료를 확인한 뒤 시나리오를 다시 계산해 주세요."; }
        }
    }

    private async Task<SimulationResult?> EvaluateAsync(CancellationToken token = default)
    {
        if (basis is not { } source) { return null; }
        var current = ++previewVersion;
        var input = CaptureInput();
        var output = await Task.Run(() => service.Calculate(source.Income, input), token);
        if (current != previewVersion || token.IsCancellationRequested) { return null; }
        Display(output, source, input);
        return output;
    }

    private void Display(SimulationResult output, SimulationBaseline source, SimulationInput input)
    {
        Result = output;
        HasPensionChange = input.Changes.Any(change => change.Kind is SimulationChangeKind.PensionSavings or SimulationChangeKind.RetirementPension);
        var expectedRules = SimulationBaseline.Versions(output.Before);
        RuleNotice = source.RuleVersions == expectedRules ? expectedRules
            : $"저장 당시 {source.RuleVersions} · 현재 계산 {expectedRules}";
        var numbers = output.Comparison;
        Summary =
        [
            new("환급 증가·추가 납부 감소", Signed(numbers.RefundIncrease), "기납부세액을 포함한 정산 차이"),
            new("결정세액 감소", Signed(numbers.TaxSavings), "국세와 지방소득세 자체의 차이"),
            new("추가 소비성 지출", Signed(numbers.CashFlow?.Spending), "카드·월세·보전 후 의료비·기부금"),
            new("추가 저축·납입", Signed(numbers.CashFlow?.Deposits), "연금계좌 및 주택청약 납입"),
            new("추가 자금 유출 합계", Signed(numbers.CashFlow?.Total), "소비성 지출과 저축·납입 합계"),
            new("세액 반영 후 실질 부담", Signed(numbers.NetBurden), "추가 자금 유출 − 결정세액 감소"),
            new("자금 유출 대비 절세 효과", numbers.SavingsPerOutflow?.ToString("0.##%") ?? "—",
                "양수의 추가 유출이 있을 때 전체 시나리오의 세액 차이를 사용합니다."),
        ];
        var before = ResultTotals.From(output.Before);
        var after = output.After is null ? new ResultTotals(null, null, null, null, null, null, null, null) : ResultTotals.From(output.After);
        TaxLines = SettlementHistory.Compare(before, after).Select(change =>
            new ComparisonLine(change.Label, Money(change.Before), Money(change.After), Signed(change.Difference))).ToArray();
        Opportunities = output.Opportunities.Select(item => new OpportunityLine(item)).ToArray();
        BeforeOpportunities = output.BeforeOpportunities.Select(item => new OpportunityLine(item)).ToArray();
        Steps = output.After is { } alternative ? CalculationDetail.From(alternative) : [];
        TaxChart = new("결정세액과 정산 차액", "정산 차액은 양수 환급, 음수 추가 납부입니다.",
            ["결정세액", "환급·납부"], [new("기준", [numbers.BeforeDecidedTax, numbers.BeforeBalance]),
                new("변경", [numbers.AfterDecidedTax, numbers.AfterBalance])]);
        OnPropertyChanged(nameof(HasResult));
    }

    private void ClearResult()
    {
        Result = null;
        TaxChart = null;
        Summary = [];
        TaxLines = [];
        Opportunities = [];
        BeforeOpportunities = [];
        Steps = [];
        HasPensionChange = false;
        RuleNotice = "";
        OnPropertyChanged(nameof(HasResult));
    }

    private async Task ManageAsync(Func<Task> action)
    {
        if (inOperation) { return; }
        inOperation = true;
        try { await action(); }
        catch (TaxDataException error) { Status = error.Message; }
        catch (Exception) { Status = "시나리오를 처리하지 못했습니다. 저장된 자료는 다시 열어 확인할 수 있습니다."; }
        finally { inOperation = false; }
    }

    private static string Signed(decimal? value) => value is > 0m ? $"+{Money(value)}" : Money(value);
}
