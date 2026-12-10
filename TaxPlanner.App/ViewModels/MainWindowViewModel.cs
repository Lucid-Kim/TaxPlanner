using CommunityToolkit.Mvvm.ComponentModel;

namespace TaxPlanner.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    [ObservableProperty]
    private NavigationItem selectedNavigationItem;
    private bool updatingNavigation;

    public MainWindowViewModel() : this(null)
    {
    }

    public MainWindowViewModel(WorkspaceViewModel? workspace)
    {
        Workspace = workspace;
        NavigationItems = Array.AsReadOnly(new NavigationItem[]
        {
            new("대시보드", "연말정산 준비 현황을 한눈에 확인합니다.", "\uE80F",
                "저장된 자료와 예상 연말정산을 확인합니다."),
            new("기본정보", "연말정산에 필요한 기본정보를 관리합니다.", "\uE77B",
                "사용자, 귀속연도, 부양가족과 근무지를 관리합니다."),
            new("급여 관리", "급여와 원천징수 내역을 관리합니다.", "\uE8C7",
                "월별 입력 또는 연간 합계 입력을 선택합니다."),
            new("소득공제", "소득공제에 필요한 항목별 자료를 관리합니다.", "\uE9D5",
                "카드, 주택자금과 기타 소득공제를 관리합니다."),
            new("세액공제", "세액공제에 필요한 항목별 자료를 관리합니다.", "\uE9F9",
                "보험료, 의료비, 교육비, 월세, 연금계좌, 기부금과 감면을 관리합니다."),
            new("예상 연말정산", "예상 환급액 또는 추가 납부액과 계산 근거를 확인합니다.", "\uE9D2",
                "저장한 자료가 계산에 자동 반영됩니다."),
            new("절세 시뮬레이션", "추가 지출이나 납입에 따른 절세 효과를 살펴봅니다.", "\uEA80",
                "가상 입력으로 결정세액과 실질 부담을 비교합니다."),
            new("부부 통합 분석", "맞벌이 부부의 적법한 공제 배분을 비교합니다.", "\uE716",
                "배우자 프로필을 연결하고 부부의 결정세액과 예상 환급을 비교합니다."),
            new("연도별 기록", "귀속연도별 연말정산 결과를 확인합니다.", "\uE787",
                "기록을 비교하고 당시 입력과 세법으로 계산을 재현합니다."),
            new("환경 설정", "TaxPlanner의 사용 환경을 설정합니다.", "\uE713",
                "테마, 암호화 백업, 복원과 사용자 데이터를 관리합니다."),
            new("자료 불러오기", "급여와 공제 파일을 기존 데이터와 비교합니다.", "\uE8E5",
                "적용 전에 출처, 대상 및 중복을 확인합니다.")
        });

        selectedNavigationItem = NavigationItems[0];
        if (Workspace is not null)
        {
            Workspace.OpenBasicInformation += (_, _) => SelectedNavigationItem = NavigationItems[1];
        }
    }

    public IReadOnlyList<NavigationItem> NavigationItems { get; }
    public WorkspaceViewModel? Workspace { get; }

    partial void OnSelectedNavigationItemChanged(NavigationItem? oldValue, NavigationItem newValue)
    {
        if (Workspace is not null && !updatingNavigation) { _ = NavigateAsync(oldValue ?? NavigationItems[0], newValue); }
    }

    private async Task NavigateAsync(NavigationItem previous, NavigationItem next)
    {
        if (await Workspace!.NavigateAsync(next.Title)) { return; }
        updatingNavigation = true;
        SelectedNavigationItem = previous;
        updatingNavigation = false;
    }
}
