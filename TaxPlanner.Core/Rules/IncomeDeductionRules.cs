namespace TaxPlanner.Core.Rules;

public sealed record IncomeDeductionRules(
    int TaxYear,
    string Version,
    DateOnly VerifiedOn,
    PersonalDeductionRules? Personal,
    CardDeductionRules Card,
    HousingDeductionRules? Housing,
    GrowthFundDeductionRules? GrowthFund,
    IReadOnlyList<TaxRuleSource> Sources);

public sealed record PersonalDeductionRules(
    decimal BasicAmount,
    decimal IncomeLimit,
    decimal SalaryOnlyLimit,
    int ChildMaxAge,
    int ParentMinAge,
    int SeniorMinAge,
    decimal SeniorAmount,
    decimal DisabilityAmount,
    decimal WomenIncomeLimit,
    decimal WomenAmount,
    decimal SingleParentAmount);

public sealed record CardDeductionRules(
    decimal ThresholdRate,
    decimal CultureSalaryLimit,
    decimal CreditRate,
    decimal DebitRate,
    decimal CultureRate,
    decimal MarketRate,
    decimal TransitRate,
    decimal UsedCarEligibleRate,
    DateOnly SportsFacilityFrom,
    IReadOnlyList<decimal> LowerSalaryBaseLimits,
    IReadOnlyList<decimal> HigherSalaryBaseLimits,
    decimal LowerSalaryAdditionalLimit,
    decimal HigherSalaryAdditionalLimit);

public sealed record HousingDeductionRules(
    decimal SavingsSalaryLimit,
    decimal SavingsContributionLimit,
    decimal SavingsRate,
    decimal RentalRate,
    decimal RentalWithSavingsLimit,
    decimal PrivateRentalSalaryLimit,
    int InstitutionalRentalMonths,
    int PrivateRentalMonths,
    DateOnly PrivateRentalEarlierRateFrom,
    decimal PrivateRentalEarlierRate,
    DateOnly PrivateRentalCurrentRateFrom,
    decimal PrivateRentalCurrentRate,
    DateOnly CurrentMortgageAcquiredFrom,
    decimal MortgageValueLimit,
    int MortgageStandardYears,
    int MortgageShortYears,
    decimal MortgageFixedAndAmortizingLimit,
    decimal MortgageFixedOrAmortizingLimit,
    decimal MortgageStandardLimit,
    decimal MortgageShortLimit,
    int MortgageRegistrationMonths);

public sealed record GrowthFundDeductionRules(
    DateOnly SubscriptionFrom,
    DateOnly SubscriptionThrough,
    int AdultAge,
    int MinimumAge,
    int MinimumInvestmentYears,
    decimal Limit,
    IReadOnlyList<TaxBracket> Brackets);
