using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using static TaxPlanner.Core.Simulation.DeductionAllocationValidator;

namespace TaxPlanner.Core.Simulation;

public sealed class DeductionAllocationOptimizer(HouseholdTaxCalculator calculator, DeductionAllocationValidator validator,
    HouseholdSimulationService simulation)
{
    private const int MaximumCombinations = 512;

    public HouseholdComparisonResult Compare(HouseholdTaxInput input, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var rules = HouseholdRules.TryLoad(input.TaxYear);
        var firstPackage = input.Primary.Settlement?.RulePackage;
        var secondPackage = input.Spouse.Settlement?.RulePackage;
        if ((firstPackage ?? secondPackage) is { } package)
        {
            try
            {
                var resolved = new Rules.TaxRuleValidator().Validate(package);
                rules = resolved.Deductions is not null && resolved.Credits is not null
                    ? new HouseholdRules(resolved.Basic, resolved.Deductions, resolved.Credits) : null;
            }
            catch (Rules.TaxRuleValidationException) { rules = null; }
        }

        var current = calculator.Calculate(input, rules);
        var issues = ValidateCurrent(input, current, rules?.Deductions.Personal).Distinct().ToList();
        if (firstPackage is not null && secondPackage is not null && firstPackage.Version != secondPackage.Version)
            issues.Add(Issue("현재 배분", "공제 배분을 비교하려면 두 프로필의 세법 버전을 일치시켜 주세요."));
        current = current with { AllocationVerified = issues.Count == 0 };
        if (!current.IsComplete)
            issues.Add(Issue("현재 배분", "두 프로필의 급여·기납부세액·필수 공제 정보와 현재 신청자를 확인해 주세요."));
        if (input.TaxYear != 2026 || rules is null)
            issues.Add(Issue("배분 비교", "이 귀속연도는 가구 공제 배분 규칙과 세법 설정의 검증이 필요합니다."));
        if (issues.Count > 0) { return new(current, [], issues, false, 0); }

        var currentClaims = new HouseholdRole?[input.Dependents.Count];
        var choices = new HouseholdRole?[input.Dependents.Count][];
        for (var index = 0; index < input.Dependents.Count; index++)
        {
            var dependent = input.Dependents[index];
            var claim = CurrentClaim(current.Primary, dependent.Primary.PersonId) == EligibilityStatus.Eligible ? HouseholdRole.Primary
                : CurrentClaim(current.Spouse, dependent.Spouse.PersonId) == EligibilityStatus.Eligible ? HouseholdRole.Spouse : (HouseholdRole?)null;
            currentClaims[index] = claim;
            var options = new List<HouseholdRole?> { claim };
            AddChoice(HouseholdRole.Primary, input.Primary, current.Primary, dependent.Primary, dependent.PrimaryExcluded);
            AddChoice(HouseholdRole.Spouse, input.Spouse, current.Spouse, dependent.Spouse, dependent.SpouseExcluded);
            choices[index] = options.ToArray();

            void AddChoice(HouseholdRole role, HouseholdTaxpayer owner, HouseholdIndividualResult individual,
                DependentDeductionInput candidate, bool explicitlyExcluded)
            {
                if (role == claim) { return; }
                var status = explicitlyExcluded ? EligibilityStatus.Ineligible
                    : validator.CanClaim(input.TaxYear, owner, individual, candidate, rules!.Deductions.Personal);
                if (status == EligibilityStatus.Eligible) { options.Add(role); }
                else issues.Add(Issue($"{dependent.Label} → {owner.Label}", status == EligibilityStatus.Unknown
                    ? "생계·연령·소득 등 기본공제 요건을 확인해 주세요." : "이 프로필은 이 가족의 기본공제 요건을 충족하지 않습니다.", status));
            }
        }

        var results = new List<HouseholdAllocationResult>();
        var indexes = new int[choices.Length];
        var evaluated = 0;
        var hasNext = true;
        while (hasNext && evaluated < MaximumCombinations)
        {
            token.ThrowIfCancellationRequested();
            var changes = input.Dependents.Select((dependent, index) =>
                new HouseholdSimulationService.Change(dependent, currentClaims[index], choices[index][indexes[index]])).ToArray();
            var assignments = changes.Select(change => Assignment(change.Dependent, change.Proposed)).ToArray();
            var combination = assignments.Length == 0 ? "공통 부양가족 없음"
                : string.Join(", ", assignments.Select(row => $"{row.DependentLabel} → {row.ClaimantLabel}"));
            var scenario = simulation.Apply(input, changes);
            if (scenario.Pending is { } pending)
                issues.Add(Issue(combination, pending));
            else
            {
                var after = evaluated == 0 ? current : calculator.Calculate(scenario.Input, rules);
                if (HasDualHousingClaims(after))
                    issues.Add(Issue(combination, "양쪽의 주거 공제가 적용되어 세대·계약·납부 관계를 함께 확인해야 합니다."));
                else if (after.IsComplete && after.DecidedTax is decimal tax)
                    results.Add(new(assignments, after, scenario.Conditions, current.DecidedTax - tax, false));
                else issues.Add(Issue(combination, "공제 또는 세액을 확정할 수 없어 세금 비교에서 보류했습니다."));
            }
            evaluated++;
            hasNext = Advance(indexes, choices);
        }

        if (hasNext)
            issues.Add(Issue("탐색 범위", $"{MaximumCombinations}개 조합까지 확인했습니다. 전체 조합의 최저세액은 확정할 수 없습니다."));
        var minimum = results.Count == 0 ? null : results.Min(row => row.Taxes.DecidedTax);
        var ranked = results.OrderBy(row => row.Taxes.DecidedTax)
            .Select(row => row with { IsBest = !hasNext && row.Taxes.DecidedTax == minimum }).ToArray();
        return new(current, ranked, issues.Distinct().ToArray(), hasNext, evaluated);

        DeductionAssignment Assignment(HouseholdDependent dependent, HouseholdRole? role) => role switch
        {
            HouseholdRole.Primary => new(dependent.Id, dependent.Label, input.Primary.UserId, input.Primary.Label),
            HouseholdRole.Spouse => new(dependent.Id, dependent.Label, input.Spouse.UserId, input.Spouse.Label),
            _ => new(dependent.Id, dependent.Label, null, "신청 없음"),
        };
    }

    private static bool Advance(int[] indexes, HouseholdRole?[][] choices)
    {
        for (var index = indexes.Length - 1; index >= 0; index--)
        {
            if (++indexes[index] < choices[index].Length) { return true; }
            indexes[index] = 0;
        }
        return false;
    }
}
