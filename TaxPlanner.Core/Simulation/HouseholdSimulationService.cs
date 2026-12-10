using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using static TaxPlanner.Core.Simulation.DeductionAllocationValidator;
using static TaxPlanner.Core.Validators.EvidenceIdentifier;

namespace TaxPlanner.Core.Simulation;

public sealed class HouseholdSimulationService
{
    internal sealed record Change(HouseholdDependent Dependent, HouseholdRole? Current, HouseholdRole? Proposed);

    internal (HouseholdTaxInput Input, IReadOnlyList<string> Conditions, string? Pending) Apply(
        HouseholdTaxInput original, IReadOnlyList<Change> changes)
    {
        var primary = original.Primary.Settlement is { } first ? SimulationService.Copy(first) with { DataKind = DataKind.Simulated } : null;
        var spouse = original.Spouse.Settlement is { } second ? SimulationService.Copy(second) with { DataKind = DataKind.Simulated } : null;
        var conditions = new List<string>();
        foreach (var change in changes.Where(item => item.Current != item.Proposed))
        {
            var person = change.Dependent;
            var receiver = change.Proposed == HouseholdRole.Primary ? primary : spouse;
            if (change.Proposed is null || receiver is null)
                return (original, [], $"{person.Label}의 변경 후 신청자 자료를 확인해 주세요.");

            var primaryCards = Cards(primary, person.Primary.PersonId);
            var spouseCards = Cards(spouse, person.Spouse.PersonId);
            var cards = primaryCards.Concat(spouseCards).ToArray();
            if (cards.Any(row => row.HouseholdCardUserConfirmed != true || !row.HouseholdReceiptVerified
                || row.Amount is null || row.PaidOn.Year != original.TaxYear || string.IsNullOrWhiteSpace(row.TransactionKey))
                || cards.Select(row => Normalize(row.TransactionKey)).Distinct().Count() != cards.Length)
                return (original, [], $"{person.Label}의 가족 카드 실제 사용자·귀속연도·중복 증빙을 확인해 주세요.");
            if (HasRentOverlap(primary, primaryCards) || HasRentOverlap(spouse, spouseCards))
                return (original, [], $"{person.Label}의 카드 거래에 월세 증빙이 연결되어 중복 여부를 확인해야 합니다.");

            var selectedFacts = change.Proposed == HouseholdRole.Primary ? person.Primary : person.Spouse;
            var primaryChild = person.PrimaryChild ?? primary?.Credits?.Children?.FirstOrDefault(row => row.PersonId == person.Primary.PersonId);
            var spouseChild = person.SpouseChild ?? spouse?.Credits?.Children?.FirstOrDefault(row => row.PersonId == person.Spouse.PersonId);
            var selectedChild = change.Proposed == HouseholdRole.Primary ? primaryChild : spouseChild;
            var otherChild = change.Proposed == HouseholdRole.Primary ? spouseChild : primaryChild;
            if (otherChild is not null && (selectedChild?.BirthOrAdoptionOn != otherChild.BirthOrAdoptionOn
                || selectedChild?.BirthOrAdoptionOrder is not > 0))
                return (original, [], $"{person.Label}의 변경 후 신청자 자료에서 출산·입양일과 순서를 확인해 주세요.");
            if (HasFamilyDonation(primary, person.Primary.PersonId) || HasFamilyDonation(spouse, person.Spouse.PersonId))
                return (original, [], $"{person.Label}의 기부금 명의와 당해·이월 공제 이력을 확인해야 합니다.");

            var moved = cards.Select(row => row with
            {
                FamilyMemberId = selectedFacts.PersonId,
                IsInEmploymentPeriod = InEmploymentPeriod(receiver.Employments, row.PaidOn),
            }).ToArray();
            if (moved.Any(row => row.IsInEmploymentPeriod is null))
                return (original, [], $"{person.Label}의 가족 카드 사용일을 변경 후 근무기간과 대조할 수 없습니다.");

            var primarySelected = change.Proposed == HouseholdRole.Primary;
            primary = ApplyPerson(primary, person.Primary, primarySelected, primaryChild, primarySelected ? moved : []);
            spouse = ApplyPerson(spouse, person.Spouse, !primarySelected, spouseChild, primarySelected ? [] : moved);
            var claimant = primarySelected ? original.Primary.Label : original.Spouse.Label;
            conditions.Add($"{person.Label} 기본공제와 해당 추가·자녀 공제는 {claimant}의 요건으로 다시 계산했습니다.");
            if (moved.Length > 0)
                conditions.Add($"{person.Label} 명의 카드 {moved.Length}건은 {claimant}의 소득·부양·근무기간 요건으로 다시 계산했습니다.");
            var former = primarySelected ? original.Spouse.Settlement : original.Primary.Settlement;
            var formerId = primarySelected ? person.Spouse.PersonId : person.Primary.PersonId;
            var excluded = FamilyExpenses(former, formerId).Where(row => row.Amount != 0m && row.Status != EligibilityStatus.Ineligible)
                .Select(row => row.Label).Distinct().ToArray();
            if (excluded.Length > 0)
                conditions.Add($"{person.Label}의 {string.Join('·', excluded)}는 납부자와 변경 후 신청자가 달라 해당 조합에서 제외했습니다.");
        }
        if (conditions.Count == 0) { conditions.Add("현재 기본공제 신청자를 유지합니다."); }
        conditions.Add("개별 카드·연금·주거비 등 본인 명의 납입분은 각자의 원래 자료로 계산했습니다.");
        return (original with { Primary = original.Primary with { Settlement = primary }, Spouse = original.Spouse with { Settlement = spouse } },
            conditions, null);
    }

    private static AnnualSettlementInput? ApplyPerson(AnnualSettlementInput? input, DependentDeductionInput person,
        bool selected, ChildCreditInput? child, IReadOnlyList<CardPurchaseInput> cards)
    {
        if (input?.IncomeDeductions?.Personal is not { Dependents: not null } personal || input.Credits is not { } credits)
            return input;
        var included = personal.Dependents.Where(row => row.PersonId != person.PersonId);
        var children = credits.Children?.Where(row => row.PersonId != person.PersonId);
        return input with
        {
            IncomeDeductions = input.IncomeDeductions with
            {
                Personal = personal with
                {
                    Dependents = [.. included, person with { ClaimedBySomeoneElse = !selected }],
                },
                CardPurchases = input.IncomeDeductions.CardPurchases is { } currentCards
                    ? [.. currentCards.Where(row => row.FamilyMemberId != person.PersonId), .. cards] : null,
            },
            Credits = credits with
            {
                Children = children is null ? null : selected && child is not null ? [.. children, child] : children.ToArray(),
                Medical = credits.Medical?.Select(row => !selected && HasBeneficiary(row.HouseholdBeneficiaryId,
                    row.BeneficiaryOrBirthId, person.PersonId) ? row with { Eligibility = EligibilityStatus.Ineligible } : row).ToArray(),
                Education = credits.Education?.Select(row => !selected && HasBeneficiary(row.HouseholdBeneficiaryId,
                    row.StudentId, person.PersonId) ? row with { Eligibility = EligibilityStatus.Ineligible } : row).ToArray(),
                Insurance = credits.Insurance?.Select(row => !selected && row.HouseholdBeneficiaryId == person.PersonId
                    ? row with { Eligibility = EligibilityStatus.Ineligible } : row).ToArray(),
            },
        };
    }

    private static CardPurchaseInput[] Cards(AnnualSettlementInput? input, Guid person) =>
        input?.IncomeDeductions?.CardPurchases?.Where(row => row.FamilyMemberId == person && row.Amount != 0m).ToArray() ?? [];

    private static bool HasRentOverlap(AnnualSettlementInput? input, IEnumerable<CardPurchaseInput> rows) =>
        input?.Credits?.Rent is { CardReceiptIds.Count: > 0 } rent
        && rows.Any(row => rent.CardReceiptIds.Any(receipt => Normalize(receipt) == Normalize(row.TransactionKey)));

    private static bool HasFamilyDonation(AnnualSettlementInput? input, Guid person) =>
        input?.Credits?.Donations?.Any(row => row.FamilyMemberPersonId == person && row.Principal != 0m
            && row.Eligibility != EligibilityStatus.Ineligible) == true;

    private static bool? InEmploymentPeriod(IReadOnlyList<EmploymentSettlementInput>? jobs, DateOnly date) =>
        jobs?.Any(job => job.StartedOn <= date && !(job.EndedOn < date)) == true ? true
        : jobs is null || jobs.Any(job => job.StartedOn is null) ? null : false;
}
