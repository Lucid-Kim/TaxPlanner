using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Calculators.DeductionResultFactory;

namespace TaxPlanner.Core.Calculators;

public sealed class HousingDeductionCalculator
{
    private const string Debt = "housingDebt";
    private const string Savings = "housingSavings";

    public IReadOnlyList<IncomeDeductionResult> Calculate(int taxYear, decimal? grossSalary,
        HousingDeductionInput? input, HousingDeductionRules? rules)
    {
        if (input is null || rules is null)
        {
            return [Unknown("housing", "주택자금 및 주택마련저축", Debt, null,
                "해당 귀속연도의 주택공제 규칙 또는 입력이 필요합니다.", "주택공제 규칙과 주택자금 입력")];
        }

        var rental = CalculateRental(taxYear, grossSalary, input, rules);
        var savings = CalculateSavings(grossSalary, input, rules,
            Math.Max(0m, rules.RentalWithSavingsLimit - rental.DeductionAmount.GetValueOrDefault()));
        var mortgage = CalculateMortgage(taxYear, input, rules,
            rental.DeductionAmount.GetValueOrDefault() + savings.DeductionAmount.GetValueOrDefault());
        return [rental, savings, mortgage];
    }

    private static IncomeDeductionResult CalculateRental(int taxYear, decimal? grossSalary, HousingDeductionInput input,
        HousingDeductionRules rules)
    {
        const string code = "rentalDebt";
        const string label = "주택임차차입금 원리금";
        var loan = input.Rental;
        if (loan?.PrincipalAndInterest is not decimal paid)
        {
            return Unknown(code, label, Debt, null, "귀속연도의 원리금 상환액이 필요합니다.", "임차차입금 원리금 상환액");
        }

        if (paid <= 0m)
        {
            return NoPayment(code, label, Debt, paid);
        }

        var isPrivate = loan.Lender == RentalLenderKind.NonBusinessResident;
        bool? lenderKnown = loan.Lender is RentalLenderKind.FinancialInstitution or RentalLenderKind.NonBusinessResident
            ? true : null;
        var window = isPrivate ? rules.PrivateRentalMonths : rules.InstitutionalRentalMonths;
        var dated = loan.BorrowedOn is DateOnly borrowed && loan.QualifyingLeaseDate is DateOnly lease
            ? (bool?)(borrowed.Year <= taxYear && IsWithinMonths(borrowed, lease, window, includeBefore: true))
            : null;
        var minimumRate = loan.BorrowedOn >= rules.PrivateRentalCurrentRateFrom ? rules.PrivateRentalCurrentRate
            : loan.BorrowedOn >= rules.PrivateRentalEarlierRateFrom ? rules.PrivateRentalEarlierRate : (decimal?)null;
        var decision = Check((input.HouseholdHomeCountAtYearEnd is int count ? count == 0 : null, "과세기간 종료일 무주택 세대"),
            (ApplicantAllowed(input), "세대주 또는 세대주가 공제받지 않는 세대원"),
            (VerifiedPaymentPeriod(input), "근로 제공 기간에 납부한 상환액"),
            (loan.QualifyingHomeSizeAndLand, "국민주택규모 및 부속토지 요건"),
            (loan.HasEvidenceAndIsActualBorrower, "본인 차입과 상환 증빙"),
            (lenderKnown, "법정 대출기관 또는 비대부업 거주자"),
            (dated, "차입일·입주·전입·갱신 등 기준일"),
            (isPrivate ? AtMost(grossSalary, rules.PrivateRentalSalaryLimit) : true, "개인 차입 총급여 기준"),
            (lenderKnown is null ? null : isPrivate ? AtLeast(loan.AnnualInterestRate, minimumRate) : loan.LandlordPaidDirectlyOrQualifiedRefinance,
                isPrivate ? "차입일 기준 최저 이자율과 실제 약정 이자율" : "임대인 직접 입금 또는 적격 대환"));
        return FromDecision(code, label, Debt, decision, paid, rules.RentalRate,
            rules.RentalWithSavingsLimit, Math.Min(paid * rules.RentalRate, rules.RentalWithSavingsLimit));
    }

    private static IncomeDeductionResult CalculateSavings(decimal? grossSalary, HousingDeductionInput input,
        HousingDeductionRules rules, decimal sharedRemaining)
    {
        const string label = "주택청약종합저축";
        if (input.SavingsDeposits is not decimal paid)
        {
            return Unknown(Savings, label, Savings, null, "본인 명의 청약저축 납입액이 필요합니다.", "주택청약 납입액");
        }

        if (paid <= 0m)
        {
            return NoPayment(Savings, label, Savings, paid);
        }

        var decision = Check((AtMost(grossSalary, rules.SavingsSalaryLimit), "주택청약 총급여 기준"),
            (input.HouseholdHomeCountAtYearEnd > 0 ? false : input.HouseholdHadNoHomeAllYear, "과세기간 전체 무주택 세대"),
            (VerifiedPaymentPeriod(input), "근로 제공 기간에 납부한 금액"),
            (input.IsHeadAtYearEnd | input.IsSpouseOfHeadAtYearEnd, "세대주 또는 세대주의 배우자"),
            (input.SavingsProofAndAccountQualified, "본인 명의 계좌 및 무주택 확인·납입 증빙"));
        if (decision.Eligible is not true)
        {
            return FromDecision(Savings, label, Savings, decision, paid, null, null, null);
        }

        var eligible = Math.Min(paid, rules.SavingsContributionLimit);
        var effectiveLimit = Math.Min(sharedRemaining, rules.SavingsContributionLimit * rules.SavingsRate);
        return Eligible(Savings, label, Savings, paid, eligible, rules.SavingsRate, effectiveLimit,
            Math.Min(eligible * rules.SavingsRate, effectiveLimit),
            "납입한도와 주택임차차입금 공제 후 남은 주택 임차·청약 합산 한도를 적용했습니다.");
    }

    private static IncomeDeductionResult CalculateMortgage(int taxYear, HousingDeductionInput input,
        HousingDeductionRules rules, decimal priorHousing)
    {
        const string code = "mortgage";
        const string label = "장기주택저당차입금 이자";
        var loan = input.Mortgage;
        if (loan?.PersonalShareOfInterest is not decimal paid)
        {
            return Unknown(code, label, Debt, null, "귀속연도의 본인 부담 이자 지급액이 필요합니다.", "본인 부담 이자상환액");
        }

        if (paid <= 0m)
        {
            return NoPayment(code, label, Debt, paid);
        }

        var decision = Check((input.HouseholdHomeCountAtYearEnd is int count ? count is 0 or 1 : null, "종료일 기준 0주택 또는 1주택 세대"),
            (ApplicantAllowed(input), "세대주 또는 세대주가 공제받지 않는 세대원"),
            (VerifiedPaymentPeriod(input), "근로 제공 기간에 납부한 이자"),
            (input.IsHeadAtYearEnd | loan.ActuallyResidesInHome, "세대원 실제 거주"),
            (loan.IsBorrowerAndHomeOwner, "채무자와 소유자 일치"),
            (loan.IsQualifyingSecuredPurchaseLoanWithEvidence, "취득 목적의 법정 담보 차입과 증빙"));
        if (decision.Eligible is false)
        {
            return Excluded(code, label, Debt, paid, decision.Reason);
        }

        if (loan.UsesSpecialMortgageRegime != false || loan.BorrowedOn is null
            || loan.BorrowedOn < rules.CurrentMortgageAcquiredFrom || loan.TitleRegisteredOn < rules.CurrentMortgageAcquiredFrom)
        {
            return Unknown(code, label, Debt, paid, "종전 차입 또는 대환·연장·승계·분양권 특례의 확인이 필요합니다.",
                "최초차입일 및 적용 특례");
        }

        var (legalLimit, termEligible) = MortgageLimit(loan, rules);
        var dateFits = loan.TitleRegisteredOn is DateOnly title && loan.BorrowedOn is DateOnly borrowed
            ? (bool?)(borrowed.Year <= taxYear && IsWithinMonths(borrowed, title, rules.MortgageRegistrationMonths, includeBefore: false))
            : null;
        decision = Check((decision.Eligible, string.Join(", ", decision.Missing)),
            (AtMost(loan.AssessedHomeValueAtAcquisition, rules.MortgageValueLimit), "취득 당시 주택 기준시가"),
            (dateFits, "등기일부터 정해진 기간 안에 차입"), (termEligible, "상환 기간, 고정금리 및 비거치식 요건"));
        if (decision.Eligible is not true)
        {
            return FromDecision(code, label, Debt, decision, paid, null, null, null);
        }

        var remaining = Math.Max(0m, legalLimit!.Value - priorHousing);
        return Eligible(code, label, Debt, paid, paid, 1m, remaining, Math.Min(paid, remaining),
            "상환조건별 주택자금 합산 한도에서 임차차입금과 청약저축 공제액을 차감해 적용했습니다.");
    }

    private static (decimal? Limit, bool? Qualified) MortgageLimit(MortgageDeductionInput loan, HousingDeductionRules rules)
    {
        if (loan.TermYears is not int years)
        {
            return (null, null);
        }

        if (years < rules.MortgageShortYears)
        {
            return (null, false);
        }

        var fixedOrAmortized = loan.FixedRateUnderStatute | loan.NonDeferredAmortizationUnderStatute;
        if (years < rules.MortgageStandardYears)
        {
            return (rules.MortgageShortLimit, fixedOrAmortized);
        }

        var fixedAndAmortized = loan.FixedRateUnderStatute & loan.NonDeferredAmortizationUnderStatute;
        return fixedAndAmortized is true ? (rules.MortgageFixedAndAmortizingLimit, true)
            : fixedAndAmortized is false && fixedOrAmortized is true ? (rules.MortgageFixedOrAmortizingLimit, true)
            : fixedOrAmortized is false ? (rules.MortgageStandardLimit, true)
            : (null, null);
    }

    private static IncomeDeductionResult NoPayment(string code, string label, string aggregate, decimal paid) =>
        paid == 0m
            ? Excluded(code, label, aggregate, paid, "해당 귀속연도 납입·상환액이 없습니다.")
            : Unknown(code, label, aggregate, paid, "해당 귀속연도 납입·상환액을 확인해 주세요.", label);

    private static bool? ApplicantAllowed(HousingDeductionInput input) =>
        input.IsHeadAtYearEnd | !input.HeadClaimsHousingDeduction;

    private static bool? VerifiedPaymentPeriod(HousingDeductionInput input) =>
        input.AmountsRestrictedToEmploymentPeriod is true ? true : null;

    private static bool? AtMost(decimal? actual, decimal limit) => actual is decimal value ? value >= 0m && value <= limit : null;

    private static bool? AtLeast(decimal? actual, decimal? limit) =>
        actual is decimal paid && limit is decimal required ? paid >= required : null;

    private static bool IsWithinMonths(DateOnly date, DateOnly reference, int months, bool includeBefore)
    {
        var lower = includeBefore
            ? reference <= DateOnly.MinValue.AddMonths(months) ? DateOnly.MinValue : reference.AddMonths(-months)
            : reference;
        var upper = reference >= DateOnly.MaxValue.AddMonths(-months) ? DateOnly.MaxValue : reference.AddMonths(months);
        return date >= lower && date <= upper;
    }
}
