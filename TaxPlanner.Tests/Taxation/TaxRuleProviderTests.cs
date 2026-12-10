using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using Xunit;

namespace TaxPlanner.Tests.Taxation;

public sealed class TaxRuleProviderTests
{
    [Fact]
    public void LoadsVerifiedRulesAndTheirSourcesForTheEarningYear()
    {
        var rules = TaxRuleFixtures.LoadRules();

        Assert.Equal(TaxRuleFixtures.TaxYear, rules.TaxYear);
        Assert.False(string.IsNullOrWhiteSpace(rules.Version));
        TaxRule[] required =
        [
            rules.Income, rules.EmploymentIncomeDeduction, rules.IncomeDeductionLimit,
            rules.TaxableIncome, rules.ProgressiveTax,
        ];
        Assert.All(required, rule =>
        {
            Assert.Equal(TaxRuleStatus.Verified, rule.VerificationStatus);
            Assert.NotNull(rule.VerifiedOn);
            Assert.Equal(rules.Version, rule.Version);
            Assert.Equal(rules.TaxYear, rule.TaxYear);
            Assert.Equal(new DateOnly(rules.TaxYear, 1, 1), rule.EffectiveFrom);
            Assert.Equal(new DateOnly(rules.TaxYear, 12, 31), rule.EffectiveThrough);
            Assert.NotEmpty(rule.Sources);
        });
    }

    [Theory]
    [InlineData("{ invalid")]
    [InlineData("[]")]
    public void RejectsBrokenJson(string json)
    {
        var error = Assert.Throws<TaxRuleValidationException>(() => LoadJson(json));

        Assert.Null(error.InnerException);
    }

    [Fact]
    public void RejectsARepeatedPropertyInOtherwiseValidJson()
    {
        var json = ReadRulesJson().ToJsonString();
        json = json[..^1] + ",\"taxYear\":2026}";

        Assert.Throws<TaxRuleValidationException>(() => LoadJson(json));
    }

    [Fact]
    public void RejectsInvalidUtf8()
    {
        using var stream = new MemoryStream([0xff, 0xff]);

        Assert.Throws<TaxRuleValidationException>(() => new TaxRuleProvider().Load(stream, TaxRuleFixtures.TaxYear));
    }

    [Fact]
    public void RejectsAnUnexpectedTaxYear()
    {
        Assert.Throws<TaxRuleValidationException>(() =>
            new TaxRuleProvider().LoadFile(TaxRuleFixtures.ConfigurationPath, TaxRuleFixtures.TaxYear + 1));
    }

    [Fact]
    public void RejectsUnknownSchemaVersionMissingFieldsAndUnknownFields()
    {
        RejectMutation(json => json["schemaVersion"] = 99);
        RejectMutation(json => json.AsObject().Remove("taxableIncome"));
        RejectMutation(json => json["progressiveTax"]!["verificationStatus"] = 1);
        RejectMutation(json => json["progressiveTax"]!["verificationStatus"] = "Verified");
        RejectMutation(json => json["progressiveTax"]!["misspelledField"] = true);
    }

    [Fact]
    public void RejectsNullCollectionsAndEntries()
    {
        RejectMutation(json => json["supplementaryRules"] = null);
        RejectMutation(json => json["progressiveTax"]!["brackets"] = null);
        RejectMutation(json => json["progressiveTax"]!["sources"]![0] = null);
    }

    [Fact]
    public void RejectsInvalidBracketsOrDeductionLimit()
    {
        RejectMutation(json => json["progressiveTax"]!["brackets"]![0]!["upperBound"] = 0);
        RejectMutation(json => json["progressiveTax"]!["brackets"]![0]!["rate"] = -0.01m);
        RejectMutation(json => json["employmentIncomeDeduction"]!["brackets"]!.AsArray().RemoveAt(4));
        RejectMutation(json => json["incomeDeductionLimit"]!["limit"] = null);
        RejectMutation(json => json["incomeDeductionLimit"]!["coveredDeductionCodes"]![0] =
            IncomeDeductionInput.VerifiedUncappedCode);
    }

    [Fact]
    public void RejectsRulesWithDifferentVersionPartialPeriodOrUnofficialSource()
    {
        RejectMutation(json => json["progressiveTax"]!["version"] = "different-version");
        RejectMutation(json => json["progressiveTax"]!["effectiveFrom"] = "2026-01-02");
        RejectMutation(json => json["progressiveTax"]!["sources"]![0]!["url"] = "https://nts.go.kr.example.com/");
        RejectMutation(json => json["progressiveTax"]!["verifiedOn"] = null);
    }

    [Fact]
    public void PendingRuleRejectsOperationalValuesAndAcceptsAnExplicitUnknown()
    {
        var json = ReadRulesJson();
        var rule = json["progressiveTax"]!;
        rule["verificationStatus"] = "pending";
        rule["verifiedOn"] = null;
        rule["pendingReason"] = "테스트용 공식 근거 확인 대기";
        rule["amountTreatment"] = "exact";

        Assert.Throws<TaxRuleValidationException>(() => LoadJson(json.ToJsonString()));

        rule["brackets"] = new JsonArray();
        var rules = LoadJson(json.ToJsonString());

        Assert.Equal(TaxRuleStatus.Pending, rules.ProgressiveTax.VerificationStatus);
        Assert.Empty(rules.ProgressiveTax.Brackets);
    }

    private static void RejectMutation(Action<JsonNode> mutate)
    {
        var json = ReadRulesJson();
        mutate(json);
        Assert.Throws<TaxRuleValidationException>(() => LoadJson(json.ToJsonString()));
    }

    private static JsonNode ReadRulesJson() =>
        JsonNode.Parse(File.ReadAllText(TaxRuleFixtures.ConfigurationPath))!;

    private static TaxYearRules LoadJson(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return new TaxRuleProvider().Load(stream, TaxRuleFixtures.TaxYear);
    }
}
