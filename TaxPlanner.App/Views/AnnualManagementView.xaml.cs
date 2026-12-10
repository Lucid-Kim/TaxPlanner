using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.App.Views;

public partial class AnnualManagementView : UserControl
{
    public AnnualManagementView() => InitializeComponent();

    private async void InspectRules(object sender, RoutedEventArgs args)
    {
        if (DataContext is not AnnualManagementViewModel { Busy: false } model) { return; }
        var dialog = new OpenFileDialog { Filter = "TaxPlanner 세법 묶음 (*.json)|*.json", CheckFileExists = true,
            InitialDirectory = TaxPlannerPaths.ForCurrentUser().TaxRules };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) { await model.InspectRulesAsync(dialog.FileName); }
    }

    private async void ConfirmRuleSelection(object sender, RoutedEventArgs args)
    {
        if (DataContext is not AnnualManagementViewModel { Busy: false, SelectedRelease: { } rule } model) { return; }
        if (MessageBox.Show(Window.GetWindow(this), $"{rule.TaxYear}년 귀속의 새 계산에 {rule.Version}을 적용할까요? 기존 기록은 그대로 보관됩니다.",
            "세법 버전 적용", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await model.ApplyConfirmedAsync();
    }
}
