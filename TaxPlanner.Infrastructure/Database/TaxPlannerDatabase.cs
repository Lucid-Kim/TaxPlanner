using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace TaxPlanner.Infrastructure.Database;

public sealed class TaxPlannerDatabase : IDbContextFactory<TaxPlannerDbContext>
{
    private readonly string databasePath;
    private readonly DbContextOptions<TaxPlannerDbContext> options;
    private readonly SemaphoreSlim initializationLock = new(1, 1);

    public TaxPlannerDatabase(string databasePath, string? backupDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        this.databasePath = Path.GetFullPath(databasePath);
        BackupDirectory = backupDirectory is null ? null : Path.GetFullPath(backupDirectory);
        options = new DbContextOptionsBuilder<TaxPlannerDbContext>()
            .UseSqlite(ConnectionString(this.databasePath, SqliteOpenMode.ReadWriteCreate))
            .Options;
    }

    public static string DefaultPath => TaxPlannerPaths.ForCurrentUser().Database;

    public TaxPlannerDbContext CreateDbContext() => new(options);
    internal string DatabasePath => databasePath;
    internal string? BackupDirectory { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await initializationLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(databasePath)!;
            Directory.CreateDirectory(directory);

            await using var context = CreateDbContext();
            var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
            if (!pending.Any())
            {
                return;
            }

            var existingFile = new FileInfo(databasePath);
            if (existingFile.Exists && existingFile.Length > 0)
            {
                await BackUpAsync(directory, cancellationToken).ConfigureAwait(false);
            }

            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            initializationLock.Release();
        }
    }

    private async Task BackUpAsync(string directory, CancellationToken cancellationToken)
    {
        var backupDirectory = BackupDirectory is null ? Path.Combine(directory, "Backups") : Path.Combine(BackupDirectory, "Migrations");
        Directory.CreateDirectory(backupDirectory);
        var backupName = FormattableString.Invariant($"TaxPlanner-{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid():N}.db");
        var backupPath = Path.Combine(backupDirectory, backupName);

        await using var source = new SqliteConnection(ConnectionString(databasePath, SqliteOpenMode.ReadOnly));
        await using var destination = new SqliteConnection(ConnectionString(backupPath, SqliteOpenMode.ReadWriteCreate));
        await source.OpenAsync(cancellationToken).ConfigureAwait(false);
        await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
        source.BackupDatabase(destination);
    }

    private static string ConnectionString(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();
}
