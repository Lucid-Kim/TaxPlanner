using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SkiaSharp;
using TaxPlanner.App.Controls;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.App.Views;
using TaxPlanner.Infrastructure.Import;
using TaxPlanner.Infrastructure.Repositories;
using TaxPlanner.Tests.Database;
using Xunit;

namespace TaxPlanner.Tests;

public sealed class MainWindowBindingTests
{
    [Fact]
    public async Task SelectingEachSidebarItemUpdatesThePageTitle()
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var spouse = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        var households = new HouseholdRepository(database.CreateFactory());
        await households.SaveAsync(scope, spouse.UserId, "화면 테스트 가구", false, true, TestContext.Current.CancellationToken);
        var store = new WorksheetStore(repository);
        var projection = new SettlementProjection();
        var household = new HouseholdWorkspaceViewModel(new HouseholdService(households, repository, store, projection,
            new(new(), new(), new())), repository);
        var importHistory = new ImportHistoryService(database.CreateFactory());
        var importer = new ImportWorkspaceViewModel(new(new(), new(), new(new(), new(), new())),
            new(repository, store, new(), importHistory), importHistory, new(), new());
        var importPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(database.FilePath)!, "wpf-import.csv");
        await System.IO.File.WriteAllTextAsync(importPath, "귀속연도,월,기본급\n2026,1,3500000", TestContext.Current.CancellationToken);
        var workspace = new WorkspaceViewModel(repository, repository, store, projection, household: household, import: importer);
        await workspace.InitializeAsync();
        workspace.RequestedUser = workspace.Users.Single(profile => profile.Id == scope.UserId);
        await workspace.OpenScopeCommand.ExecuteAsync(null);
        Assert.True(await workspace.NavigateAsync("급여 관리"));
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                VerifySidebarBinding(workspace, importPath);
                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        })
        {
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
    }

    private static void VerifySidebarBinding(WorkspaceViewModel workspace, string importPath)
    {
        var application = new App.App();

        try
        {
            application.InitializeComponent();
            var viewModel = new MainWindowViewModel();
            var window = new MainWindow(viewModel);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

            var sidebar = Assert.IsType<ListBox>(window.FindName("SidebarMenu"));
            var title = Assert.IsType<TextBlock>(window.FindName("PageTitle"));

            Assert.Equal("TaxPlanner", window.Title);
            Assert.Equal(11, sidebar.Items.Count);
            Assert.Equal(0, sidebar.SelectedIndex);
            Assert.Equal("대시보드", title.Text);

            for (var index = 1; index <= sidebar.Items.Count; index++)
            {
                var menuIndex = index % sidebar.Items.Count;
                sidebar.SelectedIndex = menuIndex;
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

                var expected = viewModel.NavigationItems[menuIndex];
                Assert.Same(expected, viewModel.SelectedNavigationItem);
                Assert.Equal(expected.Title, title.Text);
            }

            VerifyOffscreenWorkspace(application, window, workspace, importPath);
            VerifyLiveChartOnHiddenSurface();
        }
        finally
        {
            application.Shutdown();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        }
    }

    private static void VerifyLiveChartOnHiddenSurface()
    {
        using var source = new HwndSource(new HwndSourceParameters("TaxPlanner 자동 차트 검증")
        {
            Width = 570, Height = 200, WindowStyle = unchecked((int)0x80000000),
        });
        var model = new AnalysisChart("월별 급여", "합성 입력", ["1월", "2월", "3월"],
            [new("실제", [0m, 1_500_000m, null]), new("예상", [null, null, 1_650_000m])]);
        var chart = AnalysisChartView.CreateChart(model, SKColors.SlateGray);
        source.RootVisual = chart;
        chart.Measure(new Size(570, 200));
        chart.Arrange(new Rect(0, 0, 570, 200));
        chart.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.True(chart.IsLoaded);
        Assert.Equal(2, chart.Series.Count());
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(360) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        var bitmap = new RenderTargetBitmap(570, 200, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(chart);
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        Assert.Contains(Enumerable.Range(0, pixels.Length / 4), index =>
            pixels[index * 4] > 180 && pixels[index * 4 + 1] is > 85 and < 150
                && pixels[index * 4 + 2] is > 40 and < 100 && pixels[index * 4 + 3] > 200);
    }

    private static void VerifyOffscreenWorkspace(Application application, MainWindow window, WorkspaceViewModel workspace, string importPath)
    {
        var editor = Assert.IsType<SettlementWorkspaceView>(window.FindName("WorkspaceView"));
        editor.DataContext = workspace;
        var grid = Assert.IsType<DataGrid>(editor.FindName("PayrollGrid"));
        Assert.Equal(11, grid.Columns.Count);
        Assert.Equal(12, grid.Items.Count);
        var probeRow = new SalaryRow(1, null);
        var input = new TextBox { DataContext = probeRow };
        BindingOperations.SetBinding(input, TextBox.TextProperty, Assert.IsType<DataGridTextColumn>(grid.Columns[1]).Binding);
        input.SetCurrentValue(TextBox.TextProperty, "1,234");
        input.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Assert.Equal(1234m, probeRow[0]);
        input.SetCurrentValue(TextBox.TextProperty, "-1");
        input.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        Assert.True(Validation.GetHasError(input));
        Assert.Equal(1234m, probeRow[0]);
        var root = Assert.IsType<Grid>(window.Content);
        foreach (var (width, height, dpi) in new[] { (1920, 1080, 96), (1280, 720, 96), (1280, 720, 120), (1280, 720, 144), (1280, 720, 192) })
        {
            var size = new Size(width * 96d / dpi, height * 96d / dpi);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            Assert.True(editor.ActualWidth > 0);
            Assert.True(grid.ActualWidth > 0);
            var bitmap = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(root);
            Assert.Equal(width, bitmap.PixelWidth);
        }

        var light = Assert.IsType<SolidColorBrush>(application.FindResource("CanvasBrush")).Color;
        var dark = new ResourceDictionary { Source = new Uri("/TaxPlanner;component/Resources/DarkTheme.xaml", UriKind.Relative) };
        application.Resources.MergedDictionaries.Add(dark);
        Assert.NotEqual(light, Assert.IsType<SolidColorBrush>(application.FindResource("CanvasBrush")).Color);
        root.UpdateLayout();
        new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32).Render(root);
        application.Resources.MergedDictionaries.Remove(dark);

        var simulation = Assert.IsType<SimulationWorkspaceView>(editor.FindName("SimulationView"));
        Assert.Same(workspace.Simulation, simulation.DataContext);
        Assert.True(workspace.NavigateAsync("절세 시뮬레이션").GetAwaiter().GetResult());
        Assert.True(workspace.IsSimulationPage);
        root.Measure(new Size(1280, 720));
        root.Arrange(new Rect(0, 0, 1280, 720));
        root.UpdateLayout();
        Assert.True(simulation.ActualWidth > 0);
        new RenderTargetBitmap(1280, 720, 96, 96, PixelFormats.Pbgra32).Render(root);

        var household = Assert.IsType<HouseholdWorkspaceView>(editor.FindName("HouseholdView"));
        Assert.Same(workspace.Household, household.DataContext);
        Assert.True(CompleteOnDispatcher(workspace.NavigateAsync("부부 통합 분석")));
        Assert.True(workspace.IsHouseholdPage);
        Assert.True(workspace.Household!.Registered);
        Assert.Equal("화면 테스트 가구", workspace.Household.HouseholdName);
        Assert.Equal(7, Assert.IsType<DataGrid>(household.FindName("Allocations")).Columns.Count);
        foreach (var dpi in new[] { 96, 144, 192 })
        {
            var size = new Size(1280 * 96d / dpi, 720 * 96d / dpi);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            Assert.True(household.ActualWidth > 0);
            new RenderTargetBitmap(1280, 720, dpi, dpi, PixelFormats.Pbgra32).Render(root);
        }

        Assert.True(CompleteOnDispatcher(workspace.NavigateAsync("자료 불러오기")));
        Assert.True(workspace.IsImportPage);
        CompleteOnDispatcher(workspace.Import!.AnalyzeAsync(importPath));
        var importView = Assert.IsType<ImportWorkspaceView>(editor.FindName("ImportView"));
        var importGrid = Assert.IsType<DataGrid>(importView.FindName("PreviewGrid"));
        Assert.Single(importGrid.Items);
        Assert.True(workspace.Import.CanApply, workspace.Import.Status);
        foreach (var dpi in new[] { 96, 144, 192 })
        {
            var size = new Size(1280 * 96d / dpi, 720 * 96d / dpi);
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            Assert.True(importView.ActualWidth > 0);
            new RenderTargetBitmap(1280, 720, dpi, dpi, PixelFormats.Pbgra32).Render(root);
        }
    }

    private static T CompleteOnDispatcher<T>(Task<T> task)
    {
        CompleteOnDispatcher((Task)task);
        return task.GetAwaiter().GetResult();
    }

    private static void CompleteOnDispatcher(Task task)
    {
        if (task.IsCompleted) { task.GetAwaiter().GetResult(); return; }
        var frame = new DispatcherFrame();
        var dispatcher = Dispatcher.CurrentDispatcher;
        _ = task.ContinueWith(_ => dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
}
