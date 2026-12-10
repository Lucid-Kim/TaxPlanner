using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Models.SimpleAmount;

namespace TaxPlanner.Core.Calculators;

public sealed class SimpleSettlementCalculator
{
    private static readonly SimpleAmount[] Required = [GrossSalary, IncomeTaxPaid, LocalIncomeTaxPaid];
    private static readonly Guid AnnualPayrollId = new("e80dcd22-64f4-4199-98fa-f57d50ab1788");
    private static readonly (SimpleAmount Field, CardPaymentMethod Payment, CardSpendingCategory Category)[] CardFields =
    [
        (CreditCard, CardPaymentMethod.CreditCard, CardSpendingCategory.General),
        (DebitCard, CardPaymentMethod.DebitCard, CardSpendingCategory.General),
        (CashReceipt, CardPaymentMethod.CashReceipt, CardSpendingCategory.General),
        (Market, CardPaymentMethod.Unknown, CardSpendingCategory.TraditionalMarket),
        (Transit, CardPaymentMethod.Unknown, CardSpendingCategory.PublicTransport),
        (CultureCredit, CardPaymentMethod.CreditCard, CardSpendingCategory.CulturalExpense),
        (CultureOther, CardPaymentMethod.DebitCard, CardSpendingCategory.CulturalExpense),
    ];

    private readonly TaxRuleValidator validator = new();
    private readonly FinalTaxCalculator calculator = new();

    private IEnumerable<TaxRuleRelease> SupportedReleases => validator.Catalog.Where(release => release is
        { IsDefault: true, Status: TaxRuleStatus.Verified, DeductionDocument: not null, CreditDocument: not null });

    public IReadOnlyList<int> SupportedYears => SupportedReleases.Select(release => release.TaxYear).OrderDescending().ToArray();

    public SimpleSettlementResult Calculate(SimpleSettlementInput input)
    {
        var issues = new List<SimpleSettlementIssue>();
        var release = SupportedReleases.SingleOrDefault(candidate => candidate.TaxYear == input.TaxYear);
        if (release is null) { issues.Add(new(null, "전체 정산 규칙을 검증한 귀속연도를 선택해 주세요.")); }

        foreach (var field in Required.Where(field => input.Get(field) is null))
        {
            issues.Add(new(field, "금액을 입력해 주세요. 해당 금액이 없으면 0원을 입력합니다."));
        }
        foreach (var (field, value) in input.Amounts)
        {
            if (value is decimal amount && (amount < 0m || amount != decimal.Truncate(amount)))
            {
                issues.Add(new(field, "0 이상의 정수 금액을 원 단위로 입력해 주세요."));
            }
        }

        if (!input.BasicScopeConfirmed)
        {
            issues.Add(new(null, "근로소득만 있는 거주자이며 본인 기본공제로 계산한다는 점을 확인해 주세요."));
        }
        if (!input.EmptyClaimsAreOmitted && Enum.GetValues<SimpleAmount>().Any(field => !Required.Contains(field) && input.Get(field) is null))
        {
            issues.Add(new(null, "비워 둔 선택 공제를 이번 계산에서 제외할지 확인해 주세요."));
        }
        if (!input.EligibleTotalsConfirmed && input.Amounts.Any(item => !Required.Contains(item.Key) && item.Value > 0m))
        {
            issues.Add(new(null, "본인 부담 적격 금액과 근로기간 조건을 확인해 주세요."));
        }

        var medical = input.Get(Medical);
        var reimbursement = input.Get(MedicalReimbursements);
        if (medical > 0m && reimbursement is null)
        {
            issues.Add(new(MedicalReimbursements, "실손보험금 등 보전액을 입력해 주세요. 없으면 0원을 입력합니다."));
        }
        else if (reimbursement > medical.GetValueOrDefault())
        {
            issues.Add(new(MedicalReimbursements, "보전액은 입력한 본인 의료비를 초과할 수 없습니다."));
        }

        var hasCardSpending = CardFields.Any(card => input.Get(card.Field) > 0m);
        if (input.Get(Rent) > 0m)
        {
            if (input.RentRequirementsMet is null) { issues.Add(new(null, "월세 공제 요건 충족 여부를 선택해 주세요.")); }
            if (input.RentRequirementsMet == true && hasCardSpending && !input.RentExcludedFromCards)
            {
                issues.Add(new(null, "월세 현금영수증을 카드 합계에서 제외하고 확인란을 선택해 주세요."));
            }
        }
        if (issues.Count > 0 || release is null) { return new(null, null, issues.AsReadOnly()); }

        try
        {
            var package = validator.ReadBundled(release);
            return new(calculator.Calculate(Project(input, package)), package.Version, []);
        }
        catch (Exception error) when (error is TaxRuleValidationException or IOException or UnauthorizedAccessException)
        {
            return new(null, null, [new(null, "배포된 세법 규칙의 무결성 또는 읽기 상태를 확인해 주세요.")]);
        }
    }

    private static AnnualSettlementInput Project(SimpleSettlementInput input, TaxRulePackage package)
    {
        var rent = Amount(Rent);
        var rentEligible = input.RentRequirementsMet == true;
        var donations = new[] { Donation(GeneralDonation, DonationCreditKind.General), Donation(ReligiousDonation, DonationCreditKind.Religious),
            Donation(HometownDonation, DonationCreditKind.Hometown) }.Where(entry => entry.Principal > 0m).ToArray();

        return new AnnualSettlementInput
        {
            TaxYear = input.TaxYear, IsResident = true, DataKind = DataKind.Estimated,
            Choice = SettlementDeductionChoice.Automatic, RulePackage = package,
            Employments = [new(AnnualPayrollId, new(Amount(GrossSalary), 0m), Amount(IncomeTaxPaid), Amount(LocalIncomeTaxPaid))],
            IncomeDeductions = new()
            {
                Personal = new() { ClaimsOnlyBasicSelf = true, Dependents = [] },
                PublicPension = new(Amount(NationalPension), Amount(OtherPublicPension)),
                SocialInsurance = new(Amount(HealthInsurance), Amount(LongTermCareInsurance), Amount(EmploymentInsurance)),
                Housing = new() { SavingsDeposits = 0m, Rental = new(0m), Mortgage = new(0m) },
                CardPurchases = CardFields.Where(card => Amount(card.Field) > 0m).Select(card => new CardPurchaseInput(
                    card.Field.ToString(), default, Amount(card.Field), card.Payment, card.Category, CardPurchaseKind.OrdinaryEligible)
                    { ConfirmedAggregateYear = input.TaxYear, IsInEmploymentPeriod = true }).ToArray(),
                Other = [],
            },
            Credits = TaxCreditDetails.None with
            {
                Pension = new(Amount(PensionSavings), Amount(RetirementPension), 0m),
                Insurance = Amount(Insurance) > 0m ? [new("insurance", Amount(Insurance), false, EligibilityStatus.Eligible, null)
                    { IsConfirmedEmploymentPeriodTotal = true }] : [],
                Medical = Amount(Medical) > 0m ? [new("medical", "self", MedicalCreditKind.Uncapped, Amount(Medical),
                    Amount(MedicalReimbursements), EligibilityStatus.Eligible, null) { IsConfirmedEmploymentPeriodTotal = true }] : [],
                Education = Amount(Education) > 0m ? [new("education", "self", EducationCreditKind.Self, Amount(Education),
                    EligibilityStatus.Eligible, null) { IsConfirmedEmploymentPeriodTotal = true }] : [],
                Rent = new(rent, rentEligible ? EligibilityStatus.Eligible : EligibilityStatus.Ineligible)
                {
                    HouseholdRentsWithoutOwningAtYearEnd = rentEligible, IsHeadOrQualifiedMember = rentEligible,
                    TenantAndRegisteredAddressMatch = rentEligible, MeetsHomeSizeOrValue = rentEligible,
                    IncludedInCardDeduction = false, UsesSeparateResidenceSpouseRule = false,
                },
                Donations = donations,
            },
        };

        decimal Amount(SimpleAmount field) => input.Get(field).GetValueOrDefault();

        DonationCreditInput Donation(SimpleAmount field, DonationCreditKind kind) =>
            new(field.ToString(), kind, input.TaxYear, Amount(field), EligibilityStatus.Eligible);
    }
}
