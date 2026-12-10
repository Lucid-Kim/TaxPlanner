using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Views;

public partial class HouseholdWorkspaceView : UserControl
{
    public HouseholdWorkspaceView() => InitializeComponent();

    private void OpenSource(object sender, RequestNavigateEventArgs args) => SettlementAnalyticsView.NavigateOfficialSource(args);

    private async void ConfirmUnlink(object sender, RoutedEventArgs args)
    {
        if (DataContext is not HouseholdWorkspaceViewModel { Registered: true, CanEdit: true } model) { return; }
        if (MessageBox.Show(Window.GetWindow(this), "이 귀속연도의 배우자 및 공통 부양가족 연결을 해제할까요?",
            "가구 연결 해제", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            await model.UnlinkHouseholdCommand.ExecuteAsync(null);
        }
    }
}
