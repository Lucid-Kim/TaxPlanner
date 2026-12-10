using TaxPlanner.Core.Enums;

namespace TaxPlanner.Core.Models;

public sealed record IncomeDeductionDetails
{
    public PersonalDeductionInput? Personal { get; init; }
    public PublicPensionDeductionInput? PublicPension { get; init; }
    public SocialInsuranceDeductionInput? SocialInsurance { get; init; }
    public HousingDeductionInput? Housing { get; init; }
    public IReadOnlyList<CardPurchaseInput>? CardPurchases { get; init; }
    public IReadOnlyList<OtherDeductionInput>? Other { get; init; }
}

public enum DeductionRelationship
{
    Unknown,
    Spouse,
    Ascendant,
    Descendant,
    AdoptedChild,
    Sibling,
    BasicLivelihoodRecipient,
    FosterChild,
    DisabledDescendantSpouse,
    Other,
}

public sealed record PersonalDeductionInput
{
    public bool ClaimsOnlyBasicSelf { get; init; }
    public DateOnly? TaxpayerBirthDate { get; init; }
    public bool? TaxpayerHasStatutoryDisability { get; init; }
    public bool? IsWoman { get; init; }
    public bool? HasLegalSpouse { get; init; }
    public bool? IsHeadOfHousehold { get; init; }
    public IReadOnlyList<DependentDeductionInput>? Dependents { get; init; }
}

public sealed record DependentDeductionInput(Guid PersonId, DeductionRelationship Relationship)
{
    public DateOnly? BirthDate { get; init; }
    public DateOnly? DiedOn { get; init; }
    public decimal? AnnualIncomeAmount { get; init; }
    public bool? HasOnlyEmploymentIncome { get; init; }
    public decimal? GrossEmploymentIncome { get; init; }
    public bool? HasStatutoryDisability { get; init; }
    public bool? MeetsSupportRequirement { get; init; }
    public bool? MeetsSpecialRelationshipRequirement { get; init; }
    public bool? ClaimedBySomeoneElse { get; init; }
}

// 각 금액은 해당 귀속연도에 실제 납부한 본인 부담금이다.
public sealed record PublicPensionDeductionInput(decimal? NationalPension, decimal? OtherPublicPension);
public sealed record SocialInsuranceDeductionInput(decimal? HealthInsurance, decimal? LongTermCareInsurance, decimal? EmploymentInsurance);

public enum CardPurchaseKind
{
    Unknown,
    OrdinaryEligible,
    Medical,
    EligibleEducationOrUniform,
    UsedCar,
    Overseas,
    Business,
    InsuranceOrPension,
    Tuition,
    TaxOrUtility,
    Donation,
    NewCarOrRegistrableProperty,
    GiftCertificate,
    OtherStatutorilyExcluded,
}

public sealed record CardPurchaseInput(
    string TransactionKey,
    DateOnly PaidOn,
    decimal? Amount,
    CardPaymentMethod PaymentMethod,
    CardSpendingCategory SpendingCategory,
    CardPurchaseKind PurchaseKind)
{
    // 근로기간 및 법정 분류를 확인한 연간 합계의 귀속연도. 거래일 대신 이 범위를 사용한다.
    public int? ConfirmedAggregateYear { get; init; }
    // null은 본인 거래로 확인되었음을 뜻한다. 가족 지출은 로컬 인물 ID를 사용한다.
    public Guid? FamilyMemberId { get; init; }
    public bool? IsInEmploymentPeriod { get; init; }
    public bool? HouseholdCardUserConfirmed { get; init; }
    public bool HouseholdReceiptVerified { get; init; }

    // 지정 수영장·체력단련장 확인분에만 입력한다. 혼합 이용료는 증빙상 체육시설 이용분을 입력한다.
    public decimal? QualifiedSportsAmount { get; init; }
}

public sealed record HousingDeductionInput
{
    public bool? AmountsRestrictedToEmploymentPeriod { get; init; }
    public bool? IsHeadAtYearEnd { get; init; }
    public bool? IsSpouseOfHeadAtYearEnd { get; init; }
    public bool? HeadClaimsHousingDeduction { get; init; }
    public bool? HouseholdHadNoHomeAllYear { get; init; }
    public int? HouseholdHomeCountAtYearEnd { get; init; }
    public decimal? SavingsDeposits { get; init; }
    public bool? SavingsProofAndAccountQualified { get; init; }
    public RentalDebtInput? Rental { get; init; }
    public MortgageDeductionInput? Mortgage { get; init; }
}

public enum RentalLenderKind { Unknown, FinancialInstitution, NonBusinessResident }

public sealed record RentalDebtInput(decimal? PrincipalAndInterest)
{
    public RentalLenderKind Lender { get; init; }
    public DateOnly? BorrowedOn { get; init; }
    // 최초 임대차의 빠른 입주·전입일 또는 법이 인정하는 갱신·이주 기준일을 지정한다.
    public DateOnly? QualifyingLeaseDate { get; init; }
    public bool? QualifyingHomeSizeAndLand { get; init; }
    public bool? HasEvidenceAndIsActualBorrower { get; init; }
    public bool? LandlordPaidDirectlyOrQualifiedRefinance { get; init; }
    public decimal? AnnualInterestRate { get; init; }
}

public sealed record MortgageDeductionInput(decimal? PersonalShareOfInterest)
{
    public DateOnly? BorrowedOn { get; init; }
    public DateOnly? TitleRegisteredOn { get; init; }
    public decimal? AssessedHomeValueAtAcquisition { get; init; }
    public int? TermYears { get; init; }
    public bool? FixedRateUnderStatute { get; init; }
    public bool? NonDeferredAmortizationUnderStatute { get; init; }
    public bool? IsBorrowerAndHomeOwner { get; init; }
    public bool? IsQualifyingSecuredPurchaseLoanWithEvidence { get; init; }
    public bool? ActuallyResidesInHome { get; init; }
    // 대환·연장·승계·분양권 특례는 별도 검증 대상이다.
    public bool? UsesSpecialMortgageRegime { get; init; }
}

public sealed record OtherDeductionInput(string Code, decimal? Amount, EligibilityStatus Eligibility)
{
    public GrowthFundDeductionInput? GrowthFund { get; init; }
}

public sealed record GrowthFundDeductionInput
{
    public DateOnly? DateOfBirth { get; init; }
    public DateOnly? SubscriptionDate { get; init; }
    public bool? HadTaxableEmploymentPreviousYear { get; init; }
    public int? InvestmentCommitmentYears { get; init; }
    public bool? IsQualifiedAccountAndNewInvestment { get; init; }
    public bool? HasProofForThisTaxYear { get; init; }
}
