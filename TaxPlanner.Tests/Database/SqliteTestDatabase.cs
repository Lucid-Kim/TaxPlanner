using System.IO;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Database;
using TaxPlanner.Infrastructure.Repositories;
using Xunit;

namespace TaxPlanner.Tests.Database;

internal sealed class SqliteTestDatabase : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("TaxPlanner.Tests-");

    public string FilePath => Path.Combine(directory.FullName, "TaxPlanner.db");
    public string BackupDirectoryPath => Path.Combine(directory.FullName, "Backups");

    public TaxDataRepository CreateRepository() => new(CreateFactory());

    public TaxPlannerDatabase CreateFactory() => new(FilePath);

    public static async Task<SqliteTestDatabase> CreateAsync()
    {
        var database = new SqliteTestDatabase();

        try
        {
            await database.CreateFactory().InitializeAsync(TestContext.Current.CancellationToken);
            return database;
        }
        catch
        {
            database.Dispose();
            throw;
        }
    }

    public static async Task<TaxYearScope> CreateTaxYearAsync(
        TaxDataRepository repository, int taxYear = 2026, Guid? userId = null)
    {
        var ct = TestContext.Current.CancellationToken;
        if (userId is null)
        {
            var user = new UserProfile { DisplayName = "테스트 사용자" };
            await repository.SaveUserAsync(user, ct);
            userId = user.Id;
        }

        var scope = new TaxYearScope(userId.Value, taxYear);
        await repository.SaveYearAsync(scope, new TaxYearProfile { UserId = scope.UserId, TaxYear = taxYear }, ct);
        return scope;
    }

    public static async Task<EmploymentRecord> CreateEmploymentAsync(
        TaxDataRepository repository,
        TaxYearScope scope)
    {
        var employment = new EmploymentRecord
        {
            UserId = scope.UserId,
            TaxYear = scope.TaxYear,
            CompanyName = "테스트 근무지",
            HiredOn = new DateOnly(scope.TaxYear, 1, 1),
            Role = EmploymentRole.Primary,
        };
        await repository.AddAsync(scope, employment, TestContext.Current.CancellationToken);
        return employment;
    }

    public static FamilyMember NewFamilyMember(TaxYearScope scope, Guid personId) => new()
    {
        UserId = scope.UserId,
        TaxYear = scope.TaxYear,
        PersonId = personId,
        DisplayName = "테스트 가족",
        BirthDate = new DateOnly(2000, 1, 1),
        Relationship = FamilyRelationship.Child,
    };

    public void Dispose()
    {
        var archives = Path.Combine(directory.FullName, "EncryptedBackups");
        if (Directory.Exists(archives)) { DeleteFilesAndDirectory(new DirectoryInfo(archives)); }
        if (Directory.Exists(BackupDirectoryPath))
        {
            DeleteFilesAndDirectory(new DirectoryInfo(BackupDirectoryPath));
        }

        DeleteFilesAndDirectory(directory);
    }

    private static void DeleteFilesAndDirectory(DirectoryInfo target)
    {
        foreach (var file in target.EnumerateFiles())
        {
            file.Delete();
        }

        target.Delete();
    }
}
