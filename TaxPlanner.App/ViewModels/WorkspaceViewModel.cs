using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;
using static TaxPlanner.App.Services.WorksheetStore;

namespace TaxPlanner.App.ViewModels;

public sealed record KindOption(DataKind Kind, string Label);
public sealed record EntryListItem(EntryData Record, string Label, string Detail);
public sealed record ResultLine(string Label, string Value, string Description);

public sealed partial class WorkspaceViewModel(ITaxDataRepository repository, IPayrollEditor payroll,
    WorksheetStore store, SettlementProjection projection, SettlementHistory? history = null,
    SimulationWorkspaceViewModel? simulation = null, HouseholdWorkspaceViewModel? household = null,
    ImportWorkspaceViewModel? import = null, TaxRuleVersionManager? versionManager = null,
    AnnualManagementViewModel? annualManagement = null, BackupManagementViewModel? backupManagement = null) : ObservableObject
{
    private readonly SettlementHistory historyStore = history ?? new SettlementHistory(repository);
    public SimulationWorkspaceViewModel Simulation { get; } = simulation ?? new(new SimulationStore(repository), new SimulationService());
    public HouseholdWorkspaceViewModel? Household { get; } = household;
    public ImportWorkspaceViewModel? Import { get; } = import;
    public AnnualManagementViewModel? AnnualManagement { get; } = annualManagement;
    public BackupManagementViewModel? BackupManagement { get; } = backupManagement;
    private readonly SemaphoreSlim writeGate = new(1, 1);
    private readonly Stack<Change> undo = new();
    private readonly Stack<Change> redo = new();
    private CancellationTokenSource? debounce;
    private UserProfile? user;
    private TaxYearProfile? year;
    private DataKind kind;
    private WorksheetDocument worksheet = new();
    private SettlementWorksheet? worksheetRecord;
    private EntryData? draft;
    private bool isNew;
    private bool formDirty;
    private bool updatingFields;
    private int editVersion;

    [ObservableProperty] private IReadOnlyList<UserProfile> users = [];
    [ObservableProperty] private UserProfile? requestedUser;
    [ObservableProperty] private string requestedYear = DateTime.Today.Year.ToString();
    [ObservableProperty] private DataKind requestedKind;
    [ObservableProperty] private string newUserName = "";
    [ObservableProperty] private IReadOnlyList<TaxYearProfile> knownYears = [];
    [ObservableProperty] private string page = "대시보드";
    [ObservableProperty] private EntrySection? activeSection;
    [ObservableProperty] private IReadOnlyList<FieldEditor> fields = [];
    [ObservableProperty] private IReadOnlyList<EntryListItem> entries = [];
    [ObservableProperty] private EntryListItem? selectedEntry;
    [ObservableProperty] private string saveStatus = "입력 대기";
    [ObservableProperty] private string? formError;
    [ObservableProperty] private FieldEditor? firstInvalidField;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private IReadOnlyList<EmploymentRecord> jobs = [];
    [ObservableProperty] private IReadOnlyList<FamilyMember> family = [];
    [ObservableProperty] private AnnualSettlementResult? result;
    [ObservableProperty] private IReadOnlyList<ResultLine> resultValues = [];
    [ObservableProperty] private IReadOnlyList<ResultLine> resultReasons = [];
    [ObservableProperty] private IReadOnlyList<string> warnings = [];
    [ObservableProperty] private string balanceCaption = "입력을 확인해 주세요";
    [ObservableProperty] private string balanceValue = "—";

    public IReadOnlyList<KindOption> Kinds { get; } =
    [
        new(DataKind.Actual, "실제"), new(DataKind.Estimated, "예상"), new(DataKind.Simulated, "시뮬레이션"),
    ];

    public bool HasScope => user is not null && year is not null;
    public bool IsSetup => !HasScope;
    public string ScopeCaption => HasScope
        ? $"{user!.DisplayName}  ·  {year!.TaxYear}년 귀속  ·  {Kinds.Single(option => option.Kind == kind).Label}"
        : "사용자와 귀속연도를 선택하세요";
    public IReadOnlyList<EntrySection> Sections => SettlementSections.ForPage(Page);
    public bool IsEntryPage => HasScope && Sections.Count > 0;
    public bool IsPayrollPage => HasScope && Page == "급여 관리";
    public bool IsResultPage => HasScope && Page is "대시보드" or "예상 연말정산";
    public bool IsHistoryPage => HasScope && Page == "연도별 기록";
    public bool IsPreferencesPage => Page == "환경 설정";
    public bool DataManagementBusy => Import?.Busy == true || AnnualManagement?.Busy == true || BackupManagement?.Busy == true;
    public bool IsHouseholdPage => HasScope && Page == "부부 통합 분석";
    public bool IsImportPage => HasScope && Page == "자료 불러오기";
    public bool IsSimulationPage => HasScope && Page == "절세 시뮬레이션";
    public bool HasEditor => draft is not null;
    public bool CanManageEntries => ActiveSection is { Single: false };
    public bool ShowReview => ActiveSection?.NeedsReview == true;
    public bool IsReviewed => ActiveSection is { } section && worksheet.Reviewed.Contains(section.Key);
    public bool CanSetZero => ActiveSection?.Key is "housing" or "rental" or "mortgage" or "rent" or "pension" or "publicPension";
    public bool HasLegacy => LegacyEntries.Count > 0;
    public IReadOnlyList<EntryListItem> LegacyEntries =>
        (ActiveSection?.Key switch
        {
            "housing" or "rental" or "mortgage" or "rent" => worksheet.List("legacyHousing"),
            "pension" => worksheet.List("legacyPension"),
            "sme" or "otherReduction" or "otherIncome" => worksheet.List("legacyReduction"),
            _ => [],
        }).Select(item => new EntryListItem(item, item.Text("legacy") ?? "기존 항목", Money(item.Money("amount")))).ToArray();
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    public event EventHandler? FocusError;
    public event EventHandler? OpenBasicInformation;
    internal Func<bool>? CommitPayrollEditor { get; set; }

    public async Task InitializeAsync()
    {
        Users = await repository.ListUsersAsync();
        RequestedUser = Users.FirstOrDefault();
        if (RequestedUser is { } initial)
        {
            KnownYears = await repository.ListYearsAsync(initial.Id);
            if (KnownYears.FirstOrDefault() is { } recent)
            {
                RequestedYear = recent.TaxYear.ToString();
                try { await LoadScopeAsync(initial, recent, DataKind.Actual); }
                catch (TaxDataException error) { SaveStatus = error.Message; }
            }
        }
    }

    public async Task<bool> NavigateAsync(string title)
    {
        if (IsBusy || DataManagementBusy || !await FlushAsync(true)) { return false; }
        Page = title;
        Simulation.SetActive(IsSimulationPage);
        SetSection(Sections.FirstOrDefault());
        if (IsPayrollPage) { await RunBusy(ReloadPayrollAsync); }
        NotifyScope();
        if (Household is not null) { await Household.SetContextAsync(IsHouseholdPage ? Scope : null, kind, AnalysisBasis); }
        if (IsImportPage) { await OpenImportAsync(); }
        if (IsHistoryPage) { await OpenAnnualManagementAsync(); }
        if (IsPreferencesPage) { OpenBackupManagement(); }
        return true;
    }

    partial void OnRequestedUserChanged(UserProfile? value)
    {
        KnownYears = [];
        if (value is not null) { _ = ReadYearsAsync(value); }
    }

    private async Task ReadYearsAsync(UserProfile requested)
    {
        try
        {
            var years = await repository.ListYearsAsync(requested.Id);
            if (RequestedUser?.Id == requested.Id) { KnownYears = years; }
        }
        catch (Exception)
        {
            SaveStatus = "귀속연도 목록을 읽지 못했습니다.";
        }
    }

    [RelayCommand]
    private Task OpenScopeAsync() => ChangeScopeAsync(false);

    [RelayCommand]
    private Task CreateYearAsync() => ChangeScopeAsync(true);

    private async Task ChangeScopeAsync(bool create)
    {
        if (IsBusy || DataManagementBusy || !await FlushAsync(true)) { return; }
        if (RequestedUser is not { } owner || !ReadYear(out var value))
        {
            SaveStatus = "사용자와 1900년부터 9998년 사이의 귀속연도를 입력해 주세요.";
            return;
        }

        await RunBusy(async () =>
        {
            var scope = new TaxYearScope(owner.Id, value);
            var chosen = await repository.GetYearAsync(scope);
            if (chosen is null && create)
            {
                chosen = new TaxYearProfile { UserId = owner.Id, TaxYear = value };
                await repository.SaveYearAsync(scope, chosen);
                KnownYears = await repository.ListYearsAsync(owner.Id);
            }

            if (chosen is null) { throw new TaxDataException("저장된 귀속연도가 없습니다. 귀속연도 추가를 선택해 주세요."); }
            await LoadScopeAsync(owner, chosen, RequestedKind);
        });
    }

    [RelayCommand]
    private async Task CreateUserAsync()
    {
        if (IsBusy || DataManagementBusy || !await FlushAsync(true)) { return; }
        if (string.IsNullOrWhiteSpace(NewUserName) || NewUserName.Trim().Length > 100 || !ReadYear(out var value))
        {
            SaveStatus = "100자 이내의 표시 이름과 귀속연도를 입력해 주세요.";
            return;
        }

        await RunBusy(async () =>
        {
            var owner = new UserProfile { DisplayName = NewUserName.Trim() };
            await repository.SaveUserAsync(owner);
            var addedYear = new TaxYearProfile { UserId = owner.Id, TaxYear = value };
            await repository.SaveYearAsync(new(owner.Id, value), addedYear);
            Users = await repository.ListUsersAsync();
            RequestedUser = Users.Single(item => item.Id == owner.Id);
            RequestedKind = DataKind.Actual;
            NewUserName = "";
            await LoadScopeAsync(owner, addedYear, RequestedKind);
        });
        if (HasScope && string.IsNullOrEmpty(NewUserName)) { OpenBasicInformation?.Invoke(this, EventArgs.Empty); }
    }

    [RelayCommand]
    private async Task SelectSectionAsync(EntrySection? section)
    {
        if (!IsBusy && section is not null && await FlushAsync(true)) { SetSection(section); }
    }

    [RelayCommand]
    private async Task NewEntryAsync()
    {
        if (!IsBusy && CanManageEntries && await FlushAsync(true))
        {
            SelectedEntry = null;
            StartEditor(EntryData.New(), true);
        }
    }

    [RelayCommand]
    private async Task OpenEntryAsync()
    {
        if (!IsBusy && SelectedEntry is { } selection && await FlushAsync(true)) { StartEditor(selection.Record, false); }
    }

    [RelayCommand]
    private async Task DeleteEntryAsync()
    {
        if (IsBusy || !CanManageEntries || SelectedEntry is not { } selection || !await FlushAsync(true)) { return; }
        var key = ActiveSection!.Key;
        await RunBusy(async () =>
        {
            if (key is "family" or "work") { await CheckReferencesAsync(key, selection.Record.Id); }
            var change = new Change(() => PutEntryAsync(key, selection.Record, selection.Record.Id),
                () => PutEntryAsync(key, null, selection.Record.Id));
            await change.Redo();
            Track(change);
            SetSection(ActiveSection);
            await RecalculateAsync();
            SaveStatus = "삭제했습니다. 실행 취소로 복구할 수 있습니다.";
        });
    }

    [RelayCommand]
    private async Task ToggleReviewAsync()
    {
        if (IsBusy || ActiveSection is not { NeedsReview: true } section || !await FlushAsync(true)) { return; }
        var before = worksheet.Reviewed.Contains(section.Key);
        await RunBusy(async () =>
        {
            var change = new Change(() => SetReviewAsync(section.Key, before), () => SetReviewAsync(section.Key, !before));
            await change.Redo();
            Track(change);
            OnPropertyChanged(nameof(IsReviewed));
            await RecalculateAsync();
            SaveStatus = "확인 상태를 저장했습니다.";
        });
    }

    [RelayCommand]
    private async Task ConfirmZeroAsync()
    {
        if (!IsBusy && CanSetZero)
        {
            updatingFields = true;
            var targets = ActiveSection!.Key switch
            {
                "housing" => new[] { "savings" }, "pension" => ["savings", "irp", "isa"], _ => ["amount"],
            };
            foreach (var field in Fields.Where(field => targets.Contains(field.Field.Key))) { field.Value = "0"; }
            updatingFields = false;
            formDirty = true;
            editVersion++;
            await FlushAsync(true);
        }
    }

    [RelayCommand]
    private async Task SaveAsync() => await FlushAsync(true);

    [RelayCommand]
    private void CancelEntry()
    {
        if (!IsBusy && draft is { } current)
        {
            StartEditor(current, isNew);
            SaveStatus = "저장되지 않은 편집을 취소했습니다.";
        }
    }

    [RelayCommand]
    private Task UndoAsync() => ReapplyAsync(undo, redo, true);

    [RelayCommand]
    private Task RedoAsync() => ReapplyAsync(redo, undo, false);

    private async Task ReapplyAsync(Stack<Change> source, Stack<Change> destination, bool reverse)
    {
        if (IsBusy || !await FlushAsync(true) || !source.TryPeek(out var change)) { return; }
        await RunBusy(async () =>
        {
            await (reverse ? change.Undo() : change.Redo());
            source.Pop();
            destination.Push(change);
            SetSection(ActiveSection);
            await ReloadPayrollAsync();
            await RecalculateAsync();
            NotifyHistory();
            SaveStatus = reverse ? "변경을 실행 취소했습니다." : "변경을 다시 적용했습니다.";
        });
    }

    private async Task LoadScopeAsync(UserProfile owner, TaxYearProfile selected, DataKind dataKind)
    {
        var scope = new TaxYearScope(owner.Id, selected.TaxYear);
        var opened = await store.LoadAsync(scope, dataKind);
        var familyTask = repository.ListAsync<FamilyMember>(scope);
        var jobsTask = repository.ListAsync<EmploymentRecord>(scope);
        await Task.WhenAll(familyTask, jobsTask);
        user = owner;
        year = selected;
        kind = dataKind;
        AnalysisBasis = dataKind == DataKind.Estimated ? SettlementBasis.Forecast : SettlementBasis.Recorded;
        worksheet = opened.Document;
        worksheetRecord = opened.Record;
        Family = familyTask.Result;
        Jobs = jobsTask.Result;
        formDirty = false;
        ResetPayroll();
        undo.Clear();
        redo.Clear();
        NotifyHistory();
        SetSection(Sections.FirstOrDefault());
        await ReloadPayrollAsync();
        await RecalculateAsync();
        Simulation.SetActive(IsSimulationPage);
        await ReloadHistoryAsync();
        NotifyScope();
        if (IsHouseholdPage && Household is not null) { await Household.SetContextAsync(scope, kind, AnalysisBasis); }
        if (IsImportPage) { await OpenImportAsync(); }
        else if (Import is not null) { await Import.SetContextAsync(null, kind, "", [], []); }
        if (IsHistoryPage) { await OpenAnnualManagementAsync(); }
        if (IsPreferencesPage) { OpenBackupManagement(); }
        SaveStatus = "저장된 자료를 열었습니다.";
    }

    private async Task OpenAnnualManagementAsync()
    {
        if (AnnualManagement is null) { return; }
        AnnualManagement.RefreshWorkspace = RefreshAnnualScopeAsync;
        await AnnualManagement.SetContextAsync(Scope);
    }

    private async Task RefreshAnnualScopeAsync(int? selectedYear)
    {
        var owner = user!;
        var scope = new TaxYearScope(owner.Id, selectedYear ?? year!.TaxYear);
        var profile = await repository.GetYearAsync(scope) ?? throw new TaxDataException("귀속연도 자료를 다시 열어 주세요.");
        KnownYears = await repository.ListYearsAsync(owner.Id);
        RequestedYear = scope.TaxYear.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await LoadScopeAsync(owner, profile, kind);
    }

    private void OpenBackupManagement()
    {
        if (BackupManagement is null) { return; }
        BackupManagement.RefreshWorkspace = RefreshAfterRestoreAsync;
        BackupManagement.SetContext(user);
    }

    private async Task RefreshAfterRestoreAsync()
    {
        var old = HasScope ? Scope : (TaxYearScope?)null;
        analysisRequest++;
        user = null;
        year = null;
        worksheet = new();
        worksheetRecord = null;
        Jobs = [];
        Family = [];
        Result = null;
        CurrentCalculationInput = null;
        Dashboard = null;
        SavedSettlements = [];
        SelectedSnapshot = null;
        ResetPayroll();
        undo.Clear();
        redo.Clear();
        NotifyHistory();
        SetSection(null);
        await Simulation.SetContextAsync(null, null);
        Users = await repository.ListUsersAsync();
        var owner = Users.FirstOrDefault(item => item.Id == old?.UserId) ?? Users.FirstOrDefault();
        RequestedUser = owner;
        if (owner is not null)
        {
            KnownYears = await repository.ListYearsAsync(owner.Id);
            var profile = KnownYears.FirstOrDefault(item => item.TaxYear == old?.TaxYear) ?? KnownYears.FirstOrDefault();
            if (profile is not null)
            {
                RequestedYear = profile.TaxYear.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await LoadScopeAsync(owner, profile, kind);
                return;
            }
        }
        NotifyScope();
        OpenBackupManagement();
    }

    private async Task OpenImportAsync()
    {
        if (Import is null) { return; }
        Import.ReloadWorkspace = RefreshAfterImportAsync;
        await Import.SetContextAsync(Scope, kind, ScopeCaption, Jobs, Family);
    }

    private async Task RefreshAfterImportAsync()
    {
        var opened = await store.LoadAsync(Scope, kind);
        worksheet = opened.Document;
        worksheetRecord = opened.Record;
        ResetPayroll();
        undo.Clear();
        redo.Clear();
        NotifyHistory();
        await ReloadPayrollAsync();
        await RecalculateAsync();
    }

    private bool ReadYear(out int value) => int.TryParse(RequestedYear, out value) && value is >= 1900 and <= 9998;
    private TaxYearScope Scope => new(user!.Id, year!.TaxYear);

    private void NotifyScope()
    {
        foreach (var property in new[] { nameof(HasScope), nameof(IsSetup), nameof(ScopeCaption), nameof(Sections),
            nameof(IsEntryPage), nameof(IsPayrollPage), nameof(IsResultPage), nameof(IsDashboardPage), nameof(IsDetailPage),
            nameof(IsHistoryPage), nameof(IsPreferencesPage), nameof(IsHouseholdPage), nameof(IsSimulationPage), nameof(IsImportPage) })
        {
            OnPropertyChanged(property);
        }
        NotifyAnalysis();
    }

    private void SetSection(EntrySection? section)
    {
        ActiveSection = HasScope ? section : null;
        RefreshEntries();
        if (ActiveSection is { Single: true })
        {
            StartEditor(Entries.FirstOrDefault()?.Record ?? EntryData.New(), Entries.Count == 0);
        }
        else
        {
            SelectedEntry = null;
            StopEditor();
        }

        foreach (var name in new[] { nameof(CanManageEntries), nameof(ShowReview), nameof(IsReviewed), nameof(CanSetZero), nameof(LegacyEntries), nameof(HasLegacy) })
        {
            OnPropertyChanged(name);
        }
    }

    private void RefreshEntries()
    {
        if (ActiveSection is not { } section)
        {
            Entries = [];
            return;
        }

        var rows = section.Key switch
        {
            "person" => [Values(user!.Id, ("name", user.DisplayName), ("birth", user.BirthDate),
                ("married", user.IsMarried), ("marriageDate", user.MarriageRegisteredOn))],
            "year" => [Values(user!.Id, ("resident", year!.IsResident), ("head", year.IsHeadOfHousehold),
                ("noHome", year.IsWithoutHomeOwnership), ("employmentType", year.EmploymentType), ("filing", year.FilingStatus))],
            "family" => Family.Select(item => Values(item.Id, ("name", item.DisplayName), ("relationship", item.Relationship),
                ("birth", item.BirthDate), ("income", item.IncomeAmount), ("gross", item.GrossSalaryIfOnlyEmploymentIncome),
                ("disabled", item.HasDisability), ("claimed", item.IsClaimedByAnotherFamilyMember), ("eligible", item.Eligibility),
                ("personId", item.PersonId), ("householdId", item.HouseholdId))).ToArray(),
            "work" => Jobs.Select(item => Values(item.Id, ("name", item.CompanyName), ("start", item.HiredOn),
                ("end", item.LeftOn), ("role", item.Role))).ToArray(),
            _ => worksheet.List(section.Key),
        };
        Entries = rows.Select(row => new EntryListItem(row, EntryLabel(row, section), EntryDetail(row))).ToArray();
    }

    private string EntryLabel(EntryData item, EntrySection section) =>
        item.Text("name") ?? Family.FirstOrDefault(member => member.Id == item.Reference("family"))?.DisplayName
        ?? Jobs.FirstOrDefault(job => job.Id == item.Reference("job"))?.CompanyName
        ?? item.Text("legacy") ?? section.Fields.FirstOrDefault(field => field.Key == "kind")?.Choices?
            .FirstOrDefault(choice => choice.Value == item.Text("kind"))?.Label ?? item.Text("receipt") ?? section.Label;

    private static string EntryDetail(EntryData item) =>
        string.Join("  ·  ", new[] { item.Text("date"), item.Money("amount") is decimal amount ? Money(amount) : null,
            item.Choice<EligibilityStatus>("eligible") switch
            {
                EligibilityStatus.Eligible => "증빙 확인", EligibilityStatus.Ineligible => "공제 제외",
                _ => item.Text("legacy") is null ? null : "기존 분류 확인 필요",
            },
        }.OfType<string>());

    private void StartEditor(EntryData data, bool create)
    {
        StopEditor();
        draft = data;
        isNew = create;
        Fields = ActiveSection!.Fields.Select(spec => new FieldEditor(spec, data.Text(spec.Key), spec.Kind switch
        {
            FieldKind.Family => [new("", "선택 없음"), .. Family.Select(row => new FieldOption(row.Id.ToString(), row.DisplayName))],
            FieldKind.Job => [new("", "선택 없음"), .. Jobs.Select(row => new FieldOption(row.Id.ToString(), row.CompanyName))],
            _ => null,
        })).ToArray();
        UpdateDependencies();
        foreach (var field in Fields) { field.PropertyChanged += FieldChanged; }
        OnPropertyChanged(nameof(HasEditor));
    }

    private void StopEditor()
    {
        foreach (var field in Fields) { field.PropertyChanged -= FieldChanged; }
        Fields = [];
        draft = null;
        formDirty = false;
        FormError = null;
        FirstInvalidField = null;
        OnPropertyChanged(nameof(HasEditor));
    }

    private void FieldChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(FieldEditor.Value) || updatingFields) { return; }
        UpdateDependencies();
        formDirty = true;
        editVersion++;
        QueueSave();
    }

    private void UpdateDependencies()
    {
        foreach (var field in Fields)
        {
            if (field.Field.DependsOn is not { } key) { continue; }
            var value = Fields.FirstOrDefault(source => source.Field.Key == key)?.Value;
            field.Visible = field.Field.ShowWhen == "positive"
                ? FieldEditor.TryMoney(value, out var amount) && amount > 0m
                : field.Field.ShowWhen?.Split('|').Contains(value) == true;
        }
    }

    private void QueueSave()
    {
        SaveStatus = "저장 대기 중";
        debounce?.Cancel();
        debounce?.Dispose();
        debounce = new CancellationTokenSource();
        _ = SaveSoonAsync(debounce.Token);
    }

    private async Task SaveSoonAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(650), token);
            if (!token.IsCancellationRequested) { await FlushAsync(false); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    public async Task<bool> FlushAsync(bool focusErrors)
    {
        if (focusErrors && IsPayrollPage && CommitPayrollEditor?.Invoke() == false) { return false; }
        await writeGate.WaitAsync();
        try
        {
            if (!HasScope) { return true; }
            if (!await FlushFormAsync(focusErrors)) { return false; }
            if (!await SavePayrollChangesAsync()) { return false; }
            return !formDirty;
        }
        catch (TaxDataException error)
        {
            SaveStatus = error.Message;
            if (focusErrors) { FocusError?.Invoke(this, EventArgs.Empty); }
            return false;
        }
        catch (Exception)
        {
            SaveStatus = "저장하지 못했습니다. 자료를 확인한 뒤 다시 저장해 주세요.";
            return false;
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task<bool> FlushFormAsync(bool focusErrors)
    {
        if (!formDirty || draft is null || ActiveSection is null) { return true; }
        var key = ActiveSection.Key;
        var values = new Dictionary<string, string>(draft.Values);
        FieldEditor? invalid = null;
        foreach (var field in Fields)
        {
            values.Remove(field.Field.Key);
            if (!field.Normalize(out var value)) { invalid ??= field; }
            if (value is not null) { values[field.Field.Key] = value; }
        }

        var after = new EntryData(draft.Id, values);
        if (invalid is null && key == "work" && after.Date("start") > after.Date("end"))
        {
            invalid = Fields.Single(field => field.Field.Key == "end");
            invalid.Error = "퇴사일은 입사일보다 빠를 수 없습니다.";
        }
        else if (invalid is null && key == "familyFacts" && after.Flag("birthClaim") == true
            && (after.Date("eventDate") is null || after.Number("order") is not > 0))
        {
            invalid = Fields.Single(field => field.Field.Key == (after.Date("eventDate") is null ? "eventDate" : "order"));
            invalid.Error = "출산·입양 신고일과 순서를 입력해 주세요.";
        }
        else if (invalid is null && after.Text("receipt") is { } receipt
            && worksheet.List(key).Any(other => other.Id != after.Id && other.Text("receipt") is { } prior
                && ImportMappingService.Key(prior) == ImportMappingService.Key(receipt)))
        {
            invalid = Fields.Single(field => field.Field.Key == "receipt");
            invalid.Error = "같은 증빙번호가 이미 등록되어 있습니다. 기존 항목을 확인해 주세요.";
        }

        FirstInvalidField = invalid;
        FormError = invalid is null ? null : "표시된 입력을 확인해 주세요.";
        if (invalid is not null)
        {
            SaveStatus = "입력 오류 · 저장 대기";
            if (focusErrors) { FocusError?.Invoke(this, EventArgs.Empty); }
            return false;
        }

        if (draft.Values.Count == after.Values.Count && draft.Values.All(pair => after.Text(pair.Key) == pair.Value))
        {
            formDirty = false;
            SaveStatus = "저장 완료";
            return true;
        }

        var before = isNew ? null : draft;
        var version = editVersion;
        var change = new Change(() => PutEntryAsync(key, before, after.Id), () => PutEntryAsync(key, after, after.Id));
        SaveStatus = "저장 중";
        await change.Redo();
        Track(change);
        draft = after;
        isNew = false;
        formDirty = editVersion != version;
        RefreshEntries();
        SelectedEntry = Entries.FirstOrDefault(item => item.Record.Id == after.Id);
        await RecalculateAsync();
        SaveStatus = formDirty ? "저장 대기 중" : "자동 저장 완료";
        return true;
    }

    private async Task RunBusy(Func<Task> action)
    {
        IsBusy = true;
        try { await action(); }
        catch (TaxDataException error) { SaveStatus = error.Message; }
        catch (Exception) { SaveStatus = "자료를 처리하지 못했습니다. 저장 상태를 확인해 주세요."; }
        finally { IsBusy = false; }
    }

    private void Track(Change change)
    {
        undo.Push(change);
        redo.Clear();
        NotifyHistory();
    }

    private void NotifyHistory()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
    }

    private sealed record Change(Func<Task> Undo, Func<Task> Redo);
}
