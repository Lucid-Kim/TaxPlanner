using TaxPlanner.App.Services;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.ViewModels;

public sealed partial class WorkspaceViewModel
{
    private async Task PutEntryAsync(string key, EntryData? data, Guid id)
    {
        switch (key)
        {
            case "person" when data is not null:
                var profile = new UserProfile
                {
                    Id = user!.Id, DisplayName = data.Text("name")!, BirthDate = data.Date("birth"),
                    IsMarried = data.Flag("married"), MarriageRegisteredOn = data.Date("marriageDate"),
                };
                await repository.SaveUserAsync(profile);
                user = profile;
                Users = await repository.ListUsersAsync();
                RequestedUser = Users.FirstOrDefault(item => item.Id == profile.Id);
                OnPropertyChanged(nameof(ScopeCaption));
                break;
            case "year" when data is not null:
                var updated = new TaxYearProfile
                {
                    UserId = Scope.UserId, TaxYear = Scope.TaxYear, IsResident = data.Flag("resident"),
                    IsHeadOfHousehold = data.Flag("head"), IsWithoutHomeOwnership = data.Flag("noHome"),
                    EmploymentType = data.Choice<EmploymentType>("employmentType") ?? EmploymentType.Unknown,
                    TaxRuleVersion = year!.TaxRuleVersion, FilingStatus = data.Choice<TaxFilingStatus>("filing") ?? TaxFilingStatus.NotStarted,
                };
                await repository.SaveYearAsync(Scope, updated);
                year = updated;
                KnownYears = await repository.ListYearsAsync(Scope.UserId);
                break;
            case "family":
                var existing = Family.FirstOrDefault(item => item.Id == id);
                await PutNativeAsync(id, data is null ? null : new FamilyMember
                {
                    Id = id, UserId = Scope.UserId, TaxYear = Scope.TaxYear,
                    PersonId = data.Reference("personId") ?? existing?.PersonId ?? id,
                    HouseholdId = data.Reference("householdId") ?? existing?.HouseholdId,
                    DisplayName = data.Text("name")!, BirthDate = data.Date("birth"),
                    Relationship = data.Choice<FamilyRelationship>("relationship") ?? FamilyRelationship.Unknown,
                    IncomeAmount = data.Money("income"), GrossSalaryIfOnlyEmploymentIncome = data.Money("gross"),
                    HasDisability = data.Flag("disabled"), IsClaimedByAnotherFamilyMember = data.Flag("claimed"),
                    Eligibility = data.Choice<EligibilityStatus>("eligible") ?? EligibilityStatus.Unknown,
                });
                Family = await repository.ListAsync<FamilyMember>(Scope);
                break;
            case "work":
                await PutNativeAsync(id, data is null ? null : new EmploymentRecord
                {
                    Id = id, UserId = Scope.UserId, TaxYear = Scope.TaxYear, CompanyName = data.Text("name")!,
                    HiredOn = data.Date("start"), LeftOn = data.Date("end"),
                    Role = data.Choice<EmploymentRole>("role") ?? EmploymentRole.Unknown,
                });
                Jobs = await repository.ListAsync<EmploymentRecord>(Scope);
                break;
            default:
                var next = CopyDocument();
                var rows = next.List(key).ToList();
                int at = rows.FindIndex(row => row.Id == id);
                if (data is null)
                {
                    if (at >= 0) { rows.RemoveAt(at); }
                }
                else
                {
                    var uniqueKey = key switch
                    {
                        "familyFacts" => "family", "priorTax" or "sme" => "job", "otherIncome" => "code",
                        "otherReduction" => "kind", _ => "receipt",
                    };
                    if (data.Text(uniqueKey) is { } candidate && rows.Any(row => row.Id != id &&
                        string.Equals(row.Text(uniqueKey), candidate, StringComparison.OrdinalIgnoreCase)))
                    {
                        FirstInvalidField = Fields.FirstOrDefault(field => field.Field.Key == uniqueKey);
                        if (FirstInvalidField is { } field) { field.Error = "동일한 항목이 이미 있습니다."; }
                        throw new TaxDataException("이 항목은 이미 등록되어 있습니다. 기존 내역을 수정해 주세요.");
                    }

                    if (at >= 0) { rows[at] = data; }
                    else if (ActiveSection is { Single: true } section && section.Key == key && rows.Count > 0)
                    {
                        throw new TaxDataException("이 항목을 다시 열어 기존 값을 확인해 주세요.");
                    }
                    else { rows.Add(data); }
                }

                next.Sections[key] = rows;
                await StoreDocumentAsync(next);
                break;
        }
    }

    private async Task PutNativeAsync<T>(Guid id, T? record) where T : class, IAnnualRecord
    {
        if (record is null)
        {
            await repository.DeleteAsync<T>(Scope, id);
        }
        else if (!await repository.UpdateAsync(Scope, record))
        {
            await repository.AddAsync(Scope, record);
        }
    }

    private async Task CheckReferencesAsync(string key, Guid id)
    {
        var field = key == "family" ? "family" : "job";
        var references = new List<WorksheetDocument> { worksheet };
        foreach (var option in Kinds.Where(option => option.Kind != kind))
        {
            references.Add((await store.LoadAsync(Scope, option.Kind)).Document);
        }

        if (references.Any(doc => doc.Sections.Values.SelectMany(rows => rows).Any(row => row.Reference(field) == id)
            || key == "work" && doc.AnnualByJob.ContainsKey(id)))
        {
            throw new TaxDataException("연결된 공제 자료가 있습니다. 해당 자료의 가족 또는 근무지 연결을 먼저 해제해 주세요.");
        }
    }

    private WorksheetDocument CopyDocument() => new()
    {
        AnnualPayroll = worksheet.AnnualPayroll,
        AnnualPerJob = worksheet.AnnualPerJob,
        AnnualByJob = new Dictionary<Guid, SalaryAmounts>(worksheet.AnnualByJob),
        Sections = new Dictionary<string, List<EntryData>>(worksheet.Sections, StringComparer.Ordinal),
        Reviewed = new HashSet<string>(worksheet.Reviewed, StringComparer.Ordinal),
    };

    private async Task SetReviewAsync(string key, bool state)
    {
        var next = CopyDocument();
        if (state) { next.Reviewed.Add(key); }
        else { next.Reviewed.Remove(key); }
        await StoreDocumentAsync(next);
    }

    private async Task StoreDocumentAsync(WorksheetDocument next)
    {
        var saved = await store.SaveAsync(Scope, kind, worksheetRecord, next);
        worksheet = next;
        worksheetRecord = saved;
    }

    private async Task RecalculateAsync()
    {
        if (!HasScope) { return; }
        var request = ++analysisRequest;
        var scope = Scope;
        var person = user!;
        var taxYear = year!;
        var dataset = kind;
        var basis = AnalysisBasis;
        TaxPlanner.Core.Rules.TaxRulePackage? package = null;
        string? ruleIssue = null;
        if (versionManager is not null)
        {
            try
            {
                package = await versionManager.ResolveAsync(taxYear);
                if (package is null) { ruleIssue = "이 귀속연도에 배포된 검증 세법이 없습니다."; }
            }
            catch (Exception error) when (error is TaxPlanner.Core.Rules.TaxRuleValidationException or System.IO.IOException or UnauthorizedAccessException)
            { ruleIssue = "선택된 세법 버전과 파일의 유효성을 확인해 주세요."; }
        }
        var document = worksheet;
        var family = Family;
        var jobs = Jobs;
        var monthly = repository.ListAsync<MonthlySalary>(scope);
        var annual = repository.ListAsync<AnnualIncomeSummary>(scope);
        var payrollKind = PayrollSheet.SettlementPayrollKind(dataset, basis);
        var annualInput = document.AnnualPayroll && payrollKind != dataset
            ? store.LoadAsync(scope, payrollKind)
            : Task.FromResult(new OpenWorksheet(null, document));
        await Task.WhenAll(monthly, annual, annualInput);
        var analysis = await Task.Run(() =>
        {
            var annualDocument = annualInput.Result.Document;
            var (result, input) = projection.Evaluate(person, taxYear, dataset, document, family, jobs, monthly.Result, annual.Result,
                basis, annualDocument, package, ruleIssue);
            var report = DashboardAnalysisBuilder.Build(person, taxYear, dataset, basis, document, annualDocument,
                jobs, monthly.Result, annual.Result, result);
            return (result, report, input);
        });
        if (request != analysisRequest || Scope != scope) { return; }
        CurrentCalculationInput = analysis.input;
        Result = analysis.result;
        Dashboard = analysis.report;
        CalculationSteps = CalculationDetail.From(Result);
        var candidate = Result.Selected ?? Result.Options.FirstOrDefault();
        RuleVersions = $"기본 {candidate?.Income?.Tax.AppliedTaxRuleVersion ?? "—"}   ·   소득공제 {candidate?.Income?.AppliedDeductionRuleVersion ?? "—"}   ·   세액공제 {Result.CreditRuleVersion ?? "—"}";
        ResultBasisNotice = Result.Selected is null
            ? "공제 적용 경로 확인 중 · 표시된 중간 금액은 개별공제 후보입니다."
            : $"적용 경로 · {(Result.Selected.Choice == SettlementDeductionChoice.Standard ? "표준세액공제" : "개별공제")}";
        BalanceCaption = Result.Balance.Kind switch
        {
            SettlementBalanceKind.Refund => "예상 환급",
            SettlementBalanceKind.AdditionalPayment => "예상 추가 납부",
            SettlementBalanceKind.Even => "환급·추가 납부 없음",
            _ => "계산에 필요한 입력이 남았습니다",
        };
        BalanceValue = Money(Result.Balance.Total is decimal total ? Math.Abs(total) : null);
        var partial = Result.Selected ?? Result.Options.FirstOrDefault();
        var baseTax = partial?.Income?.Tax;
        ResultValues =
        [
            new("총급여", Money(baseTax?.GrossSalary), "비과세 급여를 제외한 근로소득입니다."),
            new("근로소득공제", Money(baseTax?.EmploymentIncomeDeduction), ""),
            new("근로소득금액", Money(baseTax?.EmploymentIncomeAmount), ""),
            new("소득공제 적용액", Money(partial?.Income?.DeductionAppliedToTaxBase), ""),
            new("과세표준", Money(baseTax?.TaxBase), ""),
            new("산출세액", Money(baseTax?.CalculatedIncomeTax), ""),
            new("세액감면", Money(Result.TaxReduction), ""),
            new("세액공제", Money(Result.TaxCredits), ""),
            new("결정소득세", Money(Result.IncomeTax), ""),
            new("결정지방소득세", Money(Result.LocalIncomeTax), ""),
            new("기납부 소득세", Money(Result.Balance.PrepaidIncomeTax), ""),
            new("기납부 지방소득세", Money(Result.Balance.PrepaidLocalIncomeTax), ""),
            new("소득세 정산 차액", Money(Result.Balance.IncomeTaxBalance), "양수는 환급, 음수는 추가 납부입니다."),
            new("지방소득세 정산 차액", Money(Result.Balance.LocalIncomeTaxBalance), "양수는 환급, 음수는 추가 납부입니다."),
        ];
        var reasons = Result.Options.Select(option => new ResultLine(
            option.Choice == SettlementDeductionChoice.Itemized ? "개별공제 결정세액" : "표준세액공제 결정세액",
            Money(option.IncomeTax + option.LocalIncomeTax), "국세와 지방소득세의 합계입니다."));
        var income = partial?.Income?.Items.Select(item => new ResultLine(item.Label, Money(item.DeductionAmount),
            item.Rate is decimal rate ? $"{item.Reason} 적용률 {rate:0.##%}" : item.Reason)) ?? [];
        var credit = partial?.Items.Select(item => new ResultLine(CreditLabel(item.Code), Money(item.AppliedAmount), item.Reason)) ?? [];
        var carry = partial?.DonationCarryforwards.Select(item => new ResultLine($"{item.OriginYear}년 기부금 이월",
            Money(item.RemainingPrincipal), $"{item.LastClaimYear}년 귀속까지 공제할 수 있는 원금입니다.")) ?? [];
        ResultReasons = reasons.Concat(income).Concat(credit).Concat(carry).ToArray();
        Warnings = Result.Warnings.Concat(partial?.Income?.Items.Where(item => item.Eligibility == EligibilityStatus.Unknown)
            .Select(item => $"{item.Label} · {item.Reason}") ?? []).Distinct().ToArray();
        UpdateComparison();
        NotifyAnalysis();
        var simulationBasis = analysis.input is { } simulationInput
            ? new SimulationBaseline(simulationInput, $"{AnalysisBasisLabel} · {Kinds.Single(option => option.Kind == dataset).Label} 공제 자료",
                SimulationBaseline.Versions(Result), family.Select(member =>
                {
                    var facts = document.List("familyFacts");
                    var personInput = SettlementProjection.BuildDependent(member, facts);
                    var fact = facts.FirstOrDefault(item => item.Reference("family") == member.Id);
                    var child = fact?.Flag("birthClaim") == true ? new ChildCreditInput(member.PersonId, true)
                    {
                        BirthOrAdoptionOn = fact.Date("eventDate"), BirthOrAdoptionOrder = fact.Number("order"),
                    } : null;
                    return new SimulationPerson(member.DisplayName, personInput, child);
                }).ToArray(), jobs.Select(job => new SimulationJob(job.Id, job.CompanyName)).ToArray())
            : null;
        await Simulation.SetContextAsync(scope, simulationBasis);
    }

    internal static string Money(decimal? amount) => amount is decimal value ? $"{FieldEditor.Format(value)}원" : "—";

    internal static string CreditLabel(string code) => code switch
    {
        "sme" => "중소기업 취업 감면", "otherReduction" => "기타 세액감면", "employment" => "근로소득세액공제",
        "child" => "자녀", "birthAdoption" => "출산·입양", "marriage" => "혼인", "pension" => "연금계좌",
        "pensionSavings" => "연금저축", "pensionRetirement" => "IRP·퇴직연금", "pensionIsa" => "ISA 이전",
        "insurance" => "보장성보험", "insuranceDisability" => "장애인전용 보험", "medical" => "일반 의료비",
        "medicalUncapped" => "한도 없는 의료비", "medicalPremature" => "미숙아·선천성이상아 의료비",
        "medicalInfertility" => "난임시술비", "education" => "교육비", "rent" => "월세", "standard" => "표준세액공제",
        "donationPolitical" => "정치자금기부금", "donationHometown" or "donationHometownDisaster" => "고향사랑기부금",
        "donationEmployeeStock" => "우리사주조합기부금", "donationSpecial" => "특례기부금",
        "donationGeneral" => "일반기부금(종교 외)", "donationReligious" => "일반기부금(종교)",
        "donation" => "기부금", _ => "정산",
    };
}
