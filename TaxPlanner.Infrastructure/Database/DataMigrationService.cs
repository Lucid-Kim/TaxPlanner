using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Database;

public sealed class DataMigrationService(TaxPlannerDatabase database)
{
    internal string DatabasePath => database.DatabasePath;
    internal string? BackupDirectory => database.BackupDirectory;
    internal SemaphoreSlim MaintenanceGate { get; } = new(1, 1);

    public async Task<string> ValidateAndMigrateAsync(string path, string expectedMigration, CancellationToken token = default)
    {
        var target = new TaxPlannerDatabase(path);
        var applied = ReadMigration(path);
        await using var context = target.CreateDbContext();
        var known = context.Database.GetMigrations().ToArray();
        if (applied.Length is 0 || applied[^1] != expectedMigration || applied.Length > known.Length
            || !applied.SequenceEqual(known.Take(applied.Length)))
            throw new TaxDataException("이 버전에서 확인할 수 없는 백업 데이터베이스의 마이그레이션 이력입니다.");

        using var reference = new StagedDatabase(Path.GetDirectoryName(path));
        await using (var referenceContext = new TaxPlannerDatabase(reference.Path).CreateDbContext())
            await referenceContext.GetService<IMigrator>().MigrateAsync(applied[^1], token).ConfigureAwait(false);
        CompareSchemas(path, reference.Path);
        using (var connection = Open(path, SqliteOpenMode.ReadOnly)) { CheckIntegrity(connection, null); }
        if (applied.Length < known.Length)
        {
            await context.Database.MigrateAsync(token).ConfigureAwait(false);
            await using var referenceContext = new TaxPlannerDatabase(reference.Path).CreateDbContext();
            await referenceContext.Database.MigrateAsync(token).ConfigureAwait(false);
            CompareSchemas(path, reference.Path);
        }
        using (var connection = Open(path, SqliteOpenMode.ReadOnly)) { CheckIntegrity(connection, null); }
        return known[^1];
    }

    public async Task DeleteUserDataAsync(Guid userId, CancellationToken token = default)
    {
        if (userId == Guid.Empty) { throw new TaxDataException("삭제할 사용자 프로필을 선택해 주세요."); }
        await MaintenanceGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var connection = Open(DatabasePath, SqliteOpenMode.ReadWrite);
            Execute(connection, null, "PRAGMA secure_delete=ON");
            using var transaction = connection.BeginTransaction();
            DeleteRows(connection, transaction, userId, keep: false);
            CheckIntegrity(connection, transaction);
            transaction.Commit();
            Execute(connection, null, "PRAGMA wal_checkpoint(TRUNCATE)");
        }
        finally { MaintenanceGate.Release(); }
    }

    public async Task DeleteAllUserDataAsync(CancellationToken token = default)
    {
        await MaintenanceGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var connection = Open(DatabasePath, SqliteOpenMode.ReadWrite);
            Execute(connection, null, "PRAGMA secure_delete=ON");
            using var transaction = connection.BeginTransaction();
            foreach (var table in OrderedTables(connection, transaction).Reverse())
                if (table != "TaxRuleSets") { Execute(connection, transaction, $"DELETE FROM {Name(table)}"); }
            CheckIntegrity(connection, transaction);
            transaction.Commit();
            Execute(connection, null, "PRAGMA wal_checkpoint(TRUNCATE)");
        }
        finally { MaintenanceGate.Release(); }
    }

    internal static void RestrictToUser(string path, Guid user)
    {
        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        if (!HasUser(connection, null, user)) { throw new TaxDataException("백업할 사용자 프로필을 찾을 수 없습니다."); }
        Execute(connection, null, "PRAGMA secure_delete=ON");
        using (var transaction = connection.BeginTransaction())
        {
            DeleteRows(connection, transaction, user, keep: true);
            CheckIntegrity(connection, transaction);
            transaction.Commit();
        }
        // Freelist에도 다른 사용자의 과거 페이지가 남지 않게 독립본을 재작성한다.
        Execute(connection, null, "VACUUM");
        Execute(connection, null, "PRAGMA journal_mode=DELETE");
    }

    internal static void MergeUser(string targetPath, string sourcePath, Guid user, bool replace)
    {
        using var connection = Open(targetPath, SqliteOpenMode.ReadWrite);
        Execute(connection, null, "ATTACH DATABASE $source AS imported", ("$source", sourcePath));
        if (Scalar(connection, null, "SELECT COUNT(*) FROM imported.UserProfiles") is not long count || count != 1
            || Scalar(connection, null, "SELECT COUNT(*) FROM imported.UserProfiles WHERE Id=$id COLLATE NOCASE", ("$id", user)) is not 1L)
            throw new TaxDataException("백업의 사용자 범위와 저장된 프로필이 일치하지 않습니다.");

        using var transaction = connection.BeginTransaction();
        if (HasUser(connection, transaction, user))
        {
            if (!replace) { throw new TaxDataException("같은 사용자 프로필이 있습니다. 사용자 자료 교체를 선택해 주세요."); }
            DeleteRows(connection, transaction, user, keep: false);
        }
        if (Scalar(connection, transaction, """
            SELECT COUNT(*) FROM imported.TaxRuleSets s JOIN main.TaxRuleSets t USING(TaxYear,Version)
            WHERE s.JsonContent IS NOT t.JsonContent
            """) is not 0L)
            throw new TaxDataException("동일한 이름의 세법 버전 내용이 서로 달라 사용자 자료를 병합할 수 없습니다.");

        Execute(connection, transaction, """
            INSERT INTO main.TaxRuleSets SELECT s.* FROM imported.TaxRuleSets s
            WHERE NOT EXISTS (SELECT 1 FROM main.TaxRuleSets t WHERE t.TaxYear=s.TaxYear AND t.Version=s.Version)
            """);
        foreach (var table in OrderedTables(connection, transaction))
            if (table is not ("TaxRuleSets" or "HouseholdMembers" or "SharedHouseholdDependents"))
                Execute(connection, transaction, $"INSERT INTO main.{Name(table)} SELECT * FROM imported.{Name(table)}");
        CheckIntegrity(connection, transaction);
        transaction.Commit();
    }

    private static void DeleteRows(SqliteConnection connection, SqliteTransaction transaction, Guid user, bool keep)
    {
        foreach (var table in OrderedTables(connection, transaction).Reverse())
        {
            if (table == "TaxRuleSets") { continue; }
            var clause = table switch
            {
                "HouseholdMembers" when keep => "1 = 1",
                "SharedHouseholdDependents" when keep => "1 = 1",
                "HouseholdMembers" => "HouseholdId IN (SELECT HouseholdId FROM HouseholdMembers WHERE UserId=$id COLLATE NOCASE)",
                "SharedHouseholdDependents" => "PrimaryUserId=$id COLLATE NOCASE OR SpouseUserId=$id COLLATE NOCASE",
                _ => $"{(table == "UserProfiles" ? "Id" : "UserId")} {(keep ? "<>" : "=")} $id COLLATE NOCASE",
            };
            Execute(connection, transaction, $"DELETE FROM {Name(table)} WHERE {clause}", ("$id", user));
        }
    }

    internal static void CopyDatabase(string sourcePath, string targetPath, bool existingTarget = false)
    {
        using var source = Open(sourcePath, SqliteOpenMode.ReadOnly);
        using var target = Open(targetPath, existingTarget ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate);
        source.BackupDatabase(target);
    }

    internal static string[] ReadMigration(string path)
    {
        using var input = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[16];
        if (input.Read(signature) != signature.Length || !signature.SequenceEqual("SQLite format 3\0"u8))
            throw new TaxDataException("백업의 SQLite 파일 형식을 확인할 수 없습니다.");
        using var connection = Open(path, SqliteOpenMode.ReadOnly);
        return ReadStrings(connection, null, "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId", 0).ToArray();
    }

    internal static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, ForeignKeys = true, Pooling = false, DefaultTimeout = 10,
        }.ToString());
        try { connection.Open(); return connection; }
        catch { connection.Dispose(); throw; }
    }

    private static void CompareSchemas(string actual, string expected)
    {
        const string schema = "SELECT type || '|' || name || '|' || sql FROM sqlite_schema WHERE name NOT LIKE 'sqlite_%' AND sql IS NOT NULL ORDER BY type,name";
        using var a = Open(actual, SqliteOpenMode.ReadOnly);
        using var b = Open(expected, SqliteOpenMode.ReadOnly);
        if (!ReadStrings(a, null, schema, 0).SequenceEqual(ReadStrings(b, null, schema, 0)))
            throw new TaxDataException("백업에 해당 마이그레이션과 일치하지 않는 데이터베이스 구조가 있습니다.");
    }

    private static IReadOnlyList<string> OrderedTables(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var tables = ReadStrings(connection, transaction,
            "SELECT name FROM main.sqlite_schema WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '__EFMigrations%' ORDER BY name", 0);
        var dependencies = tables.ToDictionary(table => table,
            table => ReadStrings(connection, transaction, $"PRAGMA main.foreign_key_list({Name(table)})", 2));
        var ordered = new List<string>();
        var added = new HashSet<string>(StringComparer.Ordinal);
        while (added.Count < tables.Count)
        {
            var ready = tables.Where(table => !added.Contains(table) && dependencies[table].All(added.Contains)).ToArray();
            if (ready.Length == 0) { throw new TaxDataException("데이터베이스의 외래키 순서를 확인할 수 없습니다."); }
            ordered.AddRange(ready);
            added.UnionWith(ready);
        }
        return ordered;
    }

    internal static void CheckIntegrity(SqliteConnection connection, SqliteTransaction? transaction)
    {
        if (!ReadStrings(connection, transaction, "PRAGMA main.integrity_check(1)", 0).SequenceEqual(["ok"]))
            throw new TaxDataException("백업 데이터베이스 무결성 검사를 통과하지 못했습니다.");
        using var command = Command(connection, transaction, "PRAGMA main.foreign_key_check");
        using var reader = command.ExecuteReader();
        if (reader.Read()) { throw new TaxDataException("백업 데이터베이스에 연결되지 않은 참조가 있습니다."); }
    }

    private static bool HasUser(SqliteConnection connection, SqliteTransaction? transaction, Guid id) =>
        Scalar(connection, transaction, "SELECT COUNT(*) FROM UserProfiles WHERE Id=$id COLLATE NOCASE", ("$id", id)) is 1L;

    private static string Name(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    private static List<string> ReadStrings(SqliteConnection connection, SqliteTransaction? transaction, string sql, int index)
    {
        using var command = Command(connection, transaction, sql);
        using var reader = command.ExecuteReader();
        var result = new List<string>();
        while (reader.Read()) { result.Add(reader.GetString(index)); }
        return result;
    }

    private static object? Scalar(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        return command.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        params (string Name, object Value)[] parameters)
    {
        using var command = Command(connection, transaction, sql, parameters);
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (key, value) in parameters) { command.Parameters.AddWithValue(key, value); }
        return command;
    }
}

internal sealed class StagedDatabase(string? directory) : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(directory ?? System.IO.Path.GetTempPath(), $".taxplanner-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            try { File.Delete(Path + suffix); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
