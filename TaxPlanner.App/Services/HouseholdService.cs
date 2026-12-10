using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Simulation;

namespace TaxPlanner.App.Services;

public sealed class HouseholdService(IHouseholdRepository household, ITaxDataRepository data, WorksheetStore store,
    SettlementProjection projection, DeductionAllocationOptimizer optimizer, TaxRuleVersionManager? versions = null)
{
    public Task<HouseholdRegistration?> GetAsync(TaxYearScope scope, CancellationToken token) => household.GetAsync(scope, token);

    public Task SaveAsync(TaxYearScope scope, Guid spouseId, string name, bool ownNoIncome, bool otherNoIncome, CancellationToken token) =>
        household.SaveAsync(scope, spouseId, name, ownNoIncome, otherNoIncome, token);

    public Task UnlinkAsync(TaxYearScope scope, CancellationToken token) => household.UnlinkAsync(scope, token);

    public Task SaveDependentAsync(TaxYearScope scope, Guid ownId, Guid otherId, bool confirmed, CancellationToken token) =>
        household.SaveDependentAsync(scope, ownId, otherId, confirmed, token);

    public Task RemoveDependentAsync(TaxYearScope scope, Guid linkId, CancellationToken token) => household.RemoveDependentAsync(scope, linkId, token);

    public async Task<HouseholdComparisonResult> CompareAsync(TaxYearScope scope, DataKind kind, SettlementBasis basis, CancellationToken token)
    {
        var saved = await GetAsync(scope, token) ?? throw new TaxDataException("가구를 먼저 저장해 주세요.");
        var firstTask = ReadAsync(saved.Primary, kind, basis, token);
        var secondTask = ReadAsync(saved.Spouse, kind, basis, token);
        await Task.WhenAll(firstTask, secondTask);
        var first = await firstTask;
        var second = await secondTask;
        return await Task.Run(() =>
        {
            var issues = new List<string>();
            if (!first.IsMarried || !second.IsMarried)
                issues.Add("두 프로필의 해당 귀속연도 법률혼 배우자 여부를 확인해 주세요.");

            var linked = saved.Dependents.Select(link =>
            {
                var primary = first.Family.Single(item => item.Id == link.PrimaryFamilyId);
                var spouse = second.Family.Single(item => item.Id == link.SpouseFamilyId);
                var primaryFacts = SettlementProjection.BuildDependent(primary, first.Facts);
                var spouseFacts = SettlementProjection.BuildDependent(spouse, second.Facts);
                return new HouseholdDependent(link.Id, primary.DisplayName, primaryFacts, spouseFacts, link.NoExternalClaimConfirmed,
                    BirthCredit(primary, first.Facts), BirthCredit(spouse, second.Facts))
                {
                    PrimaryExcluded = primary.Eligibility == EligibilityStatus.Ineligible,
                    SpouseExcluded = spouse.Eligibility == EligibilityStatus.Ineligible,
                };
            }).ToArray();

            if ((from mine in first.Family
                 from theirs in second.Family
                 where mine.Relationship != FamilyRelationship.Spouse && theirs.Relationship != FamilyRelationship.Spouse
                    && (mine.PersonId == theirs.PersonId || mine.BirthDate == theirs.BirthDate && mine.BirthDate.HasValue
                        && mine.NormalizedDisplayName == theirs.NormalizedDisplayName)
                 select (mine, theirs)).Any(pair => !saved.Dependents.Any(link => link.PrimaryFamilyId == pair.mine.Id
                    && link.SpouseFamilyId == pair.theirs.Id)))
                issues.Add("두 프로필에 동일 인물로 보이는 가족이 있습니다. 공통 부양가족으로 연결한 뒤 비교해 주세요.");

            return optimizer.Compare(new(scope.TaxYear, kind, first.Taxpayer, second.Taxpayer, linked, issues), token);
        }, token);
    }

    private async Task<ReadTaxpayer> ReadAsync(HouseholdMember member, DataKind kind, SettlementBasis basis, CancellationToken token)
    {
        var scope = new TaxYearScope(member.UserId, member.TaxYear);
        var ownerTask = data.GetUserAsync(member.UserId, token);
        var yearTask = data.GetYearAsync(scope, token);
        var familyTask = data.ListAsync<FamilyMember>(scope, token);
        var jobsTask = data.ListAsync<EmploymentRecord>(scope, token);
        var monthlyTask = data.ListAsync<MonthlySalary>(scope, token);
        var annualTask = data.ListAsync<AnnualIncomeSummary>(scope, token);
        var worksheetTask = store.LoadAsync(scope, kind);
        await Task.WhenAll(ownerTask, yearTask, familyTask, jobsTask, monthlyTask, annualTask, worksheetTask);
        var user = await ownerTask ?? throw new TaxDataException("가구에 연결된 프로필을 찾을 수 없습니다.");
        var year = await yearTask ?? throw new TaxDataException("가구에 연결된 귀속연도를 찾을 수 없습니다.");
        var family = await familyTask;
        var jobs = await jobsTask;
        var monthly = await monthlyTask;
        var annual = await annualTask;
        var worksheet = (await worksheetTask).Document;
        var payrollKind = PayrollSheet.SettlementPayrollKind(kind, basis);
        var otherPayroll = payrollKind == kind || !worksheet.AnnualPayroll && !member.ConfirmedNoIncome
            ? worksheet : (await store.LoadAsync(scope, payrollKind)).Document;
        var actual = member.ConfirmedNoIncome && kind != DataKind.Actual && payrollKind != DataKind.Actual
            ? (await store.LoadAsync(scope, DataKind.Actual)).Document : payrollKind == DataKind.Actual ? otherPayroll : worksheet;
        TaxRulePackage? package = null;
        string? ruleIssue = null;
        if (!member.ConfirmedNoIncome && versions is not null)
        {
            try
            {
                package = await versions.ResolveAsync(year, token);
                if (package is null) { ruleIssue = "이 귀속연도에 배포된 검증 세법이 없습니다."; }
            }
            catch (Exception error) when (error is TaxRuleValidationException or System.IO.IOException or UnauthorizedAccessException)
            { ruleIssue = "선택된 세법 버전의 유효성을 확인해 주세요."; }
        }

        return await Task.Run(() =>
        {
            var married = worksheet.List("taxpayer").FirstOrDefault()?.Flag("spouse")
                ?? (user.MarriageRegisteredOn is DateOnly date ? date.Year <= scope.TaxYear && user.IsMarried != false : user.IsMarried);
            var taxpayer = new HouseholdTaxpayer(user.Id, user.DisplayName, null);
            if (member.ConfirmedNoIncome)
            {
                var kinds = new[] { kind, payrollKind, DataKind.Actual };
                var hasPay = monthly.Any(row => kinds.Contains(row.DataKind) && HasAmount(row.Amounts))
                    || annual.Any(row => kinds.Contains(row.DataKind) && HasAmount(row.Amounts))
                    || new[] { worksheet, otherPayroll, actual }.Distinct().Any(document => document.AnnualByJob.Values.Any(HasAmount)
                        || document.List("priorTax").Any(row => row.Money("national").GetValueOrDefault() != 0m
                            || row.Money("local").GetValueOrDefault() != 0m));
                taxpayer = hasPay ? taxpayer with { InputIssue = "무소득 확인과 저장된 급여·기납부세액이 일치하지 않습니다." }
                    : taxpayer with { ConfirmedNoIncome = true };
            }
            else if (jobs.Count == 0 || year.EmploymentType == EmploymentType.Daily
                || SettlementProjection.HasDanglingReferences(worksheet, family, jobs))
            {
                taxpayer = taxpayer with { InputIssue = "일반 근로소득 자료와 가족·근무지 연결을 확인해 주세요." };
            }
            else if (ruleIssue is not null)
            {
                taxpayer = taxpayer with { InputIssue = ruleIssue };
            }
            else
            {
                taxpayer = taxpayer with { Settlement = projection.BuildInput(user, year, kind, worksheet, family,
                    jobs, monthly, annual, basis, otherPayroll) with { RulePackage = package } };
            }
            return new ReadTaxpayer(taxpayer, family, worksheet.List("familyFacts"), married == true);
        }, token);
    }

    private static bool HasAmount(SalaryAmounts data) => PayrollSheet.Columns.Any(column => column.Get(data).GetValueOrDefault() != 0m);

    private static ChildCreditInput? BirthCredit(FamilyMember member, IReadOnlyList<EntryData> facts) =>
        facts.FirstOrDefault(row => row.Reference("family") == member.Id && row.Flag("birthClaim") == true) is { } fact
            ? new(member.PersonId, true) { BirthOrAdoptionOn = fact.Date("eventDate"), BirthOrAdoptionOrder = fact.Number("order") } : null;

    private sealed record ReadTaxpayer(HouseholdTaxpayer Taxpayer, IReadOnlyList<FamilyMember> Family,
        IReadOnlyList<EntryData> Facts, bool IsMarried);
}
