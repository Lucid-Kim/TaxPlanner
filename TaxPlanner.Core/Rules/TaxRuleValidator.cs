using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxPlanner.Core.Rules;

public sealed record RuleDocument(string File, string Sha256);

public sealed record TaxRuleRelease(int TaxYear, string Version, TaxRuleStatus Status, string Strategy,
    DateOnly EffectiveFrom, DateOnly EffectiveThrough, DateOnly PublishedOn, bool IsDefault,
    IReadOnlyList<string> Changes, RuleDocument BaseDocument, RuleDocument? DeductionDocument, RuleDocument? CreditDocument)
{
    [JsonIgnore]
    public string Caption => $"{Version} · {Status switch { TaxRuleStatus.Verified => "검증 완료", TaxRuleStatus.Pending => "일부 검증 대기", TaxRuleStatus.Draft => "미확정", _ => "미지원" }}";
}

public sealed record TaxRulePackage(int FormatVersion, int TaxYear, string Version, string BaseJson, string? DeductionJson, string? CreditJson);

public sealed record ValidatedTaxRules(TaxRuleRelease Release, TaxYearRules Basic, IncomeDeductionRules? Deductions, TaxCreditRules? Credits);

public sealed class TaxRuleValidator
{
    public const string EmploymentStrategy = "employment-v1";
    private const int MaximumText = 262144;
    public const int MaximumPackageBytes = 2 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16,
        Converters = { new JsonStringEnumConverter<TaxRuleStatus>(allowIntegerValues: false) },
    };
    private static readonly Lazy<IReadOnlyList<TaxRuleRelease>> Trusted = new(ReadManifest);
    private static readonly ConditionalWeakTable<TaxRulePackage, ValidatedTaxRules> Validated = new();

    public IReadOnlyList<TaxRuleRelease> Catalog => Trusted.Value;

    public TaxRulePackage ReadBundled(TaxRuleRelease release, string? root = null)
    {
        var trusted = Find(release.TaxYear, release.Version);
        var package = new TaxRulePackage(1, trusted.TaxYear, trusted.Version, Read(trusted.BaseDocument)!,
            Read(trusted.DeductionDocument), Read(trusted.CreditDocument));
        Validate(package);
        return package;

        string? Read(RuleDocument? document)
        {
            if (document is null) { return null; }
            using var content = TaxRuleFiles.Open(document.File, root);
            if (content.Length > MaximumText * 4L) { throw Invalid(); }
            using var reader = new StreamReader(content, Utf8, detectEncodingFromByteOrderMarks: true);
            return Normalize(reader.ReadToEnd());
        }
    }

    public TaxRulePackage Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Utf8.GetByteCount(json) > MaximumPackageBytes) { throw Invalid(); }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object || HasDuplicates(document.RootElement)
                || !document.RootElement.TryGetProperty("deductionJson", out _) || !document.RootElement.TryGetProperty("creditJson", out _)) { throw Invalid(); }
            var package = JsonSerializer.Deserialize<TaxRulePackage>(json, Options) ?? throw Invalid();
            return package with { BaseJson = Normalize(package.BaseJson),
                DeductionJson = package.DeductionJson is { } deduction ? Normalize(deduction) : null,
                CreditJson = package.CreditJson is { } credit ? Normalize(credit) : null };
        }
        catch (JsonException) { throw Invalid(); }
    }

    public string Serialize(TaxRulePackage package)
    {
        Validate(package);
        return JsonSerializer.Serialize(package, Options);
    }

    public ValidatedTaxRules Validate(TaxRulePackage package) => Validated.GetValue(package, ValidatePackage);

    private static ValidatedTaxRules ValidatePackage(TaxRulePackage package)
    {
        if (package.FormatVersion != 1 || string.IsNullOrWhiteSpace(package.Version)) { throw Invalid(); }
        var release = FindTrusted(package.TaxYear, package.Version);
        if (release.Strategy != EmploymentStrategy) { throw new TaxRuleValidationException("이 세법 계산 전략은 현재 앱 버전에서 지원하지 않습니다."); }
        Verify(package.BaseJson, release.BaseDocument);
        Verify(package.DeductionJson, release.DeductionDocument);
        Verify(package.CreditJson, release.CreditDocument);
        using var basic = new MemoryStream(Utf8.GetBytes(package.BaseJson));
        using var deduction = package.DeductionJson is null ? null : new MemoryStream(Utf8.GetBytes(package.DeductionJson));
        var taxRules = new TaxRuleProvider().Load(basic, package.TaxYear);
        var deductionRules = deduction is null ? null : new IncomeDeductionRuleProvider().Load(deduction, package.TaxYear);
        var creditRules = package.CreditJson is null ? null : new TaxCreditRuleProvider().Parse(package.CreditJson, package.TaxYear);
        if (release.Status == TaxRuleStatus.Verified && (deductionRules is null || creditRules is null)) { throw Invalid(); }
        return new(release, taxRules, deductionRules, creditRules);
    }

    public TaxRuleRelease Find(int year, string version) => FindTrusted(year, version);

    private static TaxRuleRelease FindTrusted(int year, string version) => Trusted.Value.SingleOrDefault(item => item.TaxYear == year && item.Version == version)
        ?? throw new TaxRuleValidationException("앱의 신뢰 목록에 없는 귀속연도 또는 세법 버전입니다.");

    public static string Fingerprint(string text) => Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(Normalize(text))));

    private static string Normalize(string text) => text?.Replace("\r\n", "\n", StringComparison.Ordinal) ?? throw Invalid();

    private static void Verify(string? content, RuleDocument? expected)
    {
        if (expected is null && content is null) { return; }
        if (expected is null || content is not { Length: > 0 and <= MaximumText }
            || !string.Equals(Fingerprint(content), expected.Sha256, StringComparison.Ordinal))
            throw new TaxRuleValidationException("세법 파일의 체크섬이 공식 출처를 확인한 배포본과 일치하지 않습니다.");
    }

    private static bool HasDuplicates(JsonElement document) => document.EnumerateObject().Select(item => item.Name)
        .GroupBy(name => name, StringComparer.Ordinal).Any(group => group.Count() > 1);

    private static IReadOnlyList<TaxRuleRelease> ReadManifest()
    {
        using var source = typeof(TaxRuleValidator).Assembly.GetManifestResourceStream("TaxPlanner.RuleManifest") ?? throw Invalid();
        var manifest = JsonSerializer.Deserialize<RuleManifest>(source, Options);
        if (manifest is not { FormatVersion: 1, Releases.Count: > 0 }
            || manifest.Releases.GroupBy(item => (item.TaxYear, item.Version)).Any(group => group.Count() > 1)
            || manifest.Releases.GroupBy(item => item.TaxYear).Any(group => group.Count(item => item.IsDefault) != 1)
            || manifest.Releases.Any(item => item.TaxYear is < 1900 or > 9998 || item.EffectiveFrom.Year != item.TaxYear
                || item.EffectiveThrough.Year != item.TaxYear || item.EffectiveFrom > item.EffectiveThrough || item.PublishedOn == default
                || item.Changes.Count == 0 || string.IsNullOrWhiteSpace(item.Version) || !ValidDocument(item.BaseDocument)
                || item.DeductionDocument is { } deduction && !ValidDocument(deduction)
                || item.CreditDocument is { } credit && !ValidDocument(credit))) { throw Invalid(); }
        return Array.AsReadOnly(manifest.Releases.ToArray());
    }

    private static bool ValidDocument(RuleDocument document) => Path.GetFileName(document.File) == document.File
        && document.File.EndsWith(".json", StringComparison.Ordinal) && document.Sha256.Length == 64 && document.Sha256.All(char.IsAsciiHexDigit);

    private static TaxRuleValidationException Invalid() => new("세법 파일 버전 또는 JSON 구조를 확인해 주세요.");
    private sealed record RuleManifest(int FormatVersion, IReadOnlyList<TaxRuleRelease> Releases);
}
