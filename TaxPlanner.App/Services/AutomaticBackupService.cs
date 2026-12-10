using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.App.Services;

public sealed record AutomaticBackupConfiguration(bool Enabled, int Retain, DateTimeOffset? LastBackupUtc);

public sealed class AutomaticBackupService(BackupService backups, string? settingsPath = null)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string path = settingsPath ?? Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(backups.BackupDirectory)!)!,
        "Settings", "automatic-backup.json");
    private static readonly byte[] Entropy = "TaxPlanner automatic backup settings v1"u8.ToArray();
    private sealed record Settings(bool Enabled, int Retain, string? ProtectedPassword, DateTimeOffset? LastBackupUtc);

    public AutomaticBackupConfiguration GetConfiguration()
    {
        var settings = Read();
        return new(settings.Enabled, settings.Retain, settings.LastBackupUtc);
    }

    public async Task ConfigureAsync(bool enabled, int retain, string password, CancellationToken token = default)
    {
        if (retain is < 1 or > 90) { throw new TaxDataException("자동 백업 보관 개수는 1~90개로 설정해 주세요."); }
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var prior = Read();
            var protectedPassword = enabled ? prior.ProtectedPassword : null;
            if (enabled && !string.IsNullOrEmpty(password))
            {
                if (password.Length is < 12 or > 1024) { throw new TaxDataException("자동 백업 비밀번호는 12~1,024자로 설정해 주세요."); }
                var raw = Encoding.UTF8.GetBytes(password);
                try { protectedPassword = Convert.ToBase64String(ProtectedData.Protect(raw, Entropy, DataProtectionScope.CurrentUser)); }
                finally { CryptographicOperations.ZeroMemory(raw); }
            }
            if (enabled && protectedPassword is null) { throw new TaxDataException("자동 백업에 사용할 비밀번호를 입력해 주세요."); }
            Write(new(enabled, retain, protectedPassword, protectedPassword == prior.ProtectedPassword ? prior.LastBackupUtc : null));
        }
        finally { gate.Release(); }
    }

    public async Task<bool> RunDueAsync(CancellationToken token = default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var settings = Read();
            if (!settings.Enabled || settings.ProtectedPassword is null || settings.LastBackupUtc?.ToLocalTime().Date == DateTime.Today)
                return false;
            byte[] secret;
            try { secret = ProtectedData.Unprotect(Convert.FromBase64String(settings.ProtectedPassword), Entropy, DataProtectionScope.CurrentUser); }
            catch (Exception error) when (error is CryptographicException or FormatException)
            { throw new TaxDataException("Windows에서 자동 백업 비밀번호를 열 수 없습니다. 자동 백업 설정을 다시 저장해 주세요."); }
            try { await backups.CreateScheduledAsync(Encoding.UTF8.GetString(secret), settings.Retain, token).ConfigureAwait(false); }
            finally { CryptographicOperations.ZeroMemory(secret); }
            Write(settings with { LastBackupUtc = DateTimeOffset.UtcNow });
            return true;
        }
        finally { gate.Release(); }
    }

    private Settings Read()
    {
        if (!File.Exists(path)) { return new(false, 7, null, null); }
        return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) ?? throw new TaxDataException("자동 백업 설정을 확인해 주세요.");
    }

    private void Write(Settings settings)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(parent);
        var pending = Path.Combine(parent, $".taxplanner-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(pending, JsonSerializer.Serialize(settings));
            File.Move(pending, path, overwrite: true);
        }
        finally { File.Delete(pending); }
    }
}
