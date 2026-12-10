using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Views;

public partial class SimulationWorkspaceView : UserControl
{
    public SimulationWorkspaceView() => InitializeComponent();

    private async void ConfirmDelete(object sender, RoutedEventArgs args)
    {
        if (DataContext is not SimulationWorkspaceViewModel { SelectedSaved: not null } model) { return; }
        if (MessageBox.Show(Window.GetWindow(this), "선택한 시나리오를 삭제할까요?", "시나리오 삭제",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            await model.DeleteScenarioCommand.ExecuteAsync(null);
        }
    }

    private async void CompareSelected(object sender, RoutedEventArgs args)
    {
        if (DataContext is SimulationWorkspaceViewModel model)
        {
            await model.CompareAsync(SavedList.SelectedItems.OfType<SavedScenario>().ToArray());
        }
    }

    private void EditSelected(object sender, MouseButtonEventArgs args)
    {
        if (DataContext is SimulationWorkspaceViewModel model) { model.EditLineCommand.Execute(null); }
    }

    private void FormatAmount(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (sender is TextBox { DataContext: FieldEditor field }) { field.FormatMoney(); }
    }

    private void OpenSource(object sender, RequestNavigateEventArgs args) => SettlementAnalyticsView.NavigateOfficialSource(args);
}
