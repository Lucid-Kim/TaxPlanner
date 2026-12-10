using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Simulation;

namespace TaxPlanner.App.ViewModels;

public sealed record HouseholdLinkRow(Guid Id, string Label, string Status);
public sealed record HouseholdTaxRow(string Label, string DecidedTax, string Balance, string Status);
public sealed record HouseholdOptionRow(string Rank, string Allocation, string PrimaryTax, string SpouseTax,
    string TotalTax, string Balance, string Savings, IReadOnlyList<string> Conditions);
public sealed record HouseholdIssueRow(string Combination, string Reason, string Status);
public sealed record HouseholdSource(string Title, string Url);

public sealed partial class HouseholdWorkspaceViewModel(HouseholdService service, ITaxDataRepository repository) : ObservableObject
{
    private sealed record Context(TaxYearScope Scope, DataKind Kind, SettlementBasis Basis);
    private Context? context;

    [ObservableProperty] private string householdName = "우리 가구";
    [ObservableProperty] private string basisCaption = "";
    [ObservableProperty] private string status = "가구를 연결해 주세요.";
    [ObservableProperty] private bool busy;
    [ObservableProperty] private bool registered;
    [ObservableProperty] private bool ownNoIncome;
    [ObservableProperty] private bool spouseNoIncome;
    [ObservableProperty] private bool confirmed;
    [ObservableProperty] private IReadOnlyList<UserProfile> profiles = [];
    [ObservableProperty] private UserProfile? spouse;
    [ObservableProperty] private IReadOnlyList<FamilyMember> ownFamily = [];
    [ObservableProperty] private IReadOnlyList<FamilyMember> spouseFamily = [];
    [ObservableProperty] private FamilyMember? selectedOwnFamily;
    [ObservableProperty] private FamilyMember? selectedSpouseFamily;
    [ObservableProperty] private IReadOnlyList<HouseholdLinkRow> links = [];
    [ObservableProperty] private HouseholdLinkRow? selectedLink;
    [ObservableProperty] private IReadOnlyList<HouseholdTaxRow> current = [];
    [ObservableProperty] private string comparisonPeople = "";
    [ObservableProperty] private IReadOnlyList<HouseholdOptionRow> options = [];
    [ObservableProperty] private HouseholdOptionRow? selectedOption;
    [ObservableProperty] private IReadOnlyList<HouseholdIssueRow> issues = [];

    public bool CanEdit => !Busy && context is not null;
    public bool CanSelectSpouse => CanEdit && !Registered;
    public IReadOnlyList<HouseholdSource> Sources { get; } =
    [
        new("소득세법 제50조 · 기본공제", DeductionAllocationValidator.BasicSource),
        new("소득세법 제59조의4 · 특별세액공제", DeductionAllocationValidator.CreditSource),
        new("조세특례제한법 시행령 제121조의2 · 카드", DeductionAllocationValidator.CardSource),
        new("국세청 · 가족 중복공제 사례", DeductionAllocationValidator.NtsSource),
    ];

    public async Task SetContextAsync(TaxYearScope? scope, DataKind kind, SettlementBasis basis)
    {
        CompareCommand.Cancel();
        context = scope.HasValue ? new(scope.Value, kind, basis) : null;
        Busy = false;
        Registered = false;
        ClearResults();
        if (context is not { } selected) { return; }
        var mode = kind switch { DataKind.Actual => "실제", DataKind.Estimated => "예상", _ => "시뮬레이션" };
        var payroll = kind == DataKind.Simulated ? "시뮬레이션 급여" : basis == SettlementBasis.Forecast ? "연말 예상 급여" : "현재 입력 급여";
        BasisCaption = $"{selected.Scope.TaxYear}년 귀속 · {mode} 공제 자료 · {payroll}";
        await RunAsync(LoadAsync);
    }

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanSelectSpouse));
    }

    partial void OnRegisteredChanged(bool value) => OnPropertyChanged(nameof(CanSelectSpouse));

    private async Task LoadAsync(Context selected)
    {
        var profiles = await repository.ListUsersAsync();
        var saved = await service.GetAsync(selected.Scope, CancellationToken.None);
        var role = saved?.Primary.UserId == selected.Scope.UserId;
        var own = role ? saved?.Primary : saved?.Spouse;
        var other = role ? saved?.Spouse : saved?.Primary;
        var primaryFamily = await repository.ListAsync<FamilyMember>(selected.Scope);
        var otherFamily = other is null ? [] : await repository.ListAsync<FamilyMember>(new(other.UserId, selected.Scope.TaxYear));
        if (!ReferenceEquals(context, selected)) { return; }
        Profiles = profiles.Where(profile => profile.Id != selected.Scope.UserId).ToArray();
        Registered = saved is not null;
        Spouse = Profiles.FirstOrDefault(profile => profile.Id == other?.UserId);
        HouseholdName = saved?.Household.Name ?? "우리 가구";
        OwnNoIncome = own?.ConfirmedNoIncome == true;
        SpouseNoIncome = other?.ConfirmedNoIncome == true;
        OwnFamily = primaryFamily.Where(person => person.Relationship != FamilyRelationship.Spouse).ToArray();
        SpouseFamily = otherFamily.Where(person => person.Relationship != FamilyRelationship.Spouse).ToArray();
        Links = saved?.Dependents.Select(link =>
        {
            var ownId = role ? link.PrimaryFamilyId : link.SpouseFamilyId;
            var spouseId = role ? link.SpouseFamilyId : link.PrimaryFamilyId;
            return new HouseholdLinkRow(link.Id, $"{OwnFamily.FirstOrDefault(row => row.Id == ownId)?.DisplayName} / "
                + $"{SpouseFamily.FirstOrDefault(row => row.Id == spouseId)?.DisplayName}",
                link.NoExternalClaimConfirmed ? "제3자 신청 없음 확인" : "제3자 신청 여부 확인 필요");
        }).ToArray() ?? [];
        SelectedOwnFamily = null;
        SelectedSpouseFamily = null;
        SelectedLink = null;
        Confirmed = false;
        Status = Registered ? "공통 부양가족을 연결한 뒤 조합을 비교할 수 있습니다." : "같은 귀속연도가 있는 배우자 프로필을 선택해 주세요.";
    }

    [RelayCommand]
    private Task SaveHouseholdAsync() => RunAsync(async selected =>
    {
        if (Spouse is null) { throw new TaxDataException("배우자 프로필을 선택해 주세요."); }
        await service.SaveAsync(selected.Scope, Spouse.Id, HouseholdName, OwnNoIncome, SpouseNoIncome, CancellationToken.None);
        await LoadAsync(selected);
        if (ReferenceEquals(context, selected)) { ClearResults(); Status = "가구 정보를 저장했습니다."; }
    });

    [RelayCommand]
    private Task UnlinkHouseholdAsync() => RunAsync(async selected =>
    {
        await service.UnlinkAsync(selected.Scope, CancellationToken.None);
        await LoadAsync(selected);
        if (ReferenceEquals(context, selected)) { ClearResults(); Status = "가구 연결을 해제했습니다."; }
    });

    [RelayCommand]
    private Task SaveLinkAsync() => RunAsync(async selected =>
    {
        if (SelectedOwnFamily is null || SelectedSpouseFamily is null)
            throw new TaxDataException("두 프로필에서 동일한 부양가족을 한 명씩 선택해 주세요.");
        await service.SaveDependentAsync(selected.Scope, SelectedOwnFamily.Id, SelectedSpouseFamily.Id, Confirmed, CancellationToken.None);
        await LoadAsync(selected);
        if (ReferenceEquals(context, selected)) { ClearResults(); Status = "공통 부양가족 연결을 저장했습니다."; }
    });

    [RelayCommand]
    private Task RemoveLinkAsync() => RunAsync(async selected =>
    {
        if (SelectedLink is null) { throw new TaxDataException("해제할 연결을 선택해 주세요."); }
        await service.RemoveDependentAsync(selected.Scope, SelectedLink.Id, CancellationToken.None);
        await LoadAsync(selected);
        if (ReferenceEquals(context, selected)) { ClearResults(); Status = "공통 부양가족 연결을 해제했습니다."; }
    });

    [RelayCommand(IncludeCancelCommand = true)]
    private Task CompareAsync(CancellationToken token) => RunAsync(async selected =>
    {
        ClearResults();
        Status = "각 프로필의 연말정산 결과와 공제 조합을 계산 중입니다.";
        var report = await Task.Run(() => service.CompareAsync(selected.Scope, selected.Kind, selected.Basis, token), token);
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(context, selected)) { return; }

        Current = [Individual(report.Current.Primary), Individual(report.Current.Spouse), new("부부 합계",
            WorkspaceViewModel.Money(report.Current.DecidedTax), FormatBalance(report.Current.Balance),
            report.Current.IsComplete ? "계산 완료" : "확인 필요")];
        ComparisonPeople = $"첫 프로필 {report.Current.Primary.Label} · 둘째 프로필 {report.Current.Spouse.Label}";
        Options = report.Verified.Select(row => new HouseholdOptionRow(row.IsBest ? "검증 조합 최저" : "검증 완료",
            row.Assignments.Count == 0 ? "공통 부양가족 없음" : string.Join(", ", row.Assignments.Select(item => $"{item.DependentLabel} → {item.ClaimantLabel}")),
            WorkspaceViewModel.Money(row.Taxes.Primary.DecidedTax), WorkspaceViewModel.Money(row.Taxes.Spouse.DecidedTax),
            WorkspaceViewModel.Money(row.Taxes.DecidedTax), FormatBalance(row.Taxes.Balance),
            WorkspaceViewModel.Money(row.AdditionalSavings), row.Conditions)).ToArray();
        SelectedOption = Options.FirstOrDefault();
        Issues = report.Issues.Select(row => new HouseholdIssueRow(row.Combination, row.Reason,
            row.Status == EligibilityStatus.Ineligible ? "공제 제외" : "확인 필요")).ToArray();
        Status = report.SearchTruncated ? $"{report.EvaluatedCount}개 조합을 확인했습니다. 탐색 범위를 초과했습니다."
            : $"{report.EvaluatedCount}개 조합 확인 · 검증된 조합 {Options.Count}개";
    });

    private async Task RunAsync(Func<Context, Task> action)
    {
        if (!CanEdit || context is not { } selected) { return; }
        Busy = true;
        try { await action(selected); }
        catch (TaxDataException error) { if (ReferenceEquals(context, selected)) { Status = error.Message; } }
        catch (OperationCanceledException) { if (ReferenceEquals(context, selected)) { Status = "비교를 취소했습니다."; } }
        catch (OverflowException) { if (ReferenceEquals(context, selected)) { Status = "급여와 공제 금액의 합산 범위를 확인해 주세요."; } }
        catch (Exception) { if (ReferenceEquals(context, selected)) { Status = "가구 자료를 처리하지 못했습니다. 입력과 저장 상태를 확인해 주세요."; } }
        finally { if (ReferenceEquals(context, selected)) { Busy = false; } }
    }

    private void ClearResults()
    {
        Current = [];
        ComparisonPeople = "";
        Options = [];
        SelectedOption = null;
        Issues = [];
    }

    private static HouseholdTaxRow Individual(HouseholdIndividualResult individual) => new(individual.Label,
        WorkspaceViewModel.Money(individual.DecidedTax), FormatBalance(individual.Balance),
        individual.Issue ?? (individual.IsComplete ? "계산 완료" : individual.Settlement?.Warnings.FirstOrDefault() ?? "확인 필요"));

    private static string FormatBalance(decimal? amount) => amount switch
    {
        > 0m => $"환급 {WorkspaceViewModel.Money(amount)}",
        < 0m => $"추가 납부 {WorkspaceViewModel.Money(-amount)}",
        0m => "환급·납부 없음",
        _ => "확인 필요",
    };
}
