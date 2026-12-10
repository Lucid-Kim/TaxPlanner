using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Security;

namespace TaxPlanner.Infrastructure.Database;

public sealed record BackupInspection(BackupInfo Info, string ContentHash);
public sealed record RestoreOutcome(BackupInfo Source, string Migration, string RecoveryBackupPath);

public sealed class RestoreService(DataMigrationService migration, BackupService backups, DataEncryptionService encryption)
{
    public Task<BackupInspection> InspectAsync(string file, string password, CancellationToken token = default) => Task.Run(async () =>
    {
        using var staging = new StagedDatabase(Path.GetDirectoryName(migration.DatabasePath));
        var verified = Read(file, password, staging.Path, token);
        await migration.ValidateAndMigrateAsync(staging.Path, verified.Info.DatabaseMigration, token).ConfigureAwait(false);
        return verified;
    }, token);

    public Task<RestoreOutcome> RestoreAsync(string file, string password, BackupInspection confirmed, bool replaceUser = false,
        CancellationToken token = default) => Task.Run(async () =>
    {
        using var staging = new StagedDatabase(Path.GetDirectoryName(migration.DatabasePath));
        var source = Read(file, password, staging.Path, token);
        if (source != confirmed) { throw new TaxDataException("확인 이후 백업 파일이 변경됐습니다. 다시 검토해 주세요."); }
        var migrated = await migration.ValidateAndMigrateAsync(staging.Path, source.Info.DatabaseMigration, token).ConfigureAwait(false);

        await migration.MaintenanceGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(backups.BackupDirectory);
            var recovery = Path.Combine(backups.BackupDirectory, $"TaxPlanner-before-restore-{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}.tpbackup");
            backups.WriteBackup(recovery, password, null, token);
            token.ThrowIfCancellationRequested();
            if (source.Info.UserId is Guid user)
                DataMigrationService.MergeUser(migration.DatabasePath, staging.Path, user, replaceUser);
            else
                DataMigrationService.CopyDatabase(staging.Path, migration.DatabasePath, existingTarget: true);
            return new RestoreOutcome(source.Info, migrated, recovery);
        }
        catch (SqliteException) { throw new TaxDataException("복원 중 SQLite 작업이 실패했습니다. 기존 데이터는 유지됩니다."); }
        finally { migration.MaintenanceGate.Release(); }
    }, token);

    private BackupInspection Read(string file, string password, string destination, CancellationToken token)
    {
        using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length is <= 0 or > DataEncryptionService.MaxEnvelopeBytes)
            throw new TaxDataException("백업 파일 크기가 허용 범위를 벗어납니다.");
        var encrypted = new byte[(int)source.Length];
        source.ReadExactly(encrypted);
        token.ThrowIfCancellationRequested();
        var payload = encryption.Decrypt(encrypted, password);
        try
        {
            if (payload.Length < sizeof(int)) { throw InvalidMetadata(); }
            var size = BinaryPrimitives.ReadInt32LittleEndian(payload);
            if (size is <= 0 or > 4096 || size >= payload.Length - sizeof(int)) { throw InvalidMetadata(); }
            var info = JsonSerializer.Deserialize<BackupInfo>(payload.AsSpan(sizeof(int), size));
            if (info is not { FormatVersion: 1 } || info.CreatedAtUtc == default
                || string.IsNullOrWhiteSpace(info.DatabaseMigration) || info.UserId == Guid.Empty)
                throw InvalidMetadata();
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(payload.AsSpan(sizeof(int) + size));
            return new(info, Convert.ToHexString(SHA256.HashData(encrypted)));
        }
        catch (JsonException) { throw InvalidMetadata(); }
        finally { CryptographicOperations.ZeroMemory(payload); }
    }

    private static TaxDataException InvalidMetadata() => new("백업의 생성일, 버전 또는 데이터 범위를 확인할 수 없습니다.");
}
