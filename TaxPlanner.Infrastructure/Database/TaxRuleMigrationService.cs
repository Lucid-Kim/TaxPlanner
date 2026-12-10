using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Infrastructure.Database;

public sealed class TaxRuleMigrationService(IDbContextFactory<TaxPlannerDbContext> factory, TaxRuleValidator validator)
{
    public async Task SelectAsync(TaxYearScope scope, TaxRulePackage package, CancellationToken token = default)
    {
        var rules = validator.Validate(package);
        if (scope.TaxYear != package.TaxYear || rules.Release.Status is TaxRuleStatus.Draft or TaxRuleStatus.Unsupported)
            throw new TaxDataException("귀속연도가 일치하는 검증된 범위의 세법 버전을 선택해 주세요.");

        var json = validator.Serialize(package);
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        var year = await db.TaxYearProfiles.SingleOrDefaultAsync(row => row.UserId == scope.UserId && row.TaxYear == scope.TaxYear, token)
            .ConfigureAwait(false) ?? throw new TaxDataException("현재 사용자와 귀속연도를 확인해 주세요.");
        var previous = year.TaxRuleVersion;
        var registered = await db.TaxRuleSets.FindAsync([scope.TaxYear, package.Version], token).ConfigureAwait(false);
        if (registered is null)
            db.TaxRuleSets.Add(new TaxRuleSet { TaxYear = scope.TaxYear, Version = package.Version, JsonContent = json,
                SourceReference = rules.Basic.ProgressiveTax.Sources.FirstOrDefault()?.Url });
        else if (registered.JsonContent != json)
            throw new TaxDataException("같은 세법 버전의 저장된 내용이 다릅니다. 기존 버전을 보존합니다.");
        if (previous != package.Version)
        {
            year.TaxRuleVersion = package.Version;
            db.Set<TaxRuleVersionChange>().Add(new TaxRuleVersionChange { UserId = scope.UserId, TaxYear = scope.TaxYear,
                PreviousVersion = previous, SelectedVersion = package.Version });
        }
        try { await db.SaveChangesAsync(token).ConfigureAwait(false); }
        catch (DbUpdateException) { throw new TaxDataException("현재 귀속연도의 세법 버전을 저장하지 못했습니다."); }
        await tx.CommitAsync(token).ConfigureAwait(false);
    }
}
