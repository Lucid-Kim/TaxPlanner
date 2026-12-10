using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using TaxPlanner.App.ViewModels;

namespace TaxPlanner.App.Views;

public partial class MainWindow : Window
{
    private bool allowClose;
    private readonly WorkspaceViewModel? workspace;

    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        BrandIcon.Source = Icon is BitmapFrame frame ? frame.Decoder.Frames.MaxBy(icon => icon.PixelWidth) : Icon;
        Width = Math.Max(MinWidth, Math.Min(Width, SystemParameters.WorkArea.Width));
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height));
        DataContext = viewModel;
        workspace = viewModel.Workspace;
        Closing += SaveBeforeClosing;
        PreviewKeyDown += HandleShortcuts;
    }

    private async void SaveBeforeClosing(object? sender, CancelEventArgs args)
    {
        if (allowClose || workspace is null) { return; }
        args.Cancel = true;
        if (workspace.IsBusy || workspace.DataManagementBusy || !WorkspaceView.CommitPayroll() || !await workspace.FlushAsync(true)) { return; }
        allowClose = true;
        _ = Dispatcher.BeginInvoke(Close);
    }

    private async void HandleShortcuts(object sender, KeyEventArgs args)
    {
        if (workspace is null || Keyboard.Modifiers != ModifierKeys.Control) { return; }
        var command = args.Key switch
        {
            Key.S => workspace.SaveCommand,
            Key.Z when args.OriginalSource is not System.Windows.Controls.TextBox => workspace.UndoCommand,
            Key.Y when args.OriginalSource is not System.Windows.Controls.TextBox => workspace.RedoCommand,
            _ => null,
        };
        if (command is null || !command.CanExecute(null)) { return; }
        args.Handled = true;
        if (WorkspaceView.CommitPayroll()) { await command.ExecuteAsync(null); }
    }
}
