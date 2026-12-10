using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Models;

public enum SettlementDeductionChoice { Automatic, Itemized, Standard }
public enum SettlementBalanceKind { Incomplete, Refund, AdditionalPayment, Even }
public enum SmeReductionKind { Youth, Senior, Disability, CareerInterruption }
public enum OtherWageReductionKind { GovernmentAgreement, InternationalTransport }
public enum MedicalCreditKind { Ordinary, Uncapped, PrematureOrCongenital, Infertility, Glasses, PostnatalCenter }
public enum EducationCreditKind { Self, PreschoolOrSchool, University, DisabilityRehabilitation, PrimaryArtsOrSports }
public enum DonationCreditKind { Political, Hometown, HometownDisaster, Special, EmployeeStock, General, Religious }

public sealed record AnnualSettlementInput
{
    public required int TaxYear { get; init; }
    public bool? IsResident { get; init; }
    public DataKind DataKind { get; init; } = DataKind.Actual;
    public IReadOnlyList<EmploymentSettlementInput>? Employments { get; init; }
    public IncomeDeductionDetails? IncomeDeductions { get; init; }
    public TaxCreditDetails? Credits { get; init; }
    public SettlementDeductionChoice Choice { get; init; }
    public TaxRulePackage? RulePackage { get; init; }
}

// 기납부액은 동일 근무지의 중도정산 전 원천징수액과 정산 후 결정세액을 중복 입력하지 않는다.
// 종전근무지는 원천징수영수증상 해당 근무분 결정세액, 현 근무지는 해당 근무분 기납부액을 입력한다.
public sealed record EmploymentSettlementInput(
    Guid EmploymentId, EmploymentIncomeInput Income, decimal? PrepaidIncomeTax, decimal? PrepaidLocalIncomeTax)
{
    public DateOnly? StartedOn { get; init; }
    public DateOnly? EndedOn { get; init; }
    public decimal? BasicPay { get; init; }
    public decimal? TaxableBonus { get; init; }
}

public sealed record TaxCreditDetails
{
    // null은 미확인, 빈 목록과 0원은 해당 항목이 없음을 확인한 상태다.
    public static TaxCreditDetails None { get; } = new()
    {
        Children = [], Marriage = new(false), Pension = new(0m, 0m, 0m), Insurance = [],
        Medical = [], Education = [], Rent = new(0m, null), Donations = [],
        SmeReductions = [], OtherReductions = [],
    };

    public IReadOnlyList<ChildCreditInput>? Children { get; init; }
    public MarriageCreditInput? Marriage { get; init; }
    public PensionCreditInput? Pension { get; init; }
    public IReadOnlyList<InsuranceCreditInput>? Insurance { get; init; }
    public IReadOnlyList<MedicalCreditInput>? Medical { get; init; }
    public IReadOnlyList<EducationCreditInput>? Education { get; init; }
    public RentCreditInput? Rent { get; init; }
    public IReadOnlyList<DonationCreditInput>? Donations { get; init; }
    public IReadOnlyList<SmeReductionInput>? SmeReductions { get; init; }
    public IReadOnlyList<OtherWageReductionInput>? OtherReductions { get; init; }
}

public sealed record ChildCreditInput(Guid PersonId, bool? IsChildOrAdoptee)
{
    public DateOnly? BirthOrAdoptionOn { get; init; }
    public int? BirthOrAdoptionOrder { get; init; }
}

public sealed record MarriageCreditInput(bool? HasRegistration)
{
    public DateOnly? RegisteredOn { get; init; }
    public bool? AlreadyClaimed { get; init; }
}

// 모두 본인이 납입한 적격 금액이다. ISA 전환금은 다른 두 금액에 포함하지 않는다.
public sealed record PensionCreditInput(decimal? Savings, decimal? Retirement, decimal? IsaTransfer)
{
    public bool? IsaTransferredWithin60Days { get; init; }
    public decimal? PreviousYearIsaLimitUsed { get; init; }
    public bool? IsTransferSplitAcrossYears { get; init; }
    public bool? IsaTransferredToPensionSavings { get; init; }
}

public sealed record InsuranceCreditInput(string ReceiptId, decimal? Paid, bool IsDisabilityOnly,
    EligibilityStatus Eligibility, DateOnly? PaidOn)
{
    public bool IsConfirmedEmploymentPeriodTotal { get; init; }
    public Guid? HouseholdBeneficiaryId { get; init; }
    public bool? HouseholdPayerConfirmed { get; init; }
    public bool HouseholdReceiptVerified { get; init; }
}

// 수령인의 법정 자격과 지출 종류는 증빙으로 확인한다. 안경·산후조리원 한도에는 개인·출산별 ID를 쓴다.
public sealed record MedicalCreditInput(string ReceiptId, string BeneficiaryOrBirthId,
    MedicalCreditKind Kind, decimal? Paid, decimal? Reimbursed, EligibilityStatus Eligibility, DateOnly? PaidOn)
{
    public bool IsConfirmedEmploymentPeriodTotal { get; init; }
    public bool? HasUncappedBeneficiary { get; init; }
    public Guid? HouseholdBeneficiaryId { get; init; }
    public bool? HouseholdPayerConfirmed { get; init; }
    public bool HouseholdReceiptVerified { get; init; }
}

public sealed record EducationCreditInput(string ReceiptId, string StudentId, EducationCreditKind Kind,
    decimal? NetPaid, EligibilityStatus Eligibility, DateOnly? PaidOn)
{
    public bool IsConfirmedEmploymentPeriodTotal { get; init; }
    public DateOnly? StudentBirthDate { get; init; }
    public int? GradeAtYearEnd { get; init; }
    public Guid? HouseholdBeneficiaryId { get; init; }
    public bool? HouseholdPayerConfirmed { get; init; }
    public bool HouseholdReceiptVerified { get; init; }
}

// EligiblePaid는 임대차계약 금액을 해당 연도 및 근로 기간의 적격 임차일수로 안분한 금액이다.
public sealed record RentCreditInput(decimal? EligiblePaid, EligibilityStatus? Evidence)
{
    public bool? HouseholdRentsWithoutOwningAtYearEnd { get; init; }
    public bool? IsHeadOrQualifiedMember { get; init; }
    public bool? TenantAndRegisteredAddressMatch { get; init; }
    public bool? MeetsHomeSizeOrValue { get; init; }
    public bool? IncludedInCardDeduction { get; init; }
    public IReadOnlyList<string> CardReceiptIds { get; init; } = [];
    public bool? UsesSeparateResidenceSpouseRule { get; init; }
    public decimal? RelatedSpouseLimitUsed { get; init; }
}

public sealed record DonationCreditInput(string RecordId, DonationCreditKind Kind, int OriginYear,
    decimal? Principal, EligibilityStatus Eligibility)
{
    public Guid? FamilyMemberPersonId { get; init; }
}

// 감면대상 총급여는 근무지별 총급여의 부분집합이다. 감면대상 취업일과 최종 인정일은 증빙 기준이다.
public sealed record SmeReductionInput(Guid EmploymentId, SmeReductionKind Kind, decimal? QualifiedGrossSalary,
    EligibilityStatus Eligibility, DateOnly? QualifiedStart, DateOnly? QualifiedThrough)
{
    public bool? UsesMilitaryReturnExtension { get; init; }
}

// 협정/상호주의와 해당 소득을 확인한 금액만 포함한다.
public sealed record OtherWageReductionInput(OtherWageReductionKind Kind, decimal? QualifiedEmploymentIncome,
    EligibilityStatus Eligibility);
