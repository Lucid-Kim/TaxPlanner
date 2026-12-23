using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Models;
using TaxPlanner.Simple.ViewModels;

namespace TaxPlanner.Simple;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var viewModel = new MainViewModel(new SimpleSettlementCalculator());
            var window = new MainWindow(viewModel);
            MainWindow = window;
            if (e.Args is ["--verify-release", var reportPath])
            {
                Shutdown(await VerifyReleaseAsync(window, viewModel, reportPath));
                return;
            }
            window.Show();
        }
        catch (Exception)
        {
            if (e.Args is not ["--verify-release", _])
            {
                MessageBox.Show("간편판을 시작하지 못했습니다. 배포 파일을 확인해 주세요.", "TaxPlanner 간편판",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            Shutdown(1);
        }
    }

    private static async Task<int> VerifyReleaseAsync(MainWindow window, MainViewModel viewModel, string reportPath)
    {
        var report = new Dictionary<string, object?>();
        try
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.Show();
            await window.Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
            report["windowAndIcon"] = window.IsLoaded && window.Icon is not null && new WindowInteropHelper(window).Handle != IntPtr.Zero;

            viewModel.RequiredAmounts.Single(entry => entry.Field == SimpleAmount.GrossSalary).Text = "50,000,000";
            viewModel.RequiredAmounts.Single(entry => entry.Field == SimpleAmount.IncomeTaxPaid).Text = "3,000,000";
            var local = viewModel.RequiredAmounts.Single(entry => entry.Field == SimpleAmount.LocalIncomeTaxPaid);
            viewModel.BasicScopeConfirmed = true;
            viewModel.EmptyClaimsAreOmitted = true;
            viewModel.CalculateCommand.Execute(null);
            report["missingLocalTaxShowsNoTotal"] = viewModel.ResultAmount == "—" && local.Error is not null;
            local.Text = "1,00";
            viewModel.CalculateCommand.Execute(null);
            report["malformedAmountRejected"] = viewModel.ResultAmount == "—" && local.Error is not null;
            local.Text = "300,000";
            viewModel.CalculateCommand.Execute(null);
            await window.Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
            report["resultRendered"] = window.FindName("ResultTotal") is TextBlock { Text: "426,250원" }
                && viewModel.ResultTitle == "예상 추가 납부액" && viewModel.Trace.Count > 0;
            var toggle = (Expander)window.FindName("StatementToggle");
            report["statementStartsClosed"] = toggle.IsVisible && !toggle.IsExpanded;
            toggle.SetCurrentValue(Expander.IsExpandedProperty, true);
            await window.Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
            report["statementRendered"] = window.FindName("StatementRows") is ItemsControl { IsVisible: true, Items.Count: 3 }
                && viewModel.Statement[1].Lines.Any(line => line.Label.Contains("근로소득세액공제"))
                && viewModel.Statement[2].Total.Value == "추가 납부 426,250원";
            var visual = (FrameworkElement)window.Content;
            var bounds = new Rect(0, 0, visual.ActualWidth + visual.Margin.Left + visual.Margin.Right,
                visual.ActualHeight + visual.Margin.Top + visual.Margin.Bottom);
            var artwork = new DrawingVisual();
            using (var context = artwork.RenderOpen())
            {
                context.DrawRectangle(window.Background, null, bounds);
                context.DrawRectangle(new VisualBrush(visual), null,
                    new Rect(visual.Margin.Left, visual.Margin.Top, visual.ActualWidth, visual.ActualHeight));
            }
            var preview = new RenderTargetBitmap((int)Math.Ceiling(bounds.Width), (int)Math.Ceiling(bounds.Height),
                96, 96, PixelFormats.Pbgra32);
            preview.Render(artwork);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(preview));
            using (var file = new FileStream(Path.ChangeExtension(reportPath, ".png"), FileMode.CreateNew)) { png.Save(file); }
            local.Text = "726,250";
            report["editClearsStatement"] = !viewModel.StatementOpen && viewModel.Statement.Count == 0;
            viewModel.CalculateCommand.Execute(null);
            report["evenStatement"] = viewModel.Statement.Last().Total.Value == "0원";
            local.Text = "800,000";
            viewModel.CalculateCommand.Execute(null);
            report["refundStatement"] = viewModel.Statement.Last().Total.Value == "환급 73,750원";
            viewModel.ResetCommand.Execute(null);
            report["resetClearsAmounts"] = viewModel.RequiredAmounts.All(entry => entry.Text.Length == 0)
                && viewModel.ResultAmount == "—";
            report["passed"] = report.Values.All(value => value is true);
            report["runtime"] = RuntimeInformation.FrameworkDescription;
            report["architecture"] = RuntimeInformation.ProcessArchitecture.ToString();
        }
        catch (Exception error)
        {
            report["passed"] = false;
            report["errorType"] = error.GetType().Name;
        }

        using var output = new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        JsonSerializer.Serialize(output, report, new JsonSerializerOptions { WriteIndented = true });
        return report["passed"] is true ? 0 : 1;
    }
}
