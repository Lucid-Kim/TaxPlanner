using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TaxPlanner.App.Converters;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Views;

public partial class SettlementWorkspaceView : UserControl
{
    private ResourceDictionary? dark;
    private WorkspaceViewModel? ViewModel => DataContext as WorkspaceViewModel;

    public SettlementWorkspaceView()
    {
        InitializeComponent();
        AddSalaryColumns(PayrollGrid, true);
        AddSalaryColumns(TotalsGrid, false);
        DataContextChanged += (_, args) =>
        {
            if (args.OldValue is WorkspaceViewModel old)
            {
                old.FocusError -= FocusError;
                old.CommitPayrollEditor = null;
            }
            if (args.NewValue is WorkspaceViewModel current)
            {
                current.FocusError += FocusError;
                current.CommitPayrollEditor = CommitPayroll;
            }
        };
        PayrollGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(SyncTotals));
        PayrollGrid.PreviewKeyDown += PayrollKeyDown;
    }

    internal bool CommitPayroll()
    {
        var committed = PayrollGrid.CommitEdit(DataGridEditingUnit.Cell, true)
            && PayrollGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (!committed && ViewModel is { } viewModel)
        {
            viewModel.PayrollError = "급여 표에서 표시된 금액 오류를 바로잡아 주세요.";
            viewModel.SaveStatus = "급여 입력 오류 · 저장 대기";
            Descendants(PayrollGrid).OfType<TextBox>().FirstOrDefault(Validation.GetHasError)?.Focus();
        }

        return committed;
    }

    private static void AddSalaryColumns(DataGrid grid, bool editing)
    {
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = editing ? "월" : "합계", Binding = new Binding(nameof(SalaryRow.Label)), IsReadOnly = true, Width = 86,
        });
        for (var index = 0; index < PayrollSheet.Columns.Count; index++)
        {
            var column = PayrollSheet.Columns[index];
            var binding = new Binding($"[{index}]")
            {
                Mode = editing ? BindingMode.TwoWay : BindingMode.OneWay,
                Converter = new GridMoneyConverter(),
                UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
            };
            if (editing) { binding.ValidationRules.Add(new GridMoneyValidation()); }
            var textStyle = new Style(typeof(TextBlock));
            textStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            textStyle.Setters.Add(new Setter(MarginProperty, new Thickness(6, 0, 7, 0)));
            var editStyle = new Style(typeof(TextBox));
            editStyle.Setters.Add(new Setter(TextBox.TextAlignmentProperty, TextAlignment.Right));
            editStyle.Setters.Add(new Setter(ToolTipProperty, "원 단위. 빈 칸은 미입력입니다. 0원은 0을 입력합니다."));
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Label, Binding = binding, ElementStyle = textStyle, EditingElementStyle = editStyle,
                IsReadOnly = !editing, Width = 126, MinWidth = 105,
            });
        }
    }

    private void FormatEntryAmount(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (sender is TextBox { DataContext: FieldEditor field }) { field.FormatMoney(); }
    }

    private void FocusError(object? sender, EventArgs args)
    {
        if (ViewModel?.FirstInvalidField is not { } target) { return; }
        _ = Dispatcher.BeginInvoke(() =>
        {
            var control = Descendants(FieldList).OfType<Control>().FirstOrDefault(item =>
                item.DataContext == target && item.IsVisible && item is TextBox or ComboBox);
            control?.BringIntoView();
            control?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void PayrollSelectionChanged(object sender, SelectionChangedEventArgs args) =>
        ViewModel?.SetMonths(PayrollGrid.SelectedItems.OfType<SalaryRow>().Select(row => row.Month));

    private void SyncTotals(object sender, ScrollChangedEventArgs args)
    {
        if (args.HorizontalChange != 0 && args.OriginalSource is ScrollViewer)
        {
            Descendants(TotalsGrid).OfType<ScrollViewer>().FirstOrDefault()?.ScrollToHorizontalOffset(args.HorizontalOffset);
        }
    }

    private async void PasteClicked(object sender, RoutedEventArgs args) => await PasteAsync();

    private async void PayrollKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) { return; }
        var text = ReadClipboard();
        if (text is null || (!text.Contains('\t') && args.OriginalSource is TextBox)) { return; }
        args.Handled = true;
        await PasteAsync(text);
    }

    private async Task PasteAsync(string? text = null)
    {
        if (ViewModel is not { } viewModel || !CommitPayroll()) { return; }
        text ??= ReadClipboard();
        if (string.IsNullOrWhiteSpace(text))
        {
            viewModel.PayrollError = "클립보드에 복사된 급여 표가 없습니다.";
            return;
        }

        await viewModel.PastePayrollAsync(text);
    }

    private static string? ReadClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch (ExternalException) { return null; }
    }

    private async void OpenEntryOnDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (ViewModel is { } viewModel) { await viewModel.OpenEntryCommand.ExecuteAsync(null); }
    }

    private async void DeleteEntryClicked(object sender, RoutedEventArgs args)
    {
        if (ViewModel is not { SelectedEntry: not null } viewModel
            || MessageBox.Show(Window.GetWindow(this), "선택한 항목을 삭제할까요? 실행 취소로 복구할 수 있습니다.",
                "항목 삭제", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await viewModel.DeleteEntryCommand.ExecuteAsync(null);
    }

    private async void ClearPayrollClicked(object sender, RoutedEventArgs args)
    {
        if (ViewModel is not { } viewModel || !CommitPayroll()
            || MessageBox.Show(Window.GetWindow(this), "선택한 급여 입력을 비울까요? 실행 취소로 복구할 수 있습니다.",
                "급여 지우기", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await viewModel.ClearPayrollRowsCommand.ExecuteAsync(null);
    }

    private void UseLightTheme(object sender, RoutedEventArgs args)
    {
        if (dark is null) { return; }
        Application.Current.Resources.MergedDictionaries.Remove(dark);
        dark = null;
    }

    private void UseDarkTheme(object sender, RoutedEventArgs args)
    {
        if (dark is not null) { return; }
        dark = new ResourceDictionary { Source = new Uri("/TaxPlanner;component/Resources/DarkTheme.xaml", UriKind.Relative) };
        Application.Current.Resources.MergedDictionaries.Add(dark);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (var descendant in Descendants(child)) { yield return descendant; }
        }
    }
}
