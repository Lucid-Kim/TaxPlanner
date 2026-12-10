using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Calculators.DeductionResultFactory;

namespace TaxPlanner.Core.Calculators;

public sealed class PersonalDeductionCalculator
{
    private const string Aggregate = IncomeDeductionInput.VerifiedUncappedCode;

    public IReadOnlyList<IncomeDeductionResult> Calculate(int taxYear, decimal? employmentIncome,
        PersonalDeductionInput? input, PersonalDeductionRules? rules)
    {
        if (rules is null || input is null)
        {
            return [Unknown("personal", "인적공제", Aggregate, null,
                "귀속연도의 인적공제 규칙과 납세자 자료가 필요합니다.", "인적공제 규칙 또는 기본정보")];
        }

        var start = new DateOnly(taxYear, 1, 1);
        var end = new DateOnly(taxYear, 12, 31);
        var items = new List<IncomeDeductionResult>();
        var basicSelf = FromDecision("basicSelf", "본인 기본공제", Aggregate,
            Check((employmentIncome > 0m ? true : employmentIncome is null ? null : false, "종합소득 발생")),
            null, null, rules.BasicAmount, rules.BasicAmount);
        items.Add(basicSelf);
        if (input.ClaimsOnlyBasicSelf && input.Dependents is { Count: 0 })
        {
            if (employmentIncome is decimal ownIncome)
            {
                ApplyGroupLimit(items, [0], Math.Max(0m, ownIncome), "소득세법 제51조제4항의 종합소득금액 한도를 반영했습니다.");
            }
            return items.AsReadOnly();
        }
        AddAgeAndDisability(items, basicSelf, input.TaxpayerBirthDate, end, input.TaxpayerHasStatutoryDisability, rules);

        var claims = new List<(DeductionRelationship Relationship, EligibilityStatus Status)>();
        if (input.Dependents is null)
        {
            items.Add(Unknown("basicFamily", "배우자·부양가족 기본공제", Aggregate, null,
                "공제 신청 가족을 확인해 주세요.", "가족 명단"));
        }
        else
        {
            var candidateGroups = input.Dependents.GroupBy(person => person.PersonId);
            var multiSpouse = input.Dependents.Where(person => person.Relationship == DeductionRelationship.Spouse)
                .Select(person => person.PersonId).Distinct().Skip(1).Any();

            foreach (var group in candidateGroups)
            {
                var person = group.First();
                var label = person.Relationship == DeductionRelationship.Spouse ? "배우자 기본공제" : "부양가족 기본공제";
                var at = AssessmentDate(person, end);
                var duplicatesConflict = group.Distinct().Skip(1).Any();
                var decision = group.Key == Guid.Empty || duplicatesConflict || (multiSpouse && person.Relationship == DeductionRelationship.Spouse)
                    ? (Eligible: (bool?)null, Reason: "가족 식별 또는 중복 신청 정보를 확인해 주세요.", Missing: new[] { "가족별 유일한 인물 ID와 신청자" })
                    : AssessBasic(person, input.HasLegalSpouse, start, at, rules);

                var basic = FromDecision("basicFamily", label, Aggregate, decision, null, null,
                    rules.BasicAmount, rules.BasicAmount) with { PersonId = group.Key };
                claims.Add((person.Relationship, basic.Eligibility));
                items.Add(basic);
                AddAgeAndDisability(items, basic, person.BirthDate, at, person.HasStatutoryDisability, rules);
            }
        }

        var hasDependent = AnyClaim(claims.Where(claim => claim.Relationship != DeductionRelationship.Spouse),
            input.Dependents is not null);
        var hasChild = AnyClaim(claims.Where(claim =>
            claim.Relationship is DeductionRelationship.Descendant or DeductionRelationship.AdoptedChild),
            input.Dependents is not null);
        var singleParent = Check((!input.HasLegalSpouse, "배우자 없음"), (hasChild, "기본공제대상 직계비속 또는 입양자"));
        items.Add(FromDecision("singleParent", "한부모 추가공제", Aggregate, singleParent,
            null, null, rules.SingleParentAmount, rules.SingleParentAmount));

        var maritalRequirement = Or(input.HasLegalSpouse, And(input.IsHeadOfHousehold, hasDependent));
        var woman = Check((input.IsWoman, "여성 거주자"), (employmentIncome <= rules.WomenIncomeLimit
            ? true : employmentIncome is null ? null : false, "종합소득금액 기준"), (maritalRequirement, "배우자 또는 부양가족이 있는 세대주"));
        items.Add(singleParent.Eligible is true
            ? Excluded("women", "부녀자 추가공제", Aggregate, null, "한부모공제를 우선 적용합니다.")
            : FromDecision("women", "부녀자 추가공제", Aggregate, woman.Eligible is true && singleParent.Eligible is null
                    ? Check((null, "한부모 공제 여부")) : woman,
                null, null, rules.WomenAmount, rules.WomenAmount));
        if (employmentIncome is decimal income)
        {
            var priority = Enumerable.Range(0, items.Count)
                .OrderBy(index => items[index].Code is "basicSelf" or "basicFamily" ? 0 : 1);
            ApplyGroupLimit(items, priority, Math.Max(0m, income), "소득세법 제51조제4항의 종합소득금액 한도를 반영했습니다.");
        }

        return items.AsReadOnly();
    }

    public int? CountCardLimitDependents(int taxYear, IReadOnlyList<DependentDeductionInput>? dependents,
        PersonalDeductionRules? rules)
    {
        if (dependents is null || rules is null)
        {
            return null;
        }

        var start = new DateOnly(taxYear, 1, 1);
        var end = new DateOnly(taxYear, 12, 31);
        var count = 0;
        var unknown = false;
        foreach (var group in dependents.GroupBy(person => person.PersonId))
        {
            var person = group.First();
            if (group.Distinct().Skip(1).Any())
            {
                unknown = true;
                continue;
            }

            if (person.Relationship is not (DeductionRelationship.Descendant or DeductionRelationship.AdoptedChild or DeductionRelationship.FosterChild))
            {
                unknown |= person.Relationship == DeductionRelationship.Unknown;
                continue;
            }

            var qualified = Check((person.PersonId == Guid.Empty ? null : true, "인물 ID"),
                (person.DiedOn is null || person.DiedOn >= start, "귀속연도 부양가족"),
                (IncomeEligible(person, rules), "부양가족 소득"),
                (ChildAgeEligible(person, start, AssessmentDate(person, end), rules), "부양가족 나이"),
                (!person.ClaimedBySomeoneElse, "다른 거주자의 기본공제 적용 여부"),
                (SpecialRelationship(person), "동거 입양자·위탁아동 자격"));
            count += qualified.Eligible is true ? 1 : 0;
            unknown |= qualified.Eligible is null;
        }

        return count >= 2 || !unknown ? count : null;
    }

    internal static bool? IncomeEligible(DependentDeductionInput person, PersonalDeductionRules rules)
    {
        if (person.AnnualIncomeAmount is decimal income && income <= rules.IncomeLimit)
        {
            return true;
        }

        bool? salaryCondition = person.GrossEmploymentIncome is decimal gross
            ? gross >= 0m && gross <= rules.SalaryOnlyLimit : null;
        return Or(person.AnnualIncomeAmount is null ? null : false, And(person.HasOnlyEmploymentIncome, salaryCondition));
    }

    private static (bool? Eligible, string Reason, string[] Missing) AssessBasic(DependentDeductionInput person,
        bool? hasLegalSpouse, DateOnly start, DateOnly at, PersonalDeductionRules rules)
    {
        bool? age = person.Relationship switch
        {
            DeductionRelationship.Ascendant => Or(person.HasStatutoryDisability, IsAtLeast(person.BirthDate, at, rules.ParentMinAge)),
            DeductionRelationship.Descendant or DeductionRelationship.AdoptedChild => ChildAgeEligible(person, start, at, rules),
            DeductionRelationship.Sibling => Or(ChildAgeEligible(person, start, at, rules), IsAtLeast(person.BirthDate, at, rules.ParentMinAge)),
            _ => true,
        };
        bool? relationship = person.Relationship switch
        {
            DeductionRelationship.Unknown => null,
            DeductionRelationship.Other => false,
            DeductionRelationship.Spouse => hasLegalSpouse is true || (person.DiedOn.HasValue && person.DiedOn.Value.Year == start.Year)
                ? true : hasLegalSpouse,
            _ => true,
        };
        var support = person.Relationship is DeductionRelationship.Spouse or DeductionRelationship.Descendant
            ? true : person.MeetsSupportRequirement;
        return Check((relationship, "법정 가족관계"), (person.DiedOn is null || person.DiedOn >= start, "귀속연도 부양가족"),
            (support, "생계를 같이 하는 요건"),
            (SpecialRelationship(person), "특수 가족관계 요건"), (age, "연령 또는 장애인 요건"),
            (IncomeEligible(person, rules), "연간소득 또는 근로소득만 있는 경우 총급여"),
            (!person.ClaimedBySomeoneElse, "다른 거주자의 기본공제 중복 여부"));
    }

    private static bool? SpecialRelationship(DependentDeductionInput person) =>
        person.Relationship is DeductionRelationship.AdoptedChild or DeductionRelationship.FosterChild
            or DeductionRelationship.BasicLivelihoodRecipient or DeductionRelationship.DisabledDescendantSpouse
            ? person.MeetsSpecialRelationshipRequirement : true;

    private static bool? ChildAgeEligible(DependentDeductionInput person, DateOnly start, DateOnly at, PersonalDeductionRules rules) =>
        Or(person.HasStatutoryDisability, person.BirthDate is { } birth
            ? birth <= at && birth.Year >= start.Year - rules.ChildMaxAge : null);

    private static DateOnly AssessmentDate(DependentDeductionInput person, DateOnly yearEnd) =>
        person.DiedOn is { } died && died <= yearEnd && died > DateOnly.MinValue ? died.AddDays(-1) : yearEnd;

    private static void AddAgeAndDisability(List<IncomeDeductionResult> items, IncomeDeductionResult basic,
        DateOnly? birth, DateOnly at, bool? isDisabled, PersonalDeductionRules rules)
    {
        var baseEligible = basic.Eligibility switch
        {
            EligibilityStatus.Eligible => (bool?)true,
            EligibilityStatus.Ineligible => false,
            _ => null,
        };
        items.Add(FromDecision("senior", "경로우대 추가공제", Aggregate,
            Check((baseEligible, "기본공제 대상"), (IsAtLeast(birth, at, rules.SeniorMinAge), "생년월일과 경로우대 나이")),
            null, null, rules.SeniorAmount, rules.SeniorAmount) with { PersonId = basic.PersonId });
        items.Add(FromDecision("disability", "장애인 추가공제", Aggregate,
            Check((baseEligible, "기본공제 대상"), (isDisabled, "법정 장애인 증빙")),
            null, null, rules.DisabilityAmount, rules.DisabilityAmount) with { PersonId = basic.PersonId });
    }

    internal static bool? IsAtLeast(DateOnly? birth, DateOnly at, int age) =>
        birth is DateOnly birthDate ? at.Year > age && birthDate <= at.AddYears(-age) : null;

    private static bool? AnyClaim(IEnumerable<(DeductionRelationship Relationship, EligibilityStatus Status)> claims, bool known)
    {
        var statuses = claims.Select(claim => claim.Status).ToArray();
        return statuses.Contains(EligibilityStatus.Eligible) ? true
            : !known || statuses.Contains(EligibilityStatus.Unknown) ? null : false;
    }

    private static bool? And(bool? left, bool? right) => left & right;
    private static bool? Or(bool? left, bool? right) => left | right;
}
