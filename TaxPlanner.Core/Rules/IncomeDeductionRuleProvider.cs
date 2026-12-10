using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaxPlanner.Core.Rules;

public sealed class IncomeDeductionRuleProvider
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public IncomeDeductionRules LoadBundled(int taxYear)
    {
        if (taxYear is < 1 or > 9999)
        {
            throw new TaxRuleValidationException("소득공제 귀속연도를 확인해 주세요.");
        }

        var file = taxYear.ToString(CultureInfo.InvariantCulture) + ".deductions.json";
        try
        {
            using var stream = TaxRuleFiles.Open(file);
            return Load(stream, taxYear);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new TaxRuleValidationException("해당 귀속연도의 검증된 소득공제 설정을 열 수 없습니다.");
        }
    }

    public IncomeDeductionRules Load(Stream stream, int taxYear)
    {
        IncomeDeductionRules? rules;
        try
        {
            rules = JsonSerializer.Deserialize<IncomeDeductionRules>(stream, Options);
        }
        catch (JsonException)
        {
            throw new TaxRuleValidationException("소득공제 설정 JSON의 형식이나 필수 항목을 확인해 주세요.");
        }

        if (rules is null || rules.TaxYear != taxYear || taxYear is < 1 or > 9999
            || string.IsNullOrWhiteSpace(rules.Version) || rules.VerifiedOn == default
            || rules.Sources.Count == 0 || rules.Sources.Any(source => !TaxRuleProvider.IsOfficialSource(source)))
        {
            throw new TaxRuleValidationException("소득공제 설정의 귀속연도, 버전 또는 공식 근거를 확인해 주세요.");
        }

        var card = rules.Card;
        decimal[] rates = [card.ThresholdRate, card.CreditRate, card.DebitRate, card.CultureRate,
            card.MarketRate, card.TransitRate, card.UsedCarEligibleRate];
        if (rates.Any(rate => rate is <= 0m or > 1m) || card.CultureSalaryLimit <= 0m
            || card.CreditRate > card.DebitRate || card.DebitRate != card.CultureRate
            || card.CultureRate > card.MarketRate || card.MarketRate != card.TransitRate
            || card.SportsFacilityFrom.Year > taxYear
            || !ValidLimits(card.LowerSalaryBaseLimits) || !ValidLimits(card.HigherSalaryBaseLimits)
            || card.LowerSalaryAdditionalLimit < card.HigherSalaryAdditionalLimit || card.HigherSalaryAdditionalLimit < 0m)
        {
            throw new TaxRuleValidationException("신용카드 공제율, 차감 순서 또는 공제한도를 확인해 주세요.");
        }

        if (rules.Personal is { } personal && (personal.BasicAmount <= 0m || personal.IncomeLimit <= 0m
            || personal.SalaryOnlyLimit < personal.IncomeLimit || personal.ChildMaxAge < 0
            || personal.ParentMinAge <= personal.ChildMaxAge || personal.SeniorMinAge < personal.ParentMinAge
            || personal.SeniorAmount <= 0m || personal.DisabilityAmount <= 0m || personal.WomenIncomeLimit <= 0m
            || personal.WomenAmount <= 0m || personal.SingleParentAmount <= 0m))
        {
            throw new TaxRuleValidationException("인적공제 설정의 소득, 나이 또는 공제액을 확인해 주세요.");
        }

        if (rules.Housing is { } housing && (housing.SavingsSalaryLimit <= 0m || housing.SavingsContributionLimit <= 0m
            || housing.SavingsRate is <= 0m or > 1m || housing.RentalRate is <= 0m or > 1m
            || housing.RentalWithSavingsLimit <= 0m || housing.PrivateRentalSalaryLimit <= 0m
            || housing.PrivateRentalMonths is < 1 or > 12 || housing.InstitutionalRentalMonths is < 1 or > 12
            || housing.PrivateRentalEarlierRateFrom >= housing.PrivateRentalCurrentRateFrom
            || housing.PrivateRentalEarlierRate is <= 0m or > 1m || housing.PrivateRentalCurrentRate is <= 0m or > 1m
            || housing.MortgageRegistrationMonths is < 1 or > 12 || housing.MortgageValueLimit <= 0m
            || housing.MortgageShortYears <= 0 || housing.MortgageStandardYears <= housing.MortgageShortYears
            || housing.MortgageShortLimit <= 0m || housing.MortgageStandardLimit < housing.MortgageShortLimit
            || housing.MortgageFixedOrAmortizingLimit < housing.MortgageStandardLimit
            || housing.MortgageFixedAndAmortizingLimit < housing.MortgageFixedOrAmortizingLimit))
        {
            throw new TaxRuleValidationException("주택 공제의 자격 기준 또는 공제한도를 확인해 주세요.");
        }

        if (rules.GrowthFund is { } growth)
        {
            if (growth.MinimumAge < 0 || growth.AdultAge < growth.MinimumAge
                || growth.MinimumInvestmentYears <= 0 || growth.Limit <= 0m
                || growth.SubscriptionFrom > growth.SubscriptionThrough)
            {
                throw new TaxRuleValidationException("국민성장집합투자증권저축 설정을 확인해 주세요.");
            }

            TaxRuleProvider.ValidateBrackets(growth.Brackets, ascendingRates: false);
        }

        return rules with
        {
            Card = card with
            {
                LowerSalaryBaseLimits = Array.AsReadOnly(card.LowerSalaryBaseLimits.ToArray()),
                HigherSalaryBaseLimits = Array.AsReadOnly(card.HigherSalaryBaseLimits.ToArray()),
            },
            GrowthFund = rules.GrowthFund is { } fund
                ? fund with { Brackets = Array.AsReadOnly(fund.Brackets.ToArray()) }
                : null,
            Sources = Array.AsReadOnly(rules.Sources.ToArray()),
        };
    }

    private static bool ValidLimits(IReadOnlyList<decimal> limits) =>
        limits.Count == 3 && limits[0] > 0m && limits[0] <= limits[1] && limits[1] <= limits[2];
}
