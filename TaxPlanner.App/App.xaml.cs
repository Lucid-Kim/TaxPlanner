using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TaxPlanner.App.Services;
using TaxPlanner.App.ViewModels;
using TaxPlanner.App.Views;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Simulation;
using TaxPlanner.Infrastructure.Database;
using TaxPlanner.Infrastructure.Export;
using TaxPlanner.Infrastructure.Import;
using TaxPlanner.Infrastructure.Repositories;
using TaxPlanner.Infrastructure.Security;

namespace TaxPlanner.App;

public partial class App : Application
{
    private readonly AppLog log = new();
    private readonly CancellationTokenSource shutdown = new();
    private ServiceProvider? services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUiUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnBackgroundUnhandledException;

        try
        {
            base.OnStartup(e);

            if (e.Args is ["--verify-crash-writer", var target])
            {
                Shutdown(await ReleaseVerification.CrashWriterAsync(target));
                return;
            }
            if (e.Args is ["--verify-release", var reportPath])
            {
                Shutdown(await ReleaseVerification.RunAsync(reportPath, BuildServices));
                return;
            }

            var paths = TaxPlannerPaths.ForCurrentUser();
            paths.InitializeDirectories();
            services = BuildServices(paths);
            await services.GetRequiredService<TaxPlannerDatabase>().InitializeAsync();
            await services.GetRequiredService<WorkspaceViewModel>().InitializeAsync();
            MainWindow = services.GetRequiredService<MainWindow>();
            MainWindow.Show();
            _ = RunAutomaticBackupsAsync(services.GetRequiredService<AutomaticBackupService>(), shutdown.Token);
            log.Write(AppLogEvent.Started);
        }
        catch (Exception)
        {
            ReportFatalError(AppLogEvent.StartupFailed);
        }
    }

    private ServiceProvider BuildServices(TaxPlannerPaths paths) => new ServiceCollection()
                .AddSingleton(log)
                .AddSingleton(_ => new TaxPlannerDatabase(paths.Database, paths.Backups))
                .AddSingleton<IDbContextFactory<TaxPlannerDbContext>>(provider => provider.GetRequiredService<TaxPlannerDatabase>())
                .AddSingleton<TaxDataRepository>()
                .AddSingleton<ITaxDataRepository>(provider => provider.GetRequiredService<TaxDataRepository>())
                .AddSingleton<IPayrollEditor>(provider => provider.GetRequiredService<TaxDataRepository>())
                .AddSingleton<WorksheetStore>()
                .AddSingleton<SettlementProjection>()
                .AddSingleton<SettlementHistory>()
                .AddSingleton<SimulationStore>()
                .AddSingleton<SimulationService>()
                .AddSingleton<SimulationWorkspaceViewModel>()
                .AddSingleton<IHouseholdRepository, HouseholdRepository>()
                .AddSingleton<HouseholdTaxCalculator>()
                .AddSingleton<DeductionAllocationValidator>()
                .AddSingleton<HouseholdSimulationService>()
                .AddSingleton<DeductionAllocationOptimizer>()
                .AddSingleton<HouseholdService>()
                .AddSingleton<HouseholdWorkspaceViewModel>()
                .AddSingleton<ExcelImportService>()
                .AddSingleton<CsvImportService>()
                .AddSingleton<HometaxDocumentParser>()
                .AddSingleton<WithholdingTaxDocumentParser>()
                .AddSingleton<SalaryStatementParser>()
                .AddSingleton<PdfImportService>()
                .AddSingleton<FileImportService>()
                .AddSingleton<ImportHistoryService>()
                .AddSingleton<ImportMappingService>()
                .AddSingleton<ImportValidationService>()
                .AddSingleton<ExcelSettlementExport>()
                .AddSingleton<ImportWorkspaceViewModel>()
                .AddSingleton<TaxRuleValidator>()
                .AddSingleton<TaxRuleMigrationService>()
                .AddSingleton<TaxRuleVersionManager>()
                .AddSingleton<TaxYearService>()
                .AddSingleton<AnnualComparisonService>()
                .AddSingleton<AnnualManagementViewModel>()
                .AddSingleton<DataEncryptionService>()
                .AddSingleton<DataMigrationService>()
                .AddSingleton<BackupService>()
                .AddSingleton<RestoreService>()
                .AddSingleton(provider => new AutomaticBackupService(provider.GetRequiredService<BackupService>(),
                    Path.Combine(paths.Settings, "automatic-backup.json")))
                .AddSingleton<BackupManagementViewModel>()
                .AddSingleton<WorkspaceViewModel>()
                .AddSingleton<MainWindowViewModel>()
                .AddSingleton<MainWindow>()
                .BuildServiceProvider(new ServiceProviderOptions
                {
                    ValidateOnBuild = true,
                    ValidateScopes = true,
                });

    protected override void OnExit(ExitEventArgs e)
    {
        shutdown.Cancel();
        DispatcherUnhandledException -= OnUiUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnBackgroundUnhandledException;
        services?.Dispose();
        shutdown.Dispose();
        base.OnExit(e);
    }

    private async Task RunAutomaticBackupsAsync(AutomaticBackupService backups, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await Task.Run(() => backups.RunDueAsync(token), token).ConfigureAwait(false); }
                catch (Exception error) when (error is not OperationCanceledException)
                { log.Write(AppLogEvent.AutomaticBackupFailed); }
            }
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void OnUiUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        ReportFatalError(AppLogEvent.UiUnhandledException);
    }

    private void OnBackgroundUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        log.Write(AppLogEvent.BackgroundUnhandledException);
    }

    private void ReportFatalError(AppLogEvent logEvent)
    {
        log.Write(logEvent);
        MessageBox.Show(
            "오류로 TaxPlanner를 종료합니다. 프로그램을 다시 실행해 주세요.",
            "TaxPlanner",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        Shutdown(1);
    }
}
