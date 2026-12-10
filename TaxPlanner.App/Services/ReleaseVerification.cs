using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using TaxPlanner.App.Controls;
using TaxPlanner.App.ViewModels;
using TaxPlanner.App.Views;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Infrastructure.Database;
using TaxPlanner.Infrastructure.Import;

namespace TaxPlanner.App.Services;

internal static class ReleaseVerification
{
    private const string TestPrefix = "TaxPlanner.ReleaseCheck-";
    private const string CrashReady = "crash-writer-ready";
    private const string TestMarker = "release-verification.marker";
    private const string Password = "TaxPlanner diagnostic password";

    public static async Task<int> RunAsync(string reportPath, Func<TaxPlannerPaths, ServiceProvider> createServices)
    {
        var report = new Dictionary<string, object?>();
        var stage = "create-scratch";
        var started = Stopwatch.GetTimestamp();
        var temporary = Directory.CreateTempSubdirectory(TestPrefix);
        try
        {
            var paths = new TaxPlannerPaths(temporary.FullName);
            paths.InitializeDirectories();
            File.WriteAllText(Path.Combine(temporary.FullName, TestMarker), "TaxPlanner release verification");
            using var services = createServices(paths);
            var database = services.GetRequiredService<TaxPlannerDatabase>();
            var repository = services.GetRequiredService<ITaxDataRepository>();
            var viewModel = services.GetRequiredService<WorkspaceViewModel>();
            stage = "fresh-database";
            await database.InitializeAsync();
            await viewModel.InitializeAsync();
            var window = services.GetRequiredService<MainWindow>();
            if (window.Title != "TaxPlanner" || window.Icon is null || !File.Exists(paths.Database)) { throw new InvalidOperationException(); }
            report["startupToFirstWindowModelMs"] = Milliseconds(started);
            report["freshDatabase"] = true;
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Opacity = 0;
            window.Show();
            await Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
            if (!window.IsLoaded || new WindowInteropHelper(window).Handle == IntPtr.Zero) { throw new InvalidOperationException(); }
            if (window.Icon is not BitmapFrame windowIcon
                || window.FindName("BrandIcon") is not Image { Source: BitmapFrame { PixelWidth: 256 } brand }
                || !ReferenceEquals(brand.Decoder, windowIcon.Decoder))
            {
                throw new InvalidOperationException();
            }
            report["windowAndBrandShareIcon"] = true;
            report["startupToMainWindowMs"] = Milliseconds(started);
            report["wpfMainWindowCreated"] = true;

            stage = "reopen-existing-database";
            var profile = new UserProfile { DisplayName = "배포 검증 사용자", BirthDate = new DateOnly(1985, 1, 1) };
            var scope = new TaxYearScope(profile.Id, 2026);
            await repository.SaveUserAsync(profile);
            await repository.SaveYearAsync(scope, new TaxYearProfile { UserId = scope.UserId, TaxYear = scope.TaxYear, IsResident = true });
            var job = new EmploymentRecord { UserId = scope.UserId, TaxYear = scope.TaxYear, CompanyName = "배포 검증 근무지",
                Role = EmploymentRole.Primary, HiredOn = new DateOnly(2026, 1, 1), LeftOn = new DateOnly(2026, 1, 31) };
            await repository.AddAsync(scope, job);
            var salary = new MonthlySalary { UserId = scope.UserId, TaxYear = scope.TaxYear, Month = 1, EmploymentRecordId = job.Id,
                Amounts = new SalaryAmounts { BasicPay = 3_200_000m, Bonus = 0m } };
            await repository.AddAsync(scope, salary);
            var reopen = new TaxPlannerDatabase(paths.Database, paths.Backups);
            await reopen.InitializeAsync();
            await CheckSalaryAsync();
            report["existingDatabase"] = true;

            stage = "forced-exit";
            await VerifyForcedExitAsync(temporary);
            await CheckSalaryAsync();
            report["rollbackAfterForcedProcessExit"] = true;

            stage = "encrypted-backup-restore";
            var file = Path.Combine(paths.Backups, "verify.tpbackup");
            await services.GetRequiredService<BackupService>().CreateAsync(file, Password);
            var restore = services.GetRequiredService<RestoreService>();
            var inspection = await restore.InspectAsync(file, Password);
            await repository.DeleteAsync<MonthlySalary>(scope, salary.Id);
            await restore.RestoreAsync(file, Password, inspection);
            await CheckSalaryAsync();
            report["encryptedBackupRestored"] = true;

            stage = "menus-input-and-themes";
            await viewModel.InitializeAsync();
            var menus = services.GetRequiredService<MainWindowViewModel>().NavigationItems;
            var menuTimes = new Dictionary<string, double>();
            foreach (var menu in menus)
            {
                var start = Stopwatch.GetTimestamp();
                if (!await viewModel.NavigateAsync(menu.Title)) { throw new InvalidOperationException(); }
                await Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
                menuTimes[menu.Title] = Milliseconds(start);
            }
            report["menuMs"] = menuTimes;
            report["wpfMenuCount"] = menus.Count;

            stage = "payroll-input-refresh";
            if (!await viewModel.NavigateAsync("급여 관리")) { throw new InvalidOperationException(); }
            var inputStart = Stopwatch.GetTimestamp();
            await viewModel.PastePayrollAsync("1\t3,250,000\t0\t0\t0\t0\t0\t0\t0\t0\t0");
            var calculation = viewModel.Result;
            var reportedGross = (calculation?.Selected ?? calculation?.Options.FirstOrDefault())?.Income?.Tax.GrossSalary;
            if (calculation is null || reportedGross != 3_250_000m ||
                (await repository.GetAsync<MonthlySalary>(scope, salary.Id))?.Amounts.BasicPay != 3_250_000m)
            {
                throw new InvalidOperationException();
            }
            report["payrollPasteToRecalculatedResultMs"] = Milliseconds(inputStart);

            stage = "save-and-replay-settlements";
            var history = services.GetRequiredService<SettlementHistory>();
            await viewModel.SaveSnapshotCommand.ExecuteAsync(null);
            var snapshot = (await history.ListAsync(scope)).Single();
            if (snapshot.Input?.RulePackage is null || ResultTotals.From(history.Replay(snapshot)) != snapshot.Totals)
            {
                throw new InvalidOperationException();
            }
            await history.SaveAsync(scope, viewModel.AnalysisBasis, calculation);
            if ((await history.ListAsync(scope)).Count != 2) { throw new InvalidOperationException(); }
            report["bundledRuleSnapshotSavedAndReplayed"] = true;

            stage = "dashboard-render";
            if (!await viewModel.NavigateAsync("대시보드")) { throw new InvalidOperationException(); }
            var visual = (Visual)window.Content;
            var root = (UIElement)visual;
            foreach (var dpi in new[] { 96, 144, 192 })
            {
                var layout = new Size(1280 * 96d / dpi, 720 * 96d / dpi);
                root.Measure(layout);
                root.Arrange(new Rect(layout));
                root.UpdateLayout();
                new RenderTargetBitmap(1280, 720, dpi, dpi, PixelFormats.Pbgra32).Render(visual);
            }
            report["renderDpi"] = new[] { 96, 144, 192 };

            stage = "chart-render";
            var chartStart = Stopwatch.GetTimestamp();
            using (var surface = new HwndSource(new HwndSourceParameters("TaxPlanner release verification")
            { Width = 500, Height = 175, WindowStyle = unchecked((int)0x80000000) }))
            {
                var model = new AnalysisChart("월별 급여", "합성 자료", ["1월", "2월"], [new("실제", [1_000m, 2_000m])]);
                var chart = AnalysisChartView.CreateChart(model, SKColors.SteelBlue);
                surface.RootVisual = chart;
                chart.Measure(new Size(500, 175));
                chart.Arrange(new Rect(0, 0, 500, 175));
                chart.UpdateLayout();
                await Task.Delay(400);
                var bitmap = new RenderTargetBitmap(500, 175, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(chart);
                if (!chart.IsLoaded || chart.Series.Count() != 1) { throw new InvalidOperationException(); }
            }
            report["chartRenderingMsIncluding400msDispatcherWait"] = Milliseconds(chartStart);

            stage = "packaged-dependencies";
            using var workbook = new MemoryStream();
            services.GetRequiredService<ExcelImportService>().WriteTemplate(workbook, 2026);
            var rules = services.GetRequiredService<TaxRuleValidator>();
            var package = rules.ReadBundled(rules.Catalog.Single(row => row.TaxYear == 2026 && row.IsDefault));
            if (workbook.Length < 1024 || rules.Validate(package).Credits is null) { throw new InvalidOperationException(); }

            using var process = Process.GetCurrentProcess();
            var modules = process.Modules.Cast<ProcessModule>().ToArray();
            var runtime = modules.FirstOrDefault(module => string.Equals(module.ModuleName, "coreclr.dll", StringComparison.OrdinalIgnoreCase));
            var extraction = Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
            var roots = new[] { AppContext.BaseDirectory, extraction }.OfType<string>().Select(path => Path.GetFullPath(path)
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).ToArray();
            // The Windows single-file host can include CoreCLR in the executable itself.
            var staticHost = runtime is null && CoreLibraryIsBundled()
                && !modules.Any(module => module.ModuleName.Equals("hostpolicy.dll", StringComparison.OrdinalIgnoreCase)
                    || module.ModuleName.Equals("hostfxr.dll", StringComparison.OrdinalIgnoreCase));
            var local = staticHost || (runtime is not null && IsAppLocal(runtime));
            report["runtimeLoadedFromReleaseOrExtraction"] = local;
            report["runtimeSource"] = staticHost ? "single-file host" : local ? "app-local module" : "external or unknown";
            report["runtime"] = RuntimeInformation.FrameworkDescription;
            report["architecture"] = RuntimeInformation.ProcessArchitecture.ToString();
            report["version"] = typeof(ReleaseVerification).Assembly.GetName().Version?.ToString();
            report["nativeSqlite"] = HasPackagedModule("e_sqlite3.dll");
            report["nativeChart"] = HasPackagedModule("libSkiaSharp.dll");
            report["nativeWpf"] = HasPackagedModule("wpfgfx_cor3.dll");
            if (!local || !(bool)report["nativeSqlite"]! || !(bool)report["nativeChart"]! || !(bool)report["nativeWpf"]!)
            {
                throw new InvalidOperationException();
            }
            report["passed"] = true;

            bool IsAppLocal(ProcessModule module) => roots.Any(path => module.FileName.StartsWith(path, StringComparison.OrdinalIgnoreCase));
            bool HasPackagedModule(string name) => modules.Any(module => module.ModuleName.Equals(name, StringComparison.OrdinalIgnoreCase)
                && IsAppLocal(module));

            async Task CheckSalaryAsync()
            {
                if (await repository.GetAsync<MonthlySalary>(scope, salary.Id) is not { Amounts.BasicPay: 3_200_000m })
                    throw new InvalidOperationException();
            }
        }
        catch (Exception error)
        {
            report["passed"] = false;
            report["stage"] = stage;
            report["errorType"] = error.GetType().Name;
        }
        finally
        {
            if (IsTestDirectory(temporary)) { temporary.Delete(recursive: true); }
        }

        report["totalMs"] = Milliseconds(started);
        try
        {
            using var output = new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            JsonSerializer.Serialize(output, report, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception) { return 2; }
        return report["passed"] is true ? 0 : 1;
    }

    public static async Task<int> CrashWriterAsync(string path)
    {
        try
        {
            var directory = new DirectoryInfo(Path.GetFullPath(path));
            if (!IsTestDirectory(directory) || !File.Exists(Path.Combine(directory.FullName, TestMarker))) { return 1; }
            var db = new TaxPlannerPaths(directory.FullName).Database;
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = db, Pooling = false, Mode = SqliteOpenMode.ReadWrite }.ToString());
            await connection.OpenAsync();
            using (var enableWal = connection.CreateCommand()) { enableWal.CommandText = "PRAGMA journal_mode=WAL"; enableWal.ExecuteNonQuery(); }
            using var transaction = connection.BeginTransaction();
            using var write = connection.CreateCommand();
            write.Transaction = transaction;
            write.CommandText = "UPDATE MonthlySalaries SET Amounts_BasicPay='1'";
            if (write.ExecuteNonQuery() != 1) { return 1; }
            File.WriteAllText(Path.Combine(directory.FullName, CrashReady), "UNCOMMITTED");
            await Task.Delay(Timeout.InfiniteTimeSpan);
            return 1;
        }
        catch (Exception) { return 1; }
    }

    private static async Task VerifyForcedExitAsync(DirectoryInfo directory)
    {
        var program = Environment.ProcessPath ?? throw new InvalidOperationException();
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        start.ArgumentList.Add("--verify-crash-writer");
        start.ArgumentList.Add(directory.FullName);
        using var child = Process.Start(start) ?? throw new InvalidOperationException();
        try
        {
            var deadline = Stopwatch.StartNew();
            while (!File.Exists(Path.Combine(directory.FullName, CrashReady)))
            {
                if (child.HasExited || deadline.Elapsed > TimeSpan.FromSeconds(20)) { throw new InvalidOperationException(); }
                await Task.Delay(25);
            }
        }
        finally
        {
            if (!child.HasExited) { child.Kill(); }
            await child.WaitForExitAsync();
        }
    }

    private static bool IsTestDirectory(DirectoryInfo directory) => directory.Name.StartsWith(TestPrefix, StringComparison.Ordinal)
        && string.Equals(directory.Parent?.FullName.TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(Path.GetTempPath())
            .TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
        && (directory.Attributes & FileAttributes.ReparsePoint) == 0;

    [UnconditionalSuppressMessage("SingleFile", "IL3000", Justification = "The empty location is the expected positive signal for a bundled implementation.")]
    private static bool CoreLibraryIsBundled() => string.IsNullOrEmpty(typeof(object).Assembly.Location);

    private static double Milliseconds(long since) => Math.Round(Stopwatch.GetElapsedTime(since).TotalMilliseconds, 2);
}
