using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Views;

public partial class ImportWorkspaceView : UserControl
{
    public ImportWorkspaceView() => InitializeComponent();

    private WorkspaceViewModel? Workspace => DataContext as WorkspaceViewModel;
    private ImportWorkspaceViewModel? Importer => Workspace?.Import;

    private async void OpenFile(object sender, RoutedEventArgs args)
    {
        if (Importer is not { CanEdit: true } model) { return; }
        var picker = new OpenFileDialog { Filter = "불러올 자료 (*.xlsx;*.csv;*.pdf;*.json)|*.xlsx;*.csv;*.pdf;*.json", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) { await model.AnalyzeAsync(picker.FileName); }
    }

    private async void SaveTemplate(object sender, RoutedEventArgs args)
    {
        if (Importer is not { CanEdit: true } model) { return; }
        if (PickExcel("TaxPlanner-입력양식") is { } path) { await model.WriteTemplateAsync(path); }
    }

    private async void SaveCalculations(object sender, RoutedEventArgs args)
    {
        if (Workspace is not { Import.CanEdit: true } workspace) { return; }
        if (PickExcel("TaxPlanner-정산결과") is { } path)
            await workspace.Import!.WriteResultAsync(path, workspace.Result, workspace.AnalysisBasisLabel);
    }

    private async void ApplyReviewed(object sender, RoutedEventArgs args)
    {
        if (Importer is not { CanApply: true } model) { return; }
        if (MessageBox.Show(Window.GetWindow(this), $"{model.ScopeLabel}\n{model.Status}\n체크한 검토 완료 항목을 저장할까요?",
            "불러오기 적용", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await model.ApplyConfirmedAsync();
    }

    private async void UndoImport(object sender, RoutedEventArgs args)
    {
        if (Importer is not { CanUndo: true } model) { return; }
        if (MessageBox.Show(Window.GetWindow(this), "선택한 가져오기를 취소하고 이전 값을 복구할까요?",
            "가져오기 취소", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            await model.UndoConfirmedAsync();
    }

    private string? PickExcel(string name)
    {
        var picker = new SaveFileDialog { Filter = "엑셀 통합 문서 (*.xlsx)|*.xlsx", DefaultExt = ".xlsx", FileName = name, OverwritePrompt = true };
        return picker.ShowDialog(Window.GetWindow(this)) == true ? picker.FileName : null;
    }
}
