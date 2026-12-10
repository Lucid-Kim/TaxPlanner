using System.IO;
using Microsoft.Data.Sqlite;
using TaxPlanner.App.Services;
using TaxPlanner.Infrastructure.Database;
using TaxPlanner.Infrastructure.Security;
using Xunit;

namespace TaxPlanner.Tests.Database;

public sealed class ReleaseStorageFaultTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CorruptExistingDatabaseRemainsUntouchedWhenInitializationFails()
    {
        using var database = new SqliteTestDatabase();
        var broken = "synthetic corrupt input"u8.ToArray();
        await File.WriteAllBytesAsync(database.FilePath, broken, Token);
        await Assert.ThrowsAsync<SqliteException>(() => database.CreateFactory().InitializeAsync(Token));
        Assert.Equal(broken, await File.ReadAllBytesAsync(database.FilePath, Token));
    }

    [Theory]
    [InlineData(false, 13)] // SQLITE_FULL
    [InlineData(true, 8)] // SQLITE_READONLY
    public async Task SqliteCapacityOrReadOnlyWriteFailureLeavesExistingProfilesIntact(bool readOnly, int errorCode)
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database.FilePath, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, Pooling = false,
        }.ToString()))
        {
            await connection.OpenAsync(Token);
            if (!readOnly)
            {
                await using var settings = connection.CreateCommand();
                settings.CommandText = "PRAGMA page_count";
                var pages = Convert.ToInt64(await settings.ExecuteScalarAsync(Token), System.Globalization.CultureInfo.InvariantCulture);
                settings.CommandText = FormattableString.Invariant($"PRAGMA max_page_count={pages}");
                await settings.ExecuteNonQueryAsync(Token);
            }
            await using var update = connection.CreateCommand();
            update.CommandText = "UPDATE UserProfiles SET DisplayName=hex(zeroblob(1048576))";
            var error = await Assert.ThrowsAsync<SqliteException>(() => update.ExecuteNonQueryAsync(Token));
            Assert.Equal(errorCode, error.SqliteErrorCode);
        }
        Assert.Equal("테스트 사용자", (await repository.GetUserAsync(scope.UserId, Token))!.DisplayName);
    }

    [Fact]
    public async Task AutomaticBackupUsesProtectedCredentialAndRespectsRetention()
    {
        const string password = "synthetic automatic backup password";
        using var database = await SqliteTestDatabase.CreateAsync();
        var migration = new DataMigrationService(database.CreateFactory());
        var encryption = new DataEncryptionService();
        var backup = new BackupService(migration, encryption);
        var path = Path.Combine(Path.GetDirectoryName(database.FilePath)!, "auto-test.json");
        var automatic = new AutomaticBackupService(backup, path);
        await automatic.ConfigureAsync(true, 1, password, Token);
        Assert.DoesNotContain(password, await File.ReadAllTextAsync(path, Token), StringComparison.Ordinal);
        Assert.True(await automatic.RunDueAsync(Token));
        Assert.False(await automatic.RunDueAsync(Token));
        await backup.CreateScheduledAsync(password, 1, Token);
        var file = Assert.Single(Directory.EnumerateFiles(backup.BackupDirectory, "TaxPlanner-auto-*.tpbackup"));
        Assert.Null((await new RestoreService(migration, backup, encryption).InspectAsync(file, password, Token)).Info.UserId);
        await automatic.ConfigureAsync(false, 1, "", Token);
        Assert.False(await automatic.RunDueAsync(Token));
    }
}
