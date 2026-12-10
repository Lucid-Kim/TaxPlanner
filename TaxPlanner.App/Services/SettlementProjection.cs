using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.App.Services;

public sealed class SettlementProjection
{
    private readonly FinalTaxCalculator calculator = new();

    public AnnualSettlementResult Calculate(UserProfile user, TaxYearProfile year, DataKind kind, WorksheetDocument document,
        IReadOnlyList<FamilyMember> family, IReadOnlyList<EmploymentRecord> jobs, IReadOnlyList<MonthlySalary> monthly,
        IReadOnlyList<AnnualIncomeSummary> annual, SettlementBasis? basis = null, WorksheetDocument? annualPayroll = null) =>
        Evaluate(user, year, kind, document, family, jobs, monthly, annual, basis, annualPayroll).Result;

    public (AnnualSettlementResult Result, AnnualSettlementInput? Input) Evaluate(UserProfile user, TaxYearProfile year,
        DataKind kind, WorksheetDocument document, IReadOnlyList<FamilyMember> family, IReadOnlyList<EmploymentRecord> jobs,
        IReadOnlyList<MonthlySalary> monthly, IReadOnlyList<AnnualIncomeSummary> annual, SettlementBasis? basis = null,
        WorksheetDocument? annualPayroll = null, TaxRulePackage? package = null, string? ruleIssue = null)
    {
        if (ruleIssue is not null) { return (Incomplete(year.TaxYear, kind, ruleIssue), null); }
        if (year.EmploymentType == EmploymentType.Daily)
        {
            return (Incomplete(year.TaxYear, kind, "일용근로소득은 현재 일반 근로소득 정산 범위에 포함되지 않습니다."), null);
        }

        if (jobs.Count == 0)
        {
            return (Incomplete(year.TaxYear, kind, "기본정보에서 근무지를 등록한 후 급여를 입력해 주세요."), null);
        }

        if (HasDanglingReferences(document, family, jobs))
        {
            return (Incomplete(year.TaxYear, kind, "공제 자료가 연결하는 가족 또는 근무지를 다시 선택해 주세요."), null);
        }

        try
        {
            var input = BuildInput(user, year, kind, document, family, jobs, monthly, annual, basis, annualPayroll);
            input = input with { RulePackage = package };
            return (calculator.Calculate(input), input);
        }
        catch (OverflowException)
        {
            return (Incomplete(year.TaxYear, kind, "합산 금액이 처리 범위를 초과했습니다. 급여와 공제 금액을 확인해 주세요."), null);
        }
    }

    public AnnualSettlementInput BuildInput(UserProfile user, TaxYearProfile year, DataKind kind, WorksheetDocument document,
        IReadOnlyList<FamilyMember> family, IReadOnlyList<EmploymentRecord> jobs, IReadOnlyList<MonthlySalary> monthly,
        IReadOnlyList<AnnualIncomeSummary> annual, SettlementBasis? basis = null, WorksheetDocument? annualPayroll = null)
    {
        var payrollKind = basis.HasValue ? PayrollSheet.SettlementPayrollKind(kind, basis.Value) : kind;
        var taxpayer = One(document, "taxpayer");
        var facts = document.List("familyFacts");
        var priorTaxes = document.List("priorTax");
        var amounts = jobs.Select(job => (Job: job, Data: GetPayroll(job))).ToArray();
        var overall = PayrollSheet.Sum(amounts.Select(row => (SalaryAmounts?)row.Data).ToArray(), true);
        var dependents = family.Where(member => member.Eligibility != EligibilityStatus.Ineligible)
            .Select(member => BuildDependent(member, facts)).ToArray();
        var personal = new PersonalDeductionInput
        {
            TaxpayerBirthDate = user.BirthDate, TaxpayerHasStatutoryDisability = taxpayer?.Flag("disabled"),
            IsWoman = taxpayer?.Flag("woman"), HasLegalSpouse = taxpayer?.Flag("spouse")
                ?? (user.MarriageRegisteredOn?.Year > year.TaxYear ? false : user.IsMarried),
            IsHeadOfHousehold = year.IsHeadOfHousehold,
            Dependents = taxpayer?.Flag("familyReviewed") == true ? dependents : null,
        };
        var housing = One(document, "housing");
        var rental = One(document, "rental");
        var mortgage = One(document, "mortgage");
        var rent = One(document, "rent");
        var pension = One(document, "pension");
        return new AnnualSettlementInput
        {
            TaxYear = year.TaxYear, IsResident = year.IsResident, DataKind = kind,
            Employments = amounts.Select(row =>
            {
                var (job, salary) = row;
                var prior = priorTaxes.FirstOrDefault(entry => entry.Reference("job") == job.Id);
                var knownCurrent = job.Role is EmploymentRole.Primary or EmploymentRole.Other;
                return new EmploymentSettlementInput(job.Id,
                    new(PayrollSheet.Gross(salary) + salary.NonTaxablePay, salary.NonTaxablePay),
                    knownCurrent ? salary.WithheldIncomeTax : prior?.Money("national"),
                    knownCurrent ? salary.WithheldLocalIncomeTax : prior?.Money("local"))
                {
                    StartedOn = job.HiredOn, EndedOn = job.LeftOn, BasicPay = salary.BasicPay, TaxableBonus = salary.Bonus,
                };
            }).ToArray(),
            IncomeDeductions = new IncomeDeductionDetails
            {
                Personal = personal,
                PublicPension = new(overall.NationalPension, One(document, "publicPension")?.Money("amount")),
                SocialInsurance = new(overall.HealthInsurance, overall.LongTermCareInsurance, overall.EmploymentInsurance),
                Housing = new HousingDeductionInput
                {
                    AmountsRestrictedToEmploymentPeriod = housing?.Flag("period"), IsHeadAtYearEnd = housing?.Flag("head") ?? year.IsHeadOfHousehold,
                    IsSpouseOfHeadAtYearEnd = housing?.Flag("spouse"), HeadClaimsHousingDeduction = housing?.Flag("headClaim"),
                    HouseholdHadNoHomeAllYear = housing?.Flag("allYearNoHome"), HouseholdHomeCountAtYearEnd = housing?.Number("count"),
                    SavingsDeposits = housing?.Money("savings"), SavingsProofAndAccountQualified = housing?.Flag("proof"),
                    Rental = new(rental?.Money("amount"))
                    {
                        Lender = rental?.Choice<RentalLenderKind>("lender") ?? RentalLenderKind.Unknown, BorrowedOn = rental?.Date("borrowed"),
                        QualifyingLeaseDate = rental?.Date("lease"), QualifyingHomeSizeAndLand = rental?.Flag("size"),
                        HasEvidenceAndIsActualBorrower = rental?.Flag("proof"), LandlordPaidDirectlyOrQualifiedRefinance = rental?.Flag("direct"),
                        AnnualInterestRate = rental?.Money("rate") / 100m,
                    },
                    Mortgage = new(mortgage?.Money("amount"))
                    {
                        BorrowedOn = mortgage?.Date("borrowed"), TitleRegisteredOn = mortgage?.Date("registered"),
                        AssessedHomeValueAtAcquisition = mortgage?.Money("value"), TermYears = mortgage?.Number("term"),
                        FixedRateUnderStatute = mortgage?.Flag("fixed"), NonDeferredAmortizationUnderStatute = mortgage?.Flag("amortized"),
                        IsBorrowerAndHomeOwner = mortgage?.Flag("owner"), IsQualifyingSecuredPurchaseLoanWithEvidence = mortgage?.Flag("proof"),
                        ActuallyResidesInHome = mortgage?.Flag("resides"), UsesSpecialMortgageRegime = mortgage?.Flag("special"),
                    },
                },
                CardPurchases = Project("card", entry => new CardPurchaseInput(Receipt(entry), entry.Date("date") ?? new DateOnly(year.TaxYear, 1, 1),
                    entry.Date("date").HasValue ? entry.Money("amount") : null,
                    entry.Choice<CardPaymentMethod>("method") ?? CardPaymentMethod.Unknown,
                    entry.Choice<CardSpendingCategory>("category") ?? CardSpendingCategory.Unknown,
                    entry.Choice<CardPurchaseKind>("kind") ?? CardPurchaseKind.Unknown)
                {
                    FamilyMemberId = Member(entry)?.PersonId, QualifiedSportsAmount = entry.Money("sports"),
                    HouseholdCardUserConfirmed = entry.Flag("householdUser"), HouseholdReceiptVerified = entry.Text("receipt") is not null,
                    IsInEmploymentPeriod = entry.Date("date") is DateOnly date
                        ? jobs.Any(job => job.HiredOn <= date && !(job.LeftOn < date)) ? true
                            : jobs.Any(job => job.HiredOn is null) ? null : false
                        : null,
                }),
                Other = Project("otherIncome", entry => new OtherDeductionInput(entry.Text("code") ?? "", entry.Money("amount"), Eligible(entry))
                {
                    GrowthFund = new GrowthFundDeductionInput
                    {
                        DateOfBirth = entry.Date("birth"), SubscriptionDate = entry.Date("subscribed"),
                        HadTaxableEmploymentPreviousYear = entry.Flag("priorWages"), InvestmentCommitmentYears = entry.Number("years"),
                        IsQualifiedAccountAndNewInvestment = entry.Flag("qualified"), HasProofForThisTaxYear = entry.Flag("proof"),
                    },
                }),
            },
            Credits = new TaxCreditDetails
            {
                Children = taxpayer?.Flag("familyReviewed") == true
                    ? facts.Where(entry => entry.Flag("birthClaim") == true)
                        .Select(entry => new ChildCreditInput(Member(entry)?.PersonId ?? Guid.Empty, true)
                        {
                            BirthOrAdoptionOn = entry.Date("eventDate"), BirthOrAdoptionOrder = entry.Number("order"),
                        }).ToArray() : null,
                Marriage = new(user.MarriageRegisteredOn.HasValue ? true : user.IsMarried)
                {
                    RegisteredOn = user.MarriageRegisteredOn, AlreadyClaimed = taxpayer?.Flag("marriageUsed"),
                },
                Pension = new(pension?.Money("savings"), pension?.Money("irp"), pension?.Money("isa"))
                {
                    IsaTransferredWithin60Days = pension?.Flag("within"), IsTransferSplitAcrossYears = pension?.Flag("split"),
                    PreviousYearIsaLimitUsed = pension?.Money("prior"), IsaTransferredToPensionSavings = pension?.Flag("savingsAccount"),
                },
                Insurance = Project("insurance", entry => new InsuranceCreditInput(Receipt(entry), entry.Money("amount"),
                    entry.Flag("special") == true, entry.Flag("special") is null ? Unconfirmed(entry) : Eligible(entry), entry.Date("date"))
                {
                    HouseholdBeneficiaryId = Member(entry)?.PersonId, HouseholdPayerConfirmed = entry.Flag("householdPayer"),
                    HouseholdReceiptVerified = entry.Text("receipt") is not null,
                }),
                Medical = Project("medical", entry =>
                {
                    var category = entry.Choice<MedicalCreditKind>("kind");
                    return new MedicalCreditInput(Receipt(entry),
                        category == MedicalCreditKind.PostnatalCenter ? entry.Text("birthKey") ?? "" : PersonKey(entry),
                        category ?? MedicalCreditKind.Ordinary, entry.Money("amount"), entry.Money("indemnity") + entry.Money("reimbursement"),
                        category is null ? Unconfirmed(entry) : Eligible(entry), entry.Date("date"))
                    {
                        HasUncappedBeneficiary = entry.Flag("uncapped"),
                        HouseholdBeneficiaryId = Member(entry)?.PersonId, HouseholdPayerConfirmed = entry.Flag("householdPayer"),
                        HouseholdReceiptVerified = entry.Text("receipt") is not null,
                    };
                }),
                Education = Project("education", entry =>
                {
                    var category = entry.Choice<EducationCreditKind>("kind");
                    var student = Member(entry);
                    var inconsistent = category == EducationCreditKind.Self && student is not null
                        || category is EducationCreditKind.PrimaryArtsOrSports or EducationCreditKind.PreschoolOrSchool or EducationCreditKind.University
                        && student is null;
                    return new EducationCreditInput(Receipt(entry), PersonKey(entry), category ?? EducationCreditKind.Self, entry.Money("amount"),
                        category is null || inconsistent ? Unconfirmed(entry) : Eligible(entry), entry.Date("date"))
                    {
                        GradeAtYearEnd = entry.Number("grade"), StudentBirthDate = student?.BirthDate,
                        HouseholdBeneficiaryId = student?.PersonId, HouseholdPayerConfirmed = entry.Flag("householdPayer"),
                        HouseholdReceiptVerified = entry.Text("receipt") is not null,
                    };
                }),
                Rent = new(rent?.Money("amount"), rent is null ? null : Eligible(rent))
                {
                    HouseholdRentsWithoutOwningAtYearEnd = rent?.Flag("noHome") ?? year.IsWithoutHomeOwnership,
                    IsHeadOrQualifiedMember = rent?.Flag("head"), TenantAndRegisteredAddressMatch = rent?.Flag("address"),
                    MeetsHomeSizeOrValue = rent?.Flag("size"), IncludedInCardDeduction = rent?.Flag("card"),
                    CardReceiptIds = rent?.Text("receipts")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) ?? [],
                    UsesSeparateResidenceSpouseRule = rent?.Flag("separate"), RelatedSpouseLimitUsed = rent?.Money("spouse"),
                },
                Donations = Project("donations", entry =>
                {
                    var category = entry.Choice<DonationCreditKind>("kind");
                    var familyGift = entry.Reference("family") is not null;
                    var personalOnly = category is DonationCreditKind.Political or DonationCreditKind.Hometown
                        or DonationCreditKind.HometownDisaster or DonationCreditKind.EmployeeStock;
                    return new DonationCreditInput(Receipt(entry), category ?? DonationCreditKind.General,
                        entry.Number("year") ?? 0, entry.Money("amount"),
                        familyGift && personalOnly ? EligibilityStatus.Ineligible : category is null ? Unconfirmed(entry) : Eligible(entry))
                    {
                        FamilyMemberPersonId = Member(entry)?.PersonId,
                    };
                }),
                SmeReductions = Project("sme", entry => new SmeReductionInput(entry.Reference("job") ?? Guid.Empty,
                    entry.Choice<SmeReductionKind>("kind") ?? SmeReductionKind.Youth, entry.Money("amount"),
                    entry.Choice<SmeReductionKind>("kind").HasValue ? Eligible(entry) : Unconfirmed(entry), entry.Date("start"), entry.Date("end"))
                    { UsesMilitaryReturnExtension = entry.Flag("military") }),
                OtherReductions = Project("otherReduction", entry => new OtherWageReductionInput(
                    entry.Choice<OtherWageReductionKind>("kind") ?? OtherWageReductionKind.GovernmentAgreement,
                    entry.Money("amount"), entry.Choice<OtherWageReductionKind>("kind").HasValue ? Eligible(entry) : Unconfirmed(entry))),
            },
        };

        FamilyMember? Member(EntryData entry) =>
            entry.Reference("family") is Guid id ? family.FirstOrDefault(member => member.Id == id) : null;
        string PersonKey(EntryData entry) => Member(entry)?.PersonId.ToString("N") ?? "self";
        IReadOnlyList<T>? Project<T>(string key, Func<EntryData, T> project) =>
            document.Reviewed.Contains(key) ? document.List(key).Select(project).ToArray() : null;
        SalaryAmounts GetPayroll(EmploymentRecord job)
        {
            if (!document.AnnualPayroll)
            {
                return PayrollSheet.GetMonthlyTotals(job, year.TaxYear, payrollKind, monthly,
                    requireUnenteredMonths: basis != SettlementBasis.Recorded || kind == DataKind.Simulated);
            }

            return GetAnnualPayroll(annualPayroll ?? document, jobs.Count, job, annual, payrollKind) ?? new SalaryAmounts();
        }
    }

    internal static SalaryAmounts? GetAnnualPayroll(WorksheetDocument payroll, int jobs, EmploymentRecord job,
        IReadOnlyList<AnnualIncomeSummary> annual, DataKind kind) => payroll.AnnualPerJob || jobs > 1
            ? payroll.AnnualByJob.GetValueOrDefault(job.Id)
            : annual.FirstOrDefault(row => row.DataKind == kind)?.Amounts;

    private static EntryData? One(WorksheetDocument document, string key) => document.List(key).FirstOrDefault();
    private static string Receipt(EntryData entry) => entry.Text("receipt") ?? entry.Id.ToString("N");
    private static EligibilityStatus Eligible(EntryData entry) => entry.Choice<EligibilityStatus>("eligible") ?? EligibilityStatus.Unknown;
    private static EligibilityStatus Unconfirmed(EntryData entry) =>
        Eligible(entry) == EligibilityStatus.Ineligible ? EligibilityStatus.Ineligible : EligibilityStatus.Unknown;
    internal static DependentDeductionInput BuildDependent(FamilyMember member, IReadOnlyList<EntryData> facts)
    {
        var entry = facts.FirstOrDefault(row => row.Reference("family") == member.Id);
        return new(member.PersonId, entry?.Choice<DeductionRelationship>("relationship") ?? Relation(member.Relationship))
        {
            BirthDate = member.BirthDate, DiedOn = entry?.Date("died"), AnnualIncomeAmount = member.IncomeAmount,
            GrossEmploymentIncome = member.GrossSalaryIfOnlyEmploymentIncome, HasOnlyEmploymentIncome = entry?.Flag("onlyWages"),
            HasStatutoryDisability = member.HasDisability, ClaimedBySomeoneElse = member.IsClaimedByAnotherFamilyMember,
            MeetsSupportRequirement = entry?.Flag("supported"), MeetsSpecialRelationshipRequirement = entry?.Flag("special"),
        };
    }

    private static DeductionRelationship Relation(FamilyRelationship relationship) => relationship switch
    {
        FamilyRelationship.Spouse => DeductionRelationship.Spouse,
        FamilyRelationship.Child or FamilyRelationship.Grandchild => DeductionRelationship.Descendant,
        FamilyRelationship.Parent or FamilyRelationship.ParentInLaw or FamilyRelationship.Grandparent => DeductionRelationship.Ascendant,
        FamilyRelationship.Sibling => DeductionRelationship.Sibling,
        FamilyRelationship.Other => DeductionRelationship.Other,
        _ => DeductionRelationship.Unknown,
    };

    internal static bool HasDanglingReferences(WorksheetDocument document, IReadOnlyList<FamilyMember> family, IReadOnlyList<EmploymentRecord> jobs)
    {
        var familyIds = family.Select(item => item.Id).ToHashSet();
        var jobIds = jobs.Select(item => item.Id).ToHashSet();
        return document.AnnualByJob.Keys.Any(id => !jobIds.Contains(id))
            || document.Sections.Values.SelectMany(entries => entries).Any(entry =>
            entry.Reference("family") is Guid person && !familyIds.Contains(person)
            || entry.Reference("job") is Guid job && !jobIds.Contains(job));
    }

    private static AnnualSettlementResult Incomplete(int year, DataKind kind, string reason) => new(year, kind,
        TaxCalculationStatus.Incomplete, null, null, [], new(null, null, null, null), [reason], []);
}
