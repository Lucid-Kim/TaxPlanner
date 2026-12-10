using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using Xunit;

namespace TaxPlanner.Tests.Database;

public sealed class DatabaseMigrationTests
{
    [Fact]
    public async Task ReopeningAndReapplyingMigrationsPreservesExactDecimalsAndNulls()
    {
        const decimal exactLarge = 1_234_567_890_123_456_789_012_345.6789m;
        const decimal exactSmall = 0.0000000000000000000000000001m;
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var scope = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var employment = await SqliteTestDatabase.CreateEmploymentAsync(repository, scope);
        var salary = new MonthlySalary
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            EmploymentRecordId = employment.Id,
            Month = 1,
            DataKind = DataKind.Actual,
            Amounts = new SalaryAmounts { BasicPay = 1m },
        };
        await repository.AddAsync(scope, salary, ct);
        salary.Amounts = new SalaryAmounts { BasicPay = exactLarge, Bonus = 0m, WithheldIncomeTax = exactSmall };
        Assert.True(await repository.UpdateAsync(scope, salary, ct));

        Assert.True(File.Exists(database.FilePath));
        var reopened = database.CreateFactory();
        await reopened.InitializeAsync(ct);
        await using (var context = reopened.CreateDbContext())
        {
            Assert.NotEmpty(await context.Database.GetAppliedMigrationsAsync(ct));
            Assert.Empty(await context.Database.GetPendingMigrationsAsync(ct));
            Assert.Equal("text", await context.Database.SqlQueryRaw<string>(
                """SELECT typeof("Amounts_BasicPay") AS "Value" FROM "MonthlySalaries" """).SingleAsync(ct));
        }

        var recreatedRepository = database.CreateRepository();
        var saved = Assert.IsType<MonthlySalary>(
            await recreatedRepository.GetAsync<MonthlySalary>(scope, salary.Id, ct));
        Assert.Equal(exactLarge, saved.Amounts.BasicPay);
        Assert.Equal(0m, saved.Amounts.Bonus);
        Assert.Null(saved.Amounts.NonTaxablePay);
        Assert.Equal(exactSmall, saved.Amounts.WithheldIncomeTax);
    }

    [Fact]
    public async Task BacksUpAnExistingDatabaseBeforeApplyingPendingMigrations()
    {
        using var database = new SqliteTestDatabase();
        var ct = TestContext.Current.CancellationToken;
        await using var existing = new SqliteConnection(ConnectionString(database.FilePath, SqliteOpenMode.ReadWriteCreate));
        await existing.OpenAsync(ct);
        using var command = existing.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;
            PRAGMA wal_autocheckpoint = 0;
            CREATE TABLE MigrationProbe (Value TEXT NOT NULL);
            INSERT INTO MigrationProbe VALUES ('synthetic-before-migration');
            """;
        await command.ExecuteNonQueryAsync(ct);

        var initializer = database.CreateFactory();
        await initializer.InitializeAsync(ct);
        await initializer.InitializeAsync(ct);

        var backupPath = Assert.Single(Directory.GetFiles(database.BackupDirectoryPath, "TaxPlanner-*.db"));
        await using var backup = new SqliteConnection(ConnectionString(backupPath, SqliteOpenMode.ReadOnly));
        await backup.OpenAsync(ct);
        using var backupCommand = backup.CreateCommand();
        backupCommand.CommandText = "SELECT Value FROM MigrationProbe";
        Assert.Equal("synthetic-before-migration", await backupCommand.ExecuteScalarAsync(ct));

        command.CommandText = "SELECT Value FROM MigrationProbe";
        Assert.Equal("synthetic-before-migration", await command.ExecuteScalarAsync(ct));
        await using var migrated = initializer.CreateDbContext();
        Assert.NotEmpty(await migrated.Database.GetAppliedMigrationsAsync(ct));
        Assert.Empty(await migrated.Database.GetPendingMigrationsAsync(ct));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ForeignKeysRejectFamilyOrEmploymentOutsideTheAnnualScope(bool otherUser, bool family)
    {
        using var database = await SqliteTestDatabase.CreateAsync();
        var repository = database.CreateRepository();
        var ct = TestContext.Current.CancellationToken;
        var owner = await SqliteTestDatabase.CreateTaxYearAsync(repository);
        var other = otherUser
            ? await SqliteTestDatabase.CreateTaxYearAsync(repository)
            : await SqliteTestDatabase.CreateTaxYearAsync(repository, owner.TaxYear - 1, owner.UserId);

        await using var context = database.CreateFactory().CreateDbContext();
        if (family)
        {
            var member = SqliteTestDatabase.NewFamilyMember(owner, Guid.NewGuid());
            await repository.AddAsync(owner, member, ct);
            context.Add(new MedicalExpense
            {
                UserId = other.UserId,
                TaxYear = other.TaxYear,
                FamilyMemberId = member.Id,
                Amount = 1m,
            });
        }
        else
        {
            var employment = await SqliteTestDatabase.CreateEmploymentAsync(repository, owner);
            context.Add(new MonthlySalary
            {
                UserId = other.UserId,
                TaxYear = other.TaxYear,
                EmploymentRecordId = employment.Id,
                Month = 1,
                Amounts = new SalaryAmounts { BasicPay = 1m },
            });
        }

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
        var sqliteError = Assert.IsType<SqliteException>(error.InnerException);
        Assert.Equal(787, sqliteError.SqliteExtendedErrorCode); // SQLITE_CONSTRAINT_FOREIGNKEY
    }

    private static string ConnectionString(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();
}
