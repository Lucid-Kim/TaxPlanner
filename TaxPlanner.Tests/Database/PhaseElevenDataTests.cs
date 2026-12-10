using System.IO;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TaxPlanner.App.Services;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Infrastructure.Database;
using TaxPlanner.Infrastructure.Repositories;
using TaxPlanner.Infrastructure.Security;
using Xunit;

namespace TaxPlanner.Tests.Database;

public sealed class PhaseElevenDataTests
{
    private const string Password = "test-only-backup-password";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FullBackupRestoresLatestStateAndCreatesAnEncryptedRecoveryBackup()
    {
        using var data = await SqliteTestDatabase.CreateAsync();
        var repo = data.CreateRepository();
        var original = await SqliteTestDatabase.CreateTaxYearAsync(repo);
        var services = Services(data);
        var file = FileIn(data, "full.tpbackup");
        var created = await services.Backup.CreateAsync(file, Password, token: Token);
        Assert.Null(created.UserId);
        var later = await SqliteTestDatabase.CreateTaxYearAsync(repo);
        var prepared = await services.Restore.InspectAsync(file, Password, Token);
        Assert.Equal(created, prepared.Info);
        var outcome = await services.Restore.RestoreAsync(file, Password, prepared, token: Token);
        Assert.True(File.Exists(outcome.RecoveryBackupPath));
        Assert.NotNull(await repo.GetYearAsync(original, Token));
        Assert.Null(await repo.GetUserAsync(later.UserId, Token));
        var recovery = await services.Restore.InspectAsync(outcome.RecoveryBackupPath, Password, Token);
        Assert.Null(recovery.Info.UserId);
        File.Delete(outcome.RecoveryBackupPath);
        Directory.Delete(services.Backup.BackupDirectory);
    }

    [Fact]
    public async Task WrongPasswordTamperAndChangedBackupPreserveLiveData()
    {
        using var data = await SqliteTestDatabase.CreateAsync();
        var repo = data.CreateRepository();
        var owner = await SqliteTestDatabase.CreateTaxYearAsync(repo);
        var services = Services(data);
        var file = FileIn(data, "original.tpbackup");
        await services.Backup.CreateAsync(file, Password, token: Token);
        var prepared = await services.Restore.InspectAsync(file, Password, Token);
        await Assert.ThrowsAsync<TaxDataException>(() => services.Restore.InspectAsync(file, "wrong-passphrase", Token));
        var bytes = await File.ReadAllBytesAsync(file, Token);
        bytes[^1] ^= 0x80;
        await File.WriteAllBytesAsync(file, bytes, Token);
        await Assert.ThrowsAsync<TaxDataException>(() => services.Restore.RestoreAsync(file, Password, prepared, token: Token));
        await services.Backup.CreateAsync(file, Password, token: Token);
        await Assert.ThrowsAsync<TaxDataException>(() => services.Restore.RestoreAsync(file, Password, prepared, token: Token));
        Assert.NotNull(await repo.GetYearAsync(owner, Token));
        Assert.False(Directory.Exists(services.Backup.BackupDirectory));
    }

    [Fact]
    public async Task ScopedArchiveRestoresOnlyItsUserAndExistingDataRequiresExplicitReplacement()
    {
        using var data = await SqliteTestDatabase.CreateAsync();
        var repo = data.CreateRepository();
        var owner = await SqliteTestDatabase.CreateTaxYearAsync(repo);
        var other = await SqliteTestDatabase.CreateTaxYearAsync(repo);
        await new HouseholdRepository(data.CreateFactory()).SaveAsync(owner, other.UserId, "합성 가구", false, false, Token);
        var services = Services(data);
        var scopeArchive = FileIn(data, "user.tpbackup");
        await services.Backup.CreateAsync(scopeArchive, Password, owner.UserId, Token);
        var prepared = await services.Restore.InspectAsync(scopeArchive, Password, Token);
        Assert.Equal(owner.UserId, prepared.Info.UserId);
        await Assert.ThrowsAsync<TaxDataException>(() => services.Restore.RestoreAsync(scopeArchive, Password, prepared, token: Token));
        Assert.NotNull(await new HouseholdRepository(data.CreateFactory()).GetAsync(owner, Token));
        await services.Migration.DeleteUserDataAsync(owner.UserId, Token);
        Assert.Null(await repo.GetUserAsync(owner.UserId, Token));
        var recovery = await services.Restore.RestoreAsync(scopeArchive, Password, prepared, token: Token);
        Assert.NotNull(await repo.GetUserAsync(other.UserId, Token));
        Assert.NotNull(await repo.GetYearAsync(owner, Token));
        Assert.Null(await new HouseholdRepository(data.CreateFactory()).GetAsync(owner, Token));
        Assert.True(File.Exists(recovery.RecoveryBackupPath));
        ClearBackups(services.Backup);
    }

    [Fact]
    public async Task OlderBackupMigratesBeforeRestoreAndRejectsInventedSchemaObjects()
    {
        using var old = new SqliteTestDatabase();
        await using (var context = old.CreateFactory().CreateDbContext())
            await context.GetService<IMigrator>().MigrateAsync("20261209001843_FileImportHistory", Token);
        var oldRepo = old.CreateRepository();
        var owner = await SqliteTestDatabase.CreateTaxYearAsync(oldRepo);
        var oldServices = Services(old);
        var path = FileIn(old, "phase10.tpbackup");
        var info = await oldServices.Backup.CreateAsync(path, Password, token: Token);
        using var live = await SqliteTestDatabase.CreateAsync();
        var current = Services(live);
        var inspection = await current.Restore.InspectAsync(path, Password, Token);
        var result = await current.Restore.RestoreAsync(path, Password, inspection, token: Token);
        Assert.NotEqual(info.DatabaseMigration, result.Migration);
        Assert.NotNull(await live.CreateRepository().GetYearAsync(owner, Token));

        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = old.FilePath, Pooling = false }.ToString()))
        {
            await connection.OpenAsync(Token);
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE UnrecognizedBackupObject (Value TEXT)";
            await command.ExecuteNonQueryAsync(Token);
        }
        var malformed = FileIn(old, "unknown-schema.tpbackup");
        await oldServices.Backup.CreateAsync(malformed, Password, token: Token);
        await Assert.ThrowsAsync<TaxDataException>(() => current.Restore.InspectAsync(malformed, Password, Token));
        Assert.NotNull(await live.CreateRepository().GetYearAsync(owner, Token));
        ClearBackups(current.Backup);
    }

    [Fact]
    public async Task YearCopyCarriesStableFamilyIdentityAndClearsPriorYearEligibilityAndPayments()
    {
        using var data = await SqliteTestDatabase.CreateAsync();
        var repo = data.CreateRepository();
        var original = await SqliteTestDatabase.CreateTaxYearAsync(repo, 2025);
        var member = SqliteTestDatabase.NewFamilyMember(original, Guid.NewGuid());
        member.IncomeAmount = 55m;
        member.Eligibility = EligibilityStatus.Eligible;
        await repo.AddAsync(original, member, Token);
        await new TaxYearService(data.CreateFactory()).CreateAsync(original.UserId, 2026, 2025, Token);
        var copied = new TaxYearScope(original.UserId, 2026);
        var family = Assert.Single(await repo.ListAsync<FamilyMember>(copied, Token));
        Assert.Equal(member.PersonId, family.PersonId);
        Assert.NotEqual(member.Id, family.Id);
        Assert.Null(family.IncomeAmount);
        Assert.Equal(EligibilityStatus.Unknown, family.Eligibility);
        Assert.Empty(await repo.ListAsync<MonthlySalary>(copied, Token));
        Assert.Equal(55m, Assert.Single(await repo.ListAsync<FamilyMember>(original, Token)).IncomeAmount);
    }

    [Fact]
    public async Task TrustedRulesAndSavedInputsReproduceResultAndActualCorrectionsKeepBothEntries()
    {
        using var data = await SqliteTestDatabase.CreateAsync();
        var repo = data.CreateRepository();
        var current = await SqliteTestDatabase.CreateTaxYearAsync(repo);
        var previous = await SqliteTestDatabase.CreateTaxYearAsync(repo, 2025, current.UserId);
        var rules = new TaxRuleValidator();
        var manager = new TaxRuleVersionManager(repo, rules, new TaxRuleMigrationService(data.CreateFactory(), rules));
        var chosen = manager.Load(rules.Catalog.Single(rule => rule.TaxYear == 2026));
        var earlier = manager.Load(rules.Catalog.Single(rule => rule.TaxYear == 2025));
        Assert.Equal(TaxRuleStatus.Pending, rules.Validate(earlier).Release.Status);
        Assert.Throws<TaxRuleValidationException>(() => rules.Validate(chosen with { BaseJson = chosen.BaseJson.Replace("14000000", "14000001", StringComparison.Ordinal) }));
        await manager.SelectAsync(current, chosen, Token);
        await manager.SelectAsync(previous, earlier, Token);
        Assert.Equal(chosen, await manager.ResolveAsync((await repo.GetYearAsync(current, Token))!, Token));
        Assert.Single(await manager.ChangesAsync(current, Token));

        var input = Input(chosen);
        var estimate = new FinalTaxCalculator().Calculate(input);
        Assert.Equal(TaxCalculationStatus.Complete, estimate.Status);
        var history = new SettlementHistory(repo);
        await history.SaveAsync(current, SettlementBasis.Recorded, estimate, input, Token);
        var snapshot = Assert.Single(await history.ListAsync(current, Token));
        Assert.Equal(estimate.Balance.Total, history.Replay(snapshot).Balance.Total);
        Assert.Equal(chosen, snapshot.Input?.RulePackage);
        var oldEstimate = new FinalTaxCalculator().Calculate(Input(earlier));
        Assert.Equal(TaxCalculationStatus.Incomplete, oldEstimate.Status);
        Assert.Null(oldEstimate.IncomeTax);

        var actual = new FiledSettlement(50_000_000m, 4_000_000m, 400_000m, 3_100_000m, 310_000m, 1_800_000m, 600_000m, 990_000m);
        await history.SaveFiledAsync(previous, actual, token: Token);
        var first = Assert.Single(await history.ListAsync(previous, Token));
        await history.SaveFiledAsync(previous, actual with { ActualBalance = 980_000m }, first.Record.Id, Token);
        var records = await history.ListAsync(previous, Token);
        Assert.Equal(2, records.Count);
        Assert.Equal(first.Record.Id, records[0].CorrectsId);
        Assert.Equal(990_000m, records[1].Totals.Balance);
        Assert.Equal(-10_000m, new AnnualComparisonService().Compare(records[1], records[0]).Amounts.Last().Difference);
    }

    private static AnnualSettlementInput Input(TaxRulePackage package) => new()
    {
        TaxYear = package.TaxYear, IsResident = true, RulePackage = package, Choice = SettlementDeductionChoice.Itemized,
        Employments = [new(Guid.NewGuid(), new(50_000_000m, 0m), 4_000_000m, 400_000m) { StartedOn = new(package.TaxYear, 1, 1) }],
        IncomeDeductions = new()
        {
            Personal = new() { TaxpayerBirthDate = new(1985, 4, 9), TaxpayerHasStatutoryDisability = false,
                IsWoman = false, HasLegalSpouse = false, IsHeadOfHousehold = false, Dependents = [] },
            PublicPension = new(0m, 0m), SocialInsurance = new(0m, 0m, 0m),
            Housing = new() { SavingsDeposits = 0m, Rental = new(0m), Mortgage = new(0m) }, CardPurchases = [], Other = [],
        },
        Credits = TaxCreditDetails.None,
    };

    private static (DataMigrationService Migration, BackupService Backup, RestoreService Restore) Services(SqliteTestDatabase database)
    {
        var migration = new DataMigrationService(database.CreateFactory());
        var encryption = new DataEncryptionService();
        var backup = new BackupService(migration, encryption);
        return (migration, backup, new(migration, backup, encryption));
    }

    private static string FileIn(SqliteTestDatabase database, string name) => Path.Combine(Path.GetDirectoryName(database.FilePath)!, name);

    private static void ClearBackups(BackupService backup)
    {
        foreach (var file in Directory.GetFiles(backup.BackupDirectory)) { File.Delete(file); }
        Directory.Delete(backup.BackupDirectory);
    }
}
