using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Calculators.SettlementCredit;

namespace TaxPlanner.Core.Calculators;

public sealed class InsuranceTaxCreditCalculator
{
    public IReadOnlyList<TaxCreditResult> Calculate(int year, IReadOnlyList<InsuranceCreditInput>? entries,
        IReadOnlyList<EmploymentSettlementInput>? employments, TaxCreditPolicy rule)
    {
        const string code = "insurance";
        if (rule.Status != TaxRuleStatus.Verified || entries is null || !UniqueReceiptIds(entries.Select(item => item.ReceiptId)))
        {
            return [Unknown(code, "검증된 규칙과 중복 없는 보험료 증빙을 확인해 주세요.")];
        }

        var ordinary = 0m;
        var disability = 0m;
        foreach (var entry in entries)
        {
            var inPeriod = InEmployment(entry.PaidOn, year, employments, entry.IsConfirmedEmploymentPeriodTotal);
            if (entry.Eligibility == EligibilityStatus.Ineligible || inPeriod == false || entry.Paid == 0m)
            {
                continue;
            }

            if (entry.Eligibility != EligibilityStatus.Eligible || inPeriod is null || entry.Paid is not >= 0m)
            {
                return [Unknown(code, "보험료 적격 여부, 근로 기간 내 납부일과 본인 부담액을 확인해 주세요.")];
            }

            if (entry.IsDisabilityOnly)
            {
                disability += entry.Paid.Value;
            }
            else
            {
                ordinary += entry.Paid.Value;
            }
        }

        return
        [
            AtRate(code, ordinary, rule["ordinaryRate"], rule["ordinaryLimit"], "근로 기간의 일반 보장성보험료 한도를 적용했습니다."),
            AtRate("insuranceDisability", disability, rule["disabilityRate"], rule["disabilityLimit"], "장애인전용 보장성보험료 한도를 적용했습니다."),
        ];
    }
}

public sealed class MedicalTaxCreditCalculator
{
    public IReadOnlyList<TaxCreditResult> Calculate(int year, decimal gross, IReadOnlyList<MedicalCreditInput>? entries,
        IReadOnlyList<EmploymentSettlementInput>? employments, TaxCreditPolicy rule)
    {
        const string code = "medical";
        if (rule.Status != TaxRuleStatus.Verified || entries is null || gross < 0m
            || !UniqueReceiptIds(entries.Select(item => item.ReceiptId)))
        {
            return [Unknown(code, "검증된 규칙, 총급여 및 중복 없는 의료비 증빙을 확인해 주세요.")];
        }

        var amounts = new Dictionary<MedicalCreditKind, decimal>();
        var capped = new Dictionary<(MedicalCreditKind Kind, string Id), decimal>();
        foreach (var entry in entries)
        {
            var inPeriod = InEmployment(entry.PaidOn, year, employments, entry.IsConfirmedEmploymentPeriodTotal);
            if (entry.Eligibility == EligibilityStatus.Ineligible || inPeriod == false || entry.Paid == 0m)
            {
                continue;
            }

            if (entry.Eligibility != EligibilityStatus.Eligible || inPeriod is null || entry.Paid is not >= 0m
                || entry.Reimbursed is not >= 0m || !Enum.IsDefined(entry.Kind))
            {
                return [Unknown(code, "근로 기간 내 적격 의료비, 실손보험금과 기타 보전금액을 확인해 주세요.")];
            }

            var net = Math.Max(0m, entry.Paid.Value - entry.Reimbursed.Value);
            var kind = entry.Kind;
            if (kind is MedicalCreditKind.Glasses or MedicalCreditKind.PostnatalCenter)
            {
                if (string.IsNullOrWhiteSpace(entry.BeneficiaryOrBirthId) || entry.HasUncappedBeneficiary is null)
                {
                    return [Unknown(code, "안경·산후조리원 한도용 인물·출산 ID와 일반·무한도 대상 구분을 확인해 주세요.")];
                }

                var key = (kind, entry.BeneficiaryOrBirthId);
                var limit = kind == MedicalCreditKind.Glasses ? rule["glassesLimit"] : rule["postnatalLimit"];
                var prior = capped.GetValueOrDefault(key);
                net = Math.Min(net, Math.Max(0m, limit - prior));
                capped[key] = prior + net;
                kind = entry.HasUncappedBeneficiary.Value ? MedicalCreditKind.Uncapped : MedicalCreditKind.Ordinary;
            }

            amounts[kind] = amounts.GetValueOrDefault(kind) + net;
        }

        var floor = gross * rule["floorRate"];
        var results = new List<TaxCreditResult>();
        AddBucket(MedicalCreditKind.Ordinary, code, rule["ordinaryRate"], rule["ordinaryLimit"]);
        AddBucket(MedicalCreditKind.Uncapped, "medicalUncapped", rule["ordinaryRate"], null);
        AddBucket(MedicalCreditKind.PrematureOrCongenital, "medicalPremature", rule["prematureRate"], null);
        AddBucket(MedicalCreditKind.Infertility, "medicalInfertility", rule["infertilityRate"], null);
        return results.AsReadOnly();

        void AddBucket(MedicalCreditKind kind, string itemCode, decimal rate, decimal? limit)
        {
            var paid = amounts.GetValueOrDefault(kind);
            var offset = Math.Min(paid, floor);
            floor -= offset;
            results.Add(AtRate(itemCode, paid - offset, rate, limit,
                $"보전액 제외 후의 지출 {paid:N0}원에서 최저 의료비 중 {offset:N0}원을 차감했습니다."));
        }
    }
}

public sealed class EducationTaxCreditCalculator
{
    public IReadOnlyList<TaxCreditResult> Calculate(int year, IReadOnlyList<EducationCreditInput>? entries,
        IReadOnlyList<EmploymentSettlementInput>? employments, TaxCreditPolicy rule)
    {
        const string code = "education";
        if (rule.Status != TaxRuleStatus.Verified || entries is null || !UniqueReceiptIds(entries.Select(item => item.ReceiptId)))
        {
            return [Unknown(code, "검증된 규칙과 중복 없는 교육비 증빙을 확인해 주세요.")];
        }

        var tuition = new Dictionary<(string Student, EducationCreditKind Kind), decimal>();
        foreach (var entry in entries)
        {
            var inPeriod = InEmployment(entry.PaidOn, year, employments, entry.IsConfirmedEmploymentPeriodTotal);
            if (entry.Eligibility == EligibilityStatus.Ineligible || inPeriod == false || entry.NetPaid == 0m)
            {
                continue;
            }

            if (entry.Eligibility != EligibilityStatus.Eligible || inPeriod is null || entry.NetPaid is not >= 0m
                || string.IsNullOrWhiteSpace(entry.StudentId) || !Enum.IsDefined(entry.Kind))
            {
                return [Unknown(code, "근로 기간 내 적격 교육비의 학생, 종류 및 장학금 등을 뺀 실납부액을 확인해 주세요.")];
            }

            var kind = entry.Kind;
            if (kind == EducationCreditKind.PrimaryArtsOrSports)
            {
                var meetsAge = entry.StudentBirthDate is DateOnly birth && birth <= new DateOnly(year, 12, 31)
                    && year - birth.Year < rule["artsAgeExclusive"];
                var meetsGrade = entry.GradeAtYearEnd is > 0 && entry.GradeAtYearEnd <= rule["artsMaxGrade"];
                if (!meetsAge && !meetsGrade)
                {
                    if (entry.StudentBirthDate is null || entry.GradeAtYearEnd is null)
                    {
                        return [Unknown(code, "초등 예체능 교육비의 연말 나이 또는 학년을 확인해 주세요.")];
                    }

                    continue;
                }

                kind = EducationCreditKind.PreschoolOrSchool;
            }

            var key = (entry.StudentId, kind);
            tuition[key] = tuition.GetValueOrDefault(key) + entry.NetPaid.Value;
        }

        var basis = 0m;
        foreach (var student in tuition.GroupBy(item => item.Key.Student))
        {
            var values = student.ToDictionary(item => item.Key.Kind, item => item.Value);
            var school = values.GetValueOrDefault(EducationCreditKind.PreschoolOrSchool);
            var university = values.GetValueOrDefault(EducationCreditKind.University);
            if (school > 0m && university > 0m)
            {
                return [Unknown(code, "한 학생의 같은 해 고교·대학 교육비에 적용할 합산한도를 확인해 주세요.")];
            }

            basis += Math.Min(school, rule["schoolLimit"]) + Math.Min(university, rule["universityLimit"])
                + values.GetValueOrDefault(EducationCreditKind.Self)
                + values.GetValueOrDefault(EducationCreditKind.DisabilityRehabilitation);
        }

        return [AtRate(code, basis, rule["rate"], null, "본인·장애인 특수교육비 및 학생별 학교급 한도를 적용했습니다.")];
    }
}

public sealed class RentTaxCreditCalculator
{
    public TaxCreditResult Calculate(decimal gross, decimal income, RentCreditInput? input, TaxCreditPolicy rule)
    {
        const string code = "rent";
        if (rule.Status != TaxRuleStatus.Verified)
        {
            return Unknown(code, "검증된 월세액 세액공제 규칙이 필요합니다.");
        }

        if (gross > rule["grossLimit"] || income > rule["incomeLimit"] || input?.EligiblePaid == 0m
            || input?.Evidence == EligibilityStatus.Ineligible || input?.HouseholdRentsWithoutOwningAtYearEnd == false
            || input?.IsHeadOrQualifiedMember == false || input?.TenantAndRegisteredAddressMatch == false
            || input?.MeetsHomeSizeOrValue == false)
        {
            return Excluded(code, "월세액이 없거나 총급여·소득·무주택·계약·주소·주택 요건을 충족하지 않습니다.");
        }

        if (input?.EligiblePaid is not >= 0m || input.Evidence != EligibilityStatus.Eligible
            || input.HouseholdRentsWithoutOwningAtYearEnd is null || input.IsHeadOrQualifiedMember is null
            || input.TenantAndRegisteredAddressMatch is null || input.MeetsHomeSizeOrValue is null
            || input.IncludedInCardDeduction is null || input.UsesSeparateResidenceSpouseRule is null
            || input.UsesSeparateResidenceSpouseRule.Value && input.RelatedSpouseLimitUsed is null
            || input.RelatedSpouseLimitUsed < 0m || input.RelatedSpouseLimitUsed > rule["limit"])
        {
            return Unknown(code, "월세 안분액, 무주택·세대·계약·주소·주택 자격과 배우자 한도 사용액을 확인해 주세요.");
        }

        if (input.IncludedInCardDeduction == true)
        {
            return Unknown(code, "같은 월세 현금영수증을 카드 소득공제에서 제외한 뒤 다시 계산해 주세요.");
        }

        var rate = gross <= rule["lowGross"] && income <= rule["lowIncome"] ? rule["highRate"] : rule["lowRate"];
        var limit = rule["limit"] - input.RelatedSpouseLimitUsed.GetValueOrDefault();
        return AtRate(code, input.EligiblePaid.Value, rate, limit, "적격 임차일수 안분액에 소득별 세율과 세대 합산 한도를 적용했습니다.");
    }
}

public sealed class StandardTaxCreditCalculator
{
    public TaxCreditResult Calculate(TaxCreditPolicy rule) => rule.Status == TaxRuleStatus.Verified
        ? Known("standard", rule["amount"], "특별소득공제·특별세액공제·월세액 세액공제를 신청하지 않는 경로입니다.", limit: rule["amount"])
        : Unknown("standard", "검증된 표준세액공제 규칙이 필요합니다.");
}
