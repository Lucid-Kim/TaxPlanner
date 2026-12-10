using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.App.ViewModels;

public sealed partial class BackupManagementViewModel(BackupService backups, RestoreService restore,
    DataMigrationService migration, AutomaticBackupService automatic) : ObservableObject
{
    private Guid? userId;
    public Func<Task>? RefreshWorkspace { private get; set; }

    [ObservableProperty] private bool busy;
    [ObservableProperty] private string status = "";
    [ObservableProperty] private string userLabel = "프로필 없음";
    [ObservableProperty] private bool automaticEnabled;
    [ObservableProperty] private string retain = "7";
    [ObservableProperty] private string lastBackup = "—";
    [ObservableProperty] private bool replaceExistingUser;

    public bool HasUser => userId.HasValue;
    public string BackupDirectory => backups.BackupDirectory;

    public void SetContext(UserProfile? profile)
    {
        userId = profile?.Id;
        UserLabel = profile?.DisplayName ?? "프로필 없음";
        OnPropertyChanged(nameof(HasUser));
        try { SetConfiguration(); }
        catch (Exception) { Status = "자동 백업 설정을 읽지 못했습니다."; }
    }

    public Task SaveAsync(string path, string password, bool forUser) => RunAsync(async () =>
    {
        if (forUser && userId is null) { throw new TaxDataException("백업할 사용자 프로필을 먼저 열어 주세요."); }
        var info = await backups.CreateAsync(path, password, forUser ? userId : null);
        Status = $"암호화 백업을 저장했습니다. {info.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · {info.DatabaseMigration}";
    });

    public async Task<BackupInspection?> InspectAsync(string path, string password)
    {
        BackupInspection? inspection = null;
        await RunAsync(async () =>
        {
            inspection = await restore.InspectAsync(path, password);
            Status = "백업 무결성과 데이터베이스 버전을 확인했습니다.";
        });
        return inspection;
    }

    public Task RestoreConfirmedAsync(string path, string password, BackupInspection inspection) => RunAsync(async () =>
    {
        var outcome = await restore.RestoreAsync(path, password, inspection, ReplaceExistingUser);
        Status = $"복원 완료 · 복원 전 복구 파일 {System.IO.Path.GetFileName(outcome.RecoveryBackupPath)}";
        await RefreshAfterChangeAsync();
    });

    public Task DeleteConfirmedAsync(bool all) => RunAsync(async () =>
    {
        if (all) { await migration.DeleteAllUserDataAsync(); }
        else { await migration.DeleteUserDataAsync(userId ?? throw new TaxDataException("삭제할 사용자 프로필을 선택해 주세요.")); }
        Status = all ? "모든 사용자의 데이터베이스 기록을 삭제했습니다." : "선택한 사용자의 데이터베이스 기록을 삭제했습니다.";
        await RefreshAfterChangeAsync();
    });

    public Task SaveScheduleAsync(string password) => RunAsync(async () =>
    {
        if (!int.TryParse(Retain, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
            throw new TaxDataException("보관 개수에 1~90의 정수를 입력해 주세요.");
        await automatic.ConfigureAsync(AutomaticEnabled, count, password);
        Status = "자동 백업 설정을 저장했습니다.";
        try { if (await automatic.RunDueAsync()) { Status = "자동 백업을 만들고 설정을 저장했습니다."; } }
        catch (TaxDataException error) { Status = $"설정 저장 완료 · {error.Message}"; }
        SetConfiguration();
    });

    private void SetConfiguration()
    {
        var settings = automatic.GetConfiguration();
        AutomaticEnabled = settings.Enabled;
        Retain = settings.Retain.ToString(CultureInfo.InvariantCulture);
        LastBackup = settings.LastBackupUtc is { } latest ? latest.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "—";
    }

    private async Task RefreshAfterChangeAsync()
    {
        try { if (RefreshWorkspace is not null) { await RefreshWorkspace(); } }
        catch (Exception) { Status += " 최신 자료를 보려면 앱을 다시 열어 주세요."; }
    }

    private async Task RunAsync(Func<Task> operation)
    {
        if (Busy) { return; }
        Busy = true;
        try { await operation(); }
        catch (TaxDataException error) { Status = error.Message; }
        catch (Exception) { Status = "백업 또는 데이터 관리 작업을 처리하지 못했습니다. 파일과 접근 권한을 확인해 주세요."; }
        finally { Busy = false; }
    }
}
