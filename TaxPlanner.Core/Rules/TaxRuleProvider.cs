using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Rules;

public sealed class TaxRuleProvider
{
    private const int SupportedSchemaVersion = 1;

    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: true,
        throwOnInvalidBytes: true);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        Converters =
        {
            new RuleEnumConverter<TaxRuleStatus>(),
            new RuleEnumConverter<AmountTreatment>(),
        },
    };

    public TaxYearRules LoadBundled(int taxYear)
    {
        ValidateTaxYear(taxYear);
        var fileName = taxYear.ToString(CultureInfo.InvariantCulture) + ".json";
        try
        {
            using var content = TaxRuleFiles.Open(fileName);
            return Load(content, taxYear);
        }
        catch (IOException) { throw new TaxRuleValidationException("배포된 기본 세법 파일을 열 수 없습니다."); }
    }

    public TaxYearRules LoadFile(string path, int taxYear)
    {
        try
        {
            using var json = File.OpenRead(path);
            return Load(json, taxYear);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            throw new TaxRuleValidationException("세법 설정 파일을 열 수 없습니다.");
        }
    }

    public TaxYearRules Load(Stream json, int taxYear)
    {
        ValidateTaxYear(taxYear);

        TaxYearRules? rules;
        try
        {
            using var reader = new StreamReader(json, StrictUtf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            rules = JsonSerializer.Deserialize<TaxYearRules>(reader.ReadToEnd(), SerializerOptions);
        }
        catch (Exception error) when (error is JsonException or DecoderFallbackException)
        {
            throw new TaxRuleValidationException("세법 설정의 UTF-8 JSON 형식 또는 필수 항목을 확인해 주세요.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or ArgumentException or ObjectDisposedException or NotSupportedException)
        {
            throw new TaxRuleValidationException("세법 설정을 읽을 수 없습니다.");
        }

        if (rules is null || rules.SchemaVersion != SupportedSchemaVersion)
        {
            throw new TaxRuleValidationException("지원하는 세법 설정 형식의 버전이 아닙니다.");
        }

        if (rules.TaxYear != taxYear || !HasText(rules.Version))
        {
            throw new TaxRuleValidationException("세법 설정의 귀속연도와 버전을 확인해 주세요.");
        }

        ValidateRule(rules.Income, "income", rules);
        ValidateRule(rules.EmploymentIncomeDeduction, "employmentIncomeDeduction", rules);
        ValidateRule(rules.IncomeDeductionLimit, "incomeDeductionLimit", rules);
        ValidateRule(rules.TaxableIncome, "taxableIncome", rules);
        ValidateRule(rules.ProgressiveTax, "progressiveTax", rules);

        var codes = new HashSet<string>(StringComparer.Ordinal)
        {
            rules.Income.Code,
            rules.EmploymentIncomeDeduction.Code,
            rules.IncomeDeductionLimit.Code,
            rules.TaxableIncome.Code,
            rules.ProgressiveTax.Code,
        };

        foreach (var supplementary in rules.SupplementaryRules)
        {
            if (supplementary is null || !codes.Add(supplementary.Code))
            {
                throw new TaxRuleValidationException("세법 규칙 코드는 비어 있거나 중복될 수 없습니다.");
            }

            ValidateRule(supplementary, expectedCode: null, rules);
        }

        return rules with
        {
            Income = Freeze(rules.Income),
            EmploymentIncomeDeduction = Freeze(rules.EmploymentIncomeDeduction),
            IncomeDeductionLimit = Freeze(rules.IncomeDeductionLimit),
            TaxableIncome = Freeze(rules.TaxableIncome),
            ProgressiveTax = Freeze(rules.ProgressiveTax),
            SupplementaryRules = Array.AsReadOnly(rules.SupplementaryRules.Select(Freeze).ToArray()),
        };
    }

    private static void ValidateRule(TaxRule rule, string? expectedCode, TaxYearRules rules)
    {
        if (!IsCode(rule.Code) || (expectedCode is not null && rule.Code != expectedCode)
            || rule.TaxYear != rules.TaxYear || rule.Version != rules.Version || !HasText(rule.Conditions))
        {
            throw new TaxRuleValidationException("개별 세법 규칙의 코드, 귀속연도, 버전 또는 적용 조건이 올바르지 않습니다.");
        }

        var yearStart = new DateOnly(rules.TaxYear, 1, 1);
        var yearEnd = new DateOnly(rules.TaxYear, 12, 31);
        if (rule.EffectiveFrom < yearStart || rule.EffectiveThrough > yearEnd
            || rule.EffectiveFrom > rule.EffectiveThrough
            || (expectedCode is not null && (rule.EffectiveFrom != yearStart || rule.EffectiveThrough != yearEnd)))
        {
            throw new TaxRuleValidationException("세법 규칙의 적용기간이 해당 귀속연도와 일치하지 않습니다.");
        }

        if (rule.Sources.Any(source => !IsOfficialSource(source)))
        {
            throw new TaxRuleValidationException("세법 규칙의 공식 출처 URL과 법령 조항을 확인해 주세요.");
        }

        if (rule.VerificationStatus != TaxRuleStatus.Verified)
        {
            if (rule.VerifiedOn is not null || !HasText(rule.PendingReason) || HasParameters(rule)
                || rule.AmountTreatment != AmountTreatment.Exact)
            {
                throw new TaxRuleValidationException("검증 대기 규칙에는 확인 사유만 기록하고 적용할 계산 값을 비워 주세요.");
            }

            return;
        }

        if (rule.VerifiedOn is null || rule.VerifiedOn == default(DateOnly)
            || rule.PendingReason is not null || rule.Sources.Count == 0)
        {
            throw new TaxRuleValidationException("검증 완료 규칙에는 공식 출처와 검증일이 필요합니다.");
        }

        ValidateParameters(rule, expectedCode);
    }

    private static void ValidateParameters(TaxRule rule, string? expectedCode)
    {
        switch (expectedCode)
        {
            case "employmentIncomeDeduction":
                ValidateBrackets(rule.Brackets, ascendingRates: false);
                if (rule.Limit is > 0 && rule.CoveredDeductionCodes.Count == 0)
                {
                    return;
                }

                break;
            case "progressiveTax":
                ValidateBrackets(rule.Brackets, ascendingRates: true);
                if (rule.Limit is null && rule.CoveredDeductionCodes.Count == 0)
                {
                    return;
                }

                break;
            case "incomeDeductionLimit":
                if (rule.Limit is > 0 && rule.Brackets.Count == 0 && rule.CoveredDeductionCodes.Count > 0
                    && rule.CoveredDeductionCodes.All(IsCode)
                    && !rule.CoveredDeductionCodes.Contains(IncomeDeductionInput.VerifiedUncappedCode, StringComparer.Ordinal)
                    && new HashSet<string>(rule.CoveredDeductionCodes, StringComparer.Ordinal).Count
                        == rule.CoveredDeductionCodes.Count)
                {
                    return;
                }

                break;
            default:
                if (!HasParameters(rule))
                {
                    return;
                }

                break;
        }

        throw new TaxRuleValidationException("세법 규칙에 필요한 구간, 한도 또는 공제 대상 코드가 올바르지 않습니다.");
    }

    internal static void ValidateBrackets(IReadOnlyList<TaxBracket> brackets, bool ascendingRates)
    {
        if (brackets.Count == 0)
        {
            throw new TaxRuleValidationException("세법 규칙에 금액 구간과 적용률이 필요합니다.");
        }

        decimal previousBound = 0;
        decimal previousRate = ascendingRates ? 0 : 1;

        for (var index = 0; index < brackets.Count; index++)
        {
            var bracket = brackets[index];
            var last = index == brackets.Count - 1;
            if (bracket is null || last != (bracket.UpperBound is null)
                || bracket.UpperBound is decimal upperBound && upperBound <= previousBound
                || bracket.Rate is < 0 or > 1
                || (ascendingRates ? bracket.Rate < previousRate : bracket.Rate > previousRate))
            {
                throw new TaxRuleValidationException("세법 규칙의 금액 구간 순서, 마지막 상한 또는 적용률이 올바르지 않습니다.");
            }

            previousBound = bracket.UpperBound ?? previousBound;
            previousRate = bracket.Rate;
        }
    }

    private static bool HasParameters(TaxRule rule) =>
        rule.Brackets.Count != 0 || rule.Limit is not null || rule.CoveredDeductionCodes.Count != 0;

    private static void ValidateTaxYear(int taxYear)
    {
        if (taxYear is < 1 or > 9999)
        {
            throw new TaxRuleValidationException("귀속연도는 1년부터 9999년까지 지정해 주세요.");
        }
    }

    private static bool HasText(string? value) => !string.IsNullOrWhiteSpace(value);

    private static bool IsCode(string? code) =>
        code is { Length: > 0 }
        && code.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    internal static bool IsOfficialSource(TaxRuleSource? source)
    {
        if (source is null || !HasText(source.Provision)
            || !Uri.TryCreate(source.Url, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
        {
            return false;
        }

        var host = uri.IdnHost;
        return host.Equals("law.go.kr", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".law.go.kr", StringComparison.OrdinalIgnoreCase)
            || host.Equals("nts.go.kr", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".nts.go.kr", StringComparison.OrdinalIgnoreCase);
    }

    private static TaxRule Freeze(TaxRule rule) => rule with
    {
        Brackets = Array.AsReadOnly(rule.Brackets.ToArray()),
        CoveredDeductionCodes = Array.AsReadOnly(rule.CoveredDeductionCodes.ToArray()),
        Sources = Array.AsReadOnly(rule.Sources.ToArray()),
    };

    private sealed class RuleEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
    {
        private static readonly Dictionary<string, TEnum> ValuesByName = Enum.GetValues<TEnum>()
            .ToDictionary(value => JsonNamingPolicy.CamelCase.ConvertName(value.ToString()), StringComparer.Ordinal);

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && reader.GetString() is string text
                && ValuesByName.TryGetValue(text, out var value))
            {
                return value;
            }

            throw new JsonException("세법 규칙의 상태 또는 금액 처리 방식이 올바르지 않습니다.");
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
            writer.WriteStringValue(JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));
    }
}
