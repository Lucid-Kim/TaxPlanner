using System.IO;
using System.Text;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.App.Services;

public sealed class TaxRuleVersionManager(ITaxDataRepository repository, TaxRuleValidator validator, TaxRuleMigrationService migration)
{
    public IReadOnlyList<TaxRuleRelease> Catalog => validator.Catalog;

    public Task<IReadOnlyList<TaxRuleVersionChange>> ChangesAsync(TaxYearScope scope, CancellationToken token = default) =>
        repository.ListAsync<TaxRuleVersionChange>(scope, token);

    public async Task<TaxRulePackage?> ResolveAsync(TaxYearProfile profile, CancellationToken token = default)
    {
        var releases = Catalog.Where(item => item.TaxYear == profile.TaxYear).ToArray();
        if (profile.TaxRuleVersion is null)
            return InitialVersion(releases) is { } primary ? validator.ReadBundled(primary) : null;

        var record = await repository.GetRuleSetAsync(profile.TaxYear, profile.TaxRuleVersion, token).ConfigureAwait(false)
            ?? throw new TaxRuleValidationException("이 귀속연도에서 선택했던 세법 버전이 보관되어 있지 않습니다.");
        if (releases.Any(item => item.Version == record.Version))
        {
            var package = validator.Parse(record.JsonContent);
            if (package.Version != record.Version || package.TaxYear != profile.TaxYear)
                throw new TaxRuleValidationException("저장된 세법 버전과 규칙 파일이 일치하지 않습니다.");
            validator.Validate(package);
            return package;
        }

        // 이전 앱은 스냅샷 외래키에 기본 규칙 버전만 기록했다.
        foreach (var release in releases)
            if (TaxRuleValidator.Fingerprint(record.JsonContent) == release.BaseDocument.Sha256)
                return validator.ReadBundled(release);
        throw new TaxRuleValidationException("저장된 이전 세법 규칙을 신뢰 목록에서 확인할 수 없습니다.");
    }

    public TaxRulePackage Load(TaxRuleRelease release) => validator.ReadBundled(release);

    public static TaxRuleRelease? InitialVersion(IEnumerable<TaxRuleRelease> releases) => releases
        .Where(item => item.Status is TaxRuleStatus.Verified or TaxRuleStatus.Pending)
        .OrderBy(item => item.PublishedOn).ThenBy(item => item.Version, StringComparer.Ordinal).FirstOrDefault();

    public async Task<TaxRulePackage> InspectExternalAsync(string path, CancellationToken token = default)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        if (file.Length is <= 0 or > TaxRuleValidator.MaximumPackageBytes)
            throw new TaxRuleValidationException("세법 규칙 파일 크기가 허용 범위를 벗어납니다.");
        using var text = new StreamReader(file, new UTF8Encoding(false, true));
        var package = validator.Parse(await text.ReadToEndAsync(token).ConfigureAwait(false));
        validator.Validate(package);
        return package;
    }

    public Task SelectAsync(TaxYearScope scope, TaxRulePackage package, CancellationToken token = default) =>
        migration.SelectAsync(scope, package, token);
}
