using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxPlanner.Core.Rules;

public sealed record TaxCreditPolicy
{
    public required TaxRuleStatus Status { get; init; }
    public required DateOnly? VerifiedOn { get; init; }
    public required string Conditions { get; init; }
    public required AmountTreatment AmountTreatment { get; init; }
    public required IReadOnlyList<TaxRuleSource> Sources { get; init; }
    public required IReadOnlyDictionary<string, decimal> Values { get; init; }

    public decimal this[string key] => Values[key];
}

public sealed record TaxCreditRules
{
    public required int SchemaVersion { get; init; }
    public required int TaxYear { get; init; }
    public required string Version { get; init; }
    public required DateOnly EffectiveFrom { get; init; }
    public required DateOnly EffectiveThrough { get; init; }
    public required IReadOnlyDictionary<string, TaxCreditPolicy> Policies { get; init; }

    public TaxCreditPolicy this[string code] => Policies[code];
}

public sealed class TaxCreditRuleProvider
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    private static readonly IReadOnlyDictionary<string, string> Parameters = new Dictionary<string, string>
    {
        ["employment"] = "taxCut lowRate highRate gross1 gross2 gross3 cap1 cap2 cap3 cap4 slope1 slope2",
        ["child"] = "minAge regularAge excludedCohort first secondTotal later firstEvent secondEvent laterEvent",
        ["marriage"] = "firstYear lastYear amount",
        ["pension"] = "grossCut lowRate highRate savingsLimit combinedLimit isaRate isaLimit",
        ["insurance"] = "ordinaryRate disabilityRate ordinaryLimit disabilityLimit",
        ["medical"] = "floorRate ordinaryRate prematureRate infertilityRate ordinaryLimit glassesLimit postnatalLimit",
        ["education"] = "rate schoolLimit universityLimit artsAgeExclusive artsMaxGrade",
        ["rent"] = "grossLimit incomeLimit lowGross lowIncome highRate lowRate limit",
        ["donation"] = "firstCut secondCut lowRate highRate carryYears specialCovidStart specialCovidEnd covidLowRate covidHighRate enhancedYear secularRate religiousRate stockRate firstExactNumerator firstExactDenominator politicalCut politicalUpper politicalRate politicalHighRate hometownLowCut hometownMidCut hometownLimit hometownMidRate hometownRate disasterRate",
        ["standard"] = "amount",
        ["sme"] = "youthRate otherRate limit youthYears otherYears lastEntryYear",
        ["otherReduction"] = "",
        ["settlement"] = "",
        ["local"] = "rate",
    };

    public TaxCreditRules LoadBundled(int taxYear, string? baseDirectory = null)
    {
        try
        {
            var directory = baseDirectory is null ? null : Path.Combine(baseDirectory, "data", "TaxRules");
            using var content = TaxRuleFiles.Open($"{taxYear}.credits.json", directory);
            using var reader = new StreamReader(content, StrictUtf8, detectEncodingFromByteOrderMarks: false);
            return Parse(reader.ReadToEnd().TrimStart('\uFEFF'), taxYear);
        }
        catch (DecoderFallbackException)
        {
            throw new TaxRuleValidationException("세액공제 설정은 올바른 UTF-8 문서여야 합니다.");
        }
    }

    public TaxCreditRules Parse(string json, int expectedYear)
    {
        TaxCreditRules? rules;
        try
        {
            rules = JsonSerializer.Deserialize<TaxCreditRules>(json, Options);
        }
        catch (JsonException)
        {
            throw new TaxRuleValidationException("세액공제 설정의 JSON 구조 또는 값이 잘못되었습니다.");
        }

        if (rules is null || rules.SchemaVersion != 1 || expectedYear is < 1900 or > 9998
            || rules.TaxYear != expectedYear || string.IsNullOrWhiteSpace(rules.Version)
            || rules.EffectiveFrom != new DateOnly(expectedYear, 1, 1)
            || rules.EffectiveThrough != new DateOnly(expectedYear, 12, 31)
            || rules.Policies is null || !Parameters.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(rules.Policies.Keys))
        {
            throw new TaxRuleValidationException("세액공제 설정의 귀속연도, 적용기간, 버전 또는 항목 구성이 잘못되었습니다.");
        }

        var frozen = new Dictionary<string, TaxCreditPolicy>(StringComparer.Ordinal);
        foreach (var (code, expectedKeys) in Parameters)
        {
            var policy = rules[code];
            if (policy is null || string.IsNullOrWhiteSpace(policy.Conditions)
                || !Enum.IsDefined(policy.Status) || !Enum.IsDefined(policy.AmountTreatment)
                || policy.Sources is null || policy.Sources.Any(source => !TaxRuleProvider.IsOfficialSource(source))
                || policy.Values is null
                || (policy.Status == TaxRuleStatus.Verified
                    ? policy.VerifiedOn is null || policy.Sources.Count == 0
                        || !expectedKeys.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet().SetEquals(policy.Values.Keys)
                    : policy.VerifiedOn is not null || policy.Values.Count != 0))
            {
                throw new TaxRuleValidationException($"세액공제 규칙({code})의 검증 상태 또는 매개변수가 잘못되었습니다.");
            }

            foreach (var (key, value) in policy.Values)
            {
                var isRate = key == "rate" || key.EndsWith("Rate", StringComparison.Ordinal)
                    || key.StartsWith("slope", StringComparison.Ordinal);
                if (value <= 0m || (isRate ? value > 1m : value != decimal.Truncate(value)))
                {
                    throw new TaxRuleValidationException($"세액공제 규칙({code})의 금액, 세율 또는 한도가 잘못되었습니다.");
                }
            }

            ValidateRelationships(code, policy);
            frozen.Add(code, policy with
            {
                Values = new ReadOnlyDictionary<string, decimal>(new Dictionary<string, decimal>(policy.Values)),
                Sources = Array.AsReadOnly(policy.Sources.ToArray()),
            });
        }

        return rules with { Policies = new ReadOnlyDictionary<string, TaxCreditPolicy>(frozen) };
    }

    private static void ValidateRelationships(string code, TaxCreditPolicy policy)
    {
        if (policy.Status != TaxRuleStatus.Verified)
        {
            return;
        }

        var valid = code switch
        {
            "employment" => policy["gross1"] < policy["gross2"] && policy["gross2"] < policy["gross3"]
                && policy["lowRate"] >= policy["highRate"]
                && policy["cap1"] >= policy["cap2"] && policy["cap2"] >= policy["cap3"] && policy["cap3"] >= policy["cap4"],
            "pension" => policy["savingsLimit"] <= policy["combinedLimit"] && policy["lowRate"] >= policy["highRate"],
            "child" => policy["minAge"] <= policy["regularAge"] && policy["regularAge"] <= 20m
                && policy["excludedCohort"] <= 9998m,
            "marriage" => policy["firstYear"] <= policy["lastYear"] && policy["lastYear"] <= 9998m,
            "rent" => policy["lowGross"] <= policy["grossLimit"] && policy["lowIncome"] <= policy["incomeLimit"]
                && policy["highRate"] >= policy["lowRate"],
            "donation" => policy["firstCut"] < policy["secondCut"] && policy["carryYears"] <= 100m
                && policy["firstExactNumerator"] <= policy["firstExactDenominator"]
                && policy["politicalCut"] < policy["politicalUpper"]
                && policy["hometownLowCut"] < policy["hometownMidCut"] && policy["hometownMidCut"] < policy["hometownLimit"]
                && policy["specialCovidStart"] <= policy["specialCovidEnd"]
                && policy["religiousRate"] <= policy["secularRate"],
            "sme" => policy["youthYears"] <= 20m && policy["otherYears"] <= 20m && policy["lastEntryYear"] <= 9998m,
            _ => true,
        };

        if (!valid)
        {
            throw new TaxRuleValidationException($"세액공제 규칙({code})의 적용 구간 또는 한도 간 관계가 잘못되었습니다.");
        }
    }
}
