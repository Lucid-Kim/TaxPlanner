using TaxPlanner.App.ViewModels;
using Xunit;

namespace TaxPlanner.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void StartsWithDashboardAndListsMenusInRequestedOrder()
    {
        string[] expectedTitles =
        [
            "대시보드",
            "기본정보",
            "급여 관리",
            "소득공제",
            "세액공제",
            "예상 연말정산",
            "절세 시뮬레이션",
            "부부 통합 분석",
            "연도별 기록",
            "환경 설정",
            "자료 불러오기",
        ];

        var viewModel = new MainWindowViewModel();

        Assert.Equal(expectedTitles, viewModel.NavigationItems.Select(item => item.Title));
        Assert.Same(viewModel.NavigationItems[0], viewModel.SelectedNavigationItem);
        Assert.All(viewModel.NavigationItems, item =>
            Assert.False(string.IsNullOrWhiteSpace(item.Description)));
    }

    [Fact]
    public void SelectingEachMenuNotifiesTheView()
    {
        var viewModel = new MainWindowViewModel();

        foreach (var item in viewModel.NavigationItems.Skip(1).Append(viewModel.NavigationItems[0]))
        {
            Assert.PropertyChanged(
                viewModel,
                nameof(MainWindowViewModel.SelectedNavigationItem),
                () => viewModel.SelectedNavigationItem = item);
            Assert.Same(item, viewModel.SelectedNavigationItem);
        }
    }
}
