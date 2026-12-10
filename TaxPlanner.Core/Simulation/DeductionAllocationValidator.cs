using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Validators.EvidenceIdentifier;

namespace TaxPlanner.Core.Simulation;

public sealed class DeductionAllocationValidator
{
    public const string BasicSource = "https://www.law.go.kr/lsSideInfoP.do?docCls=jo&joBrNo=00&joNo=0050&lsiSeq=280405&urlMode=lsScJoRltInfoR";
    public const string CreditSource = "https://www.law.go.kr/lsLinkCommonInfo.do?lsJoLnkSeq=1031480845";
    public const string CardSource = "https://www.law.go.kr/LSW/lsLinkCommonInfo.do?lsJoLnkSeq=1031681029";
    public const string NtsSource = "https://www.nts.go.kr/nts/na/ntt/selectNttInfo.do?nttSn=1348212";

    private readonly PersonalDeductionCalculator personal = new();

    internal static EligibilityStatus CurrentClaim(HouseholdIndividualResult owner, Guid person) => owner.ConfirmedNoIncome
        ? EligibilityStatus.Ineligible
        : owner.Settlement?.Selected?.Income?.Items.FirstOrDefault(item => item.Code == "basicFamily" && item.PersonId == person)?.Eligibility
            ?? (owner.IsComplete ? EligibilityStatus.Ineligible : EligibilityStatus.Unknown);

    internal EligibilityStatus CanClaim(int year, HouseholdTaxpayer owner, HouseholdIndividualResult current,
        DependentDeductionInput candidate, PersonalDeductionRules? rules)
    {
        if (current.ConfirmedNoIncome || candidate.Relationship == DeductionRelationship.Spouse)
            return EligibilityStatus.Ineligible;
        if (owner.Settlement?.IncomeDeductions?.Personal is not { Dependents: not null } details)
            return EligibilityStatus.Unknown;
        return personal.Calculate(year, current.Settlement?.EmploymentIncomeAmount,
                details with { Dependents = [candidate with { ClaimedBySomeoneElse = false }] }, rules)
            .SingleOrDefault(item => item.Code == "basicFamily" && item.PersonId == candidate.PersonId)?.Eligibility
            ?? EligibilityStatus.Unknown;
    }

    internal static IReadOnlyList<HouseholdAllocationIssue> ValidateCurrent(HouseholdTaxInput input, HouseholdTaxResult taxes,
        PersonalDeductionRules? rules)
    {
        var issues = (input.InputIssues ?? []).Select(reason => Issue("현재 배분", reason)).ToList();
        if (input.Primary.UserId == input.Spouse.UserId || input.Primary.UserId == Guid.Empty || input.Spouse.UserId == Guid.Empty
            || input.Dependents.Select(x => x.Id).Distinct().Count() != input.Dependents.Count
            || input.Dependents.Select(x => x.Primary.PersonId).Distinct().Count() != input.Dependents.Count
            || input.Dependents.Select(x => x.Spouse.PersonId).Distinct().Count() != input.Dependents.Count)
            issues.Add(Issue("현재 배분", "프로필 또는 공통 부양가족 연결이 중복되어 있습니다.", EligibilityStatus.Ineligible));

        var first = input.Primary.Settlement;
        var second = input.Spouse.Settlement;
        if (first is not null && first.DataKind != input.DataKind || second is not null && second.DataKind != input.DataKind)
            issues.Add(Issue("현재 배분", "두 프로필에 같은 자료 구분을 적용해 주세요.", EligibilityStatus.Ineligible));
        foreach (var dependent in input.Dependents)
        {
            var primary = CurrentClaim(taxes.Primary, dependent.Primary.PersonId);
            var spouse = CurrentClaim(taxes.Spouse, dependent.Spouse.PersonId);
            if (primary == EligibilityStatus.Eligible && spouse == EligibilityStatus.Eligible)
                issues.Add(Issue(dependent.Label, "동일 부양가족을 두 프로필이 기본공제 대상으로 적용 중입니다.", EligibilityStatus.Ineligible));
            if (!dependent.NoExternalClaimConfirmed || dependent.Primary.BirthDate is null
                || dependent.Primary.BirthDate != dependent.Spouse.BirthDate || ConflictingFacts(dependent.Primary, dependent.Spouse))
                issues.Add(Issue(dependent.Label, "동일 인물의 생년월일·소득·장애 여부가 일치하고 가구 밖 신청자가 없는지 확인해 주세요."));
            if (primary == EligibilityStatus.Unknown || spouse == EligibilityStatus.Unknown)
                issues.Add(Issue(dependent.Label, "현재 기본공제 신청자를 확인할 수 없습니다."));
            CheckCurrentExpenses(first, dependent.Primary.PersonId, spouse == EligibilityStatus.Eligible, dependent.Label, issues);
            CheckCurrentExpenses(second, dependent.Spouse.PersonId, primary == EligibilityStatus.Eligible, dependent.Label, issues);
        }

        var secondKeys = EvidenceKeys(second).ToHashSet();
        if (EvidenceKeys(first).Any(secondKeys.Contains))
            issues.Add(Issue("현재 배분", "두 프로필에 같은 공제 항목의 동일 증빙번호가 있습니다. 한 곳에서만 반영해 주세요.", EligibilityStatus.Ineligible));
        CheckSpouseIncome(first, taxes.Primary, taxes.Spouse, rules, issues);
        CheckSpouseIncome(second, taxes.Spouse, taxes.Primary, rules, issues);
        if (HasDualHousingClaims(taxes))
            issues.Add(Issue("현재 배분", "양쪽의 주거 공제가 적용되어 세대·계약·납부 관계와 별거 배우자 특례를 함께 확인해야 합니다."));
        return issues;
    }

    private static void CheckSpouseIncome(AnnualSettlementInput? input, HouseholdIndividualResult claimant,
        HouseholdIndividualResult other, PersonalDeductionRules? rules, List<HouseholdAllocationIssue> issues)
    {
        if (rules is null || other.Settlement is not { } settlement || settlement.EmploymentIncomeAmount <= rules.IncomeLimit
            || settlement.GrossSalary <= rules.SalaryOnlyLimit || settlement.EmploymentIncomeAmount is null || settlement.GrossSalary is null)
            return;

        var spouses = input?.IncomeDeductions?.Personal?.Dependents?.Where(row => row.Relationship == DeductionRelationship.Spouse) ?? [];
        if (spouses.Any(row => CurrentClaim(claimant, row.PersonId) == EligibilityStatus.Eligible
            || PersonalDeductionCalculator.IncomeEligible(row, rules) == true && row.ClaimedBySomeoneElse == false
                && input?.IncomeDeductions?.CardPurchases?.Any(card => card.FamilyMemberId == row.PersonId && card.Amount > 0m) == true))
            issues.Add(Issue("현재 배분", $"{claimant.Label}의 배우자 기본공제 또는 배우자 카드 입력이 배우자 프로필의 근로소득 기준과 일치하지 않습니다.",
                EligibilityStatus.Ineligible));
    }

    private static bool ConflictingFacts(DependentDeductionInput first, DependentDeductionInput second) =>
        Differs(first.AnnualIncomeAmount, second.AnnualIncomeAmount) || Differs(first.HasOnlyEmploymentIncome, second.HasOnlyEmploymentIncome)
        || Differs(first.GrossEmploymentIncome, second.GrossEmploymentIncome) || Differs(first.HasStatutoryDisability, second.HasStatutoryDisability)
        || Differs(first.DiedOn, second.DiedOn);

    private static bool Differs<T>(T? first, T? second) where T : struct => first.HasValue && second.HasValue && !first.Value.Equals(second.Value);

    internal static bool HasDualHousingClaims(HouseholdTaxResult taxes) => HousingClaimed(taxes.Primary) && HousingClaimed(taxes.Spouse);

    private static bool HousingClaimed(HouseholdIndividualResult owner) => owner.Settlement?.Selected is { } option
        && (option.Items.Any(row => row.Code == "rent" && row.AppliedAmount > 0m)
            || option.Income?.Items.Any(row => row.Code is "housingSavings" or "rentalDebt" or "housingRental" or "mortgage" or "housingMortgage"
                && row.DeductionAmount > 0m) == true);

    private static void CheckCurrentExpenses(AnnualSettlementInput? input, Guid person, bool claimedByPartner, string label,
        List<HouseholdAllocationIssue> issues)
    {
        foreach (var expense in FamilyExpenses(input, person).Where(expense => expense.Amount != 0m && expense.Status != EligibilityStatus.Ineligible))
        {
            if (claimedByPartner || expense.Payer == false)
                issues.Add(Issue(label, $"{expense.Label}는 실제 납부자 또는 기본공제 신청자 요건을 충족하지 않습니다.", EligibilityStatus.Ineligible));
            else if (expense.Payer is null || !expense.HasReceipt || expense.Status == EligibilityStatus.Unknown)
                issues.Add(Issue(label, $"{expense.Label}의 실제 납부자·증빙번호·공제 자격을 확인해 주세요."));
        }
        if (input?.IncomeDeductions?.CardPurchases?.Any(row => row.FamilyMemberId == person && row.Amount != 0m
            && (row.HouseholdCardUserConfirmed != true || !row.HouseholdReceiptVerified)) == true)
            issues.Add(Issue(label, "가족 카드의 실제 사용자와 증빙번호를 확인해 주세요."));
        if (claimedByPartner && (input?.Credits?.Donations?.Any(row => row.FamilyMemberPersonId == person
            && row.Principal != 0m && row.Eligibility != EligibilityStatus.Ineligible) == true))
            issues.Add(Issue(label, "다른 배우자의 기본공제 가족 명의 기부금이 포함되어 있습니다.", EligibilityStatus.Ineligible));
    }

    internal static IEnumerable<(string Label, decimal? Amount, EligibilityStatus Status, bool? Payer, bool HasReceipt)>
        FamilyExpenses(AnnualSettlementInput? input, Guid person)
    {
        foreach (var row in input?.Credits?.Medical ?? [])
            if (HasBeneficiary(row.HouseholdBeneficiaryId, row.BeneficiaryOrBirthId, person))
                yield return ("의료비", row.Paid, row.Eligibility, row.HouseholdPayerConfirmed, row.HouseholdReceiptVerified);
        foreach (var row in input?.Credits?.Education ?? [])
            if (HasBeneficiary(row.HouseholdBeneficiaryId, row.StudentId, person))
                yield return ("교육비", row.NetPaid, row.Eligibility, row.HouseholdPayerConfirmed, row.HouseholdReceiptVerified);
        foreach (var row in input?.Credits?.Insurance ?? [])
            if (row.HouseholdBeneficiaryId == person)
                yield return ("보험료", row.Paid, row.Eligibility, row.HouseholdPayerConfirmed, row.HouseholdReceiptVerified);
    }

    internal static bool HasBeneficiary(Guid? explicitId, string key, Guid person) =>
        explicitId == person || explicitId is null && Guid.TryParse(key, out var parsed) && parsed == person;

    private static IEnumerable<(string Category, string Key)> EvidenceKeys(AnnualSettlementInput? input)
    {
        if (input is null) { yield break; }
        foreach (var row in input.IncomeDeductions?.CardPurchases ?? [])
            if (row.Amount != 0m && Normalize(row.TransactionKey) is { Length: > 0 } key) { yield return ("card", key); }
        foreach (var row in input.Credits?.Medical ?? [])
            if (row.Paid != 0m && Normalize(row.ReceiptId) is { Length: > 0 } key) { yield return ("medical", key); }
        foreach (var row in input.Credits?.Education ?? [])
            if (row.NetPaid != 0m && Normalize(row.ReceiptId) is { Length: > 0 } key) { yield return ("education", key); }
        foreach (var row in input.Credits?.Insurance ?? [])
            if (row.Paid != 0m && Normalize(row.ReceiptId) is { Length: > 0 } key) { yield return ("insurance", key); }
        foreach (var row in input.Credits?.Donations ?? [])
            if (row.Principal != 0m && Normalize(row.RecordId) is { Length: > 0 } key) { yield return ("donation", key); }
        foreach (var receipt in input.Credits?.Rent?.CardReceiptIds ?? [])
            if (Normalize(receipt) is { Length: > 0 } key) { yield return ("card", key); }
    }

    internal static HouseholdAllocationIssue Issue(string combination, string reason, EligibilityStatus status = EligibilityStatus.Unknown) =>
        new(combination, reason, status);
}
