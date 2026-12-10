using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Security;

namespace TaxPlanner.Infrastructure.Database;

public sealed record BackupInfo(int FormatVersion, DateTimeOffset CreatedAtUtc, string DatabaseMigration, Guid? UserId);

public sealed class BackupService(DataMigrationService migration, DataEncryptionService encryption)
{
    public string BackupDirectory => migration.BackupDirectory ?? Path.Combine(Path.GetDirectoryName(migration.DatabasePath)!, "EncryptedBackups");

    public Task<BackupInfo> CreateAsync(string destination, string password, Guid? userId = null, CancellationToken token = default) =>
        Task.Run(async () =>
        {
            await migration.MaintenanceGate.WaitAsync(token).ConfigureAwait(false);
            try { return WriteBackup(destination, password, userId, token); }
            finally { migration.MaintenanceGate.Release(); }
        }, token);

    public async Task<string> CreateScheduledAsync(string password, int retain, CancellationToken token = default)
    {
        if (retain is < 1 or > 90) { throw new TaxDataException("자동 백업 보관 개수는 1~90개로 입력해 주세요."); }
        Directory.CreateDirectory(BackupDirectory);
        var path = Path.Combine(BackupDirectory, $"TaxPlanner-auto-{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}.tpbackup");
        await CreateAsync(path, password, token: token).ConfigureAwait(false);
        foreach (var stale in new DirectoryInfo(BackupDirectory).EnumerateFiles("TaxPlanner-auto-*.tpbackup")
            .OrderByDescending(file => string.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(file => file.LastWriteTimeUtc).ThenByDescending(file => file.Name, StringComparer.Ordinal).Skip(retain))
        {
            if ((stale.Attributes & FileAttributes.ReparsePoint) == 0) { stale.Delete(); }
        }
        return path;
    }

    internal BackupInfo WriteBackup(string destination, string password, Guid? userId, CancellationToken token)
    {
        if (!string.Equals(Path.GetExtension(destination), ".tpbackup", StringComparison.OrdinalIgnoreCase))
            throw new TaxDataException("백업 파일에는 .tpbackup 확장자를 사용해 주세요.");

        using var staging = new StagedDatabase(Path.GetDirectoryName(migration.DatabasePath));
        DataMigrationService.CopyDatabase(migration.DatabasePath, staging.Path);
        if (userId is Guid user) { DataMigrationService.RestrictToUser(staging.Path, user); }
        var version = DataMigrationService.ReadMigration(staging.Path).LastOrDefault()
            ?? throw new TaxDataException("현재 데이터베이스의 버전을 확인할 수 없습니다.");
        var info = new BackupInfo(1, DateTimeOffset.UtcNow, version, userId);
        var description = JsonSerializer.SerializeToUtf8Bytes(info);
        var databaseSize = new FileInfo(staging.Path).Length;
        if (databaseSize > DataEncryptionService.MaxPayloadBytes - description.Length - sizeof(int))
            throw new TaxDataException("현재 백업 형식은 최대 128 MiB까지 지원합니다.");

        token.ThrowIfCancellationRequested();
        var payload = new byte[sizeof(int) + description.Length + (int)databaseSize];
        try
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload, description.Length);
            description.CopyTo(payload, sizeof(int));
            using (var source = File.OpenRead(staging.Path)) { source.ReadExactly(payload.AsSpan(sizeof(int) + description.Length)); }
            var envelope = encryption.Encrypt(payload, password);
            var fullPath = Path.GetFullPath(destination);
            var temporary = Path.Combine(Path.GetDirectoryName(fullPath)!, $".taxplanner-{Guid.NewGuid():N}.tmp");
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(envelope);
                    output.Flush(flushToDisk: true);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temporary, fullPath, overwrite: true);
            }
            finally { File.Delete(temporary); }
            return info;
        }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }
}
