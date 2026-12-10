using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.Services;

public sealed record AnalysisChartSeries(string Label, IReadOnlyList<decimal?> Values);
public sealed record AnalysisChart(string Title, string Description, IReadOnlyList<string> Labels,
    IReadOnlyList<AnalysisChartSeries> Series, bool Percent = false, bool Horizontal = false)
{
    public bool HasData => Series.Any(series => series.Values.Any(value => value.HasValue));
}

public sealed record InputProgress(int Complete, int Required, string Description)
{
    public decimal? Percent => Required > 0 ? 100m * Complete / Required : null;
    public string Caption => Required == 0 ? "—" : $"{Percent:0.#}% · {Complete}/{Required}";
}

public sealed record InputCheck(string Label, bool Complete)
{
    public string State => Complete ? "입력 완료" : "확인 필요";
}

public sealed record DeductionCard(string Label, decimal? Entered, decimal? Eligible, decimal? Applied, decimal? Limit,
    decimal? Remaining, string LimitLabel, string Status, string Opportunity)
{
    public string? SeparateLimits { get; init; }
    public string? SeparateRemaining { get; init; }
    public string EnteredText => WorkspaceViewModel.Money(Entered);
    public string EligibleText => WorkspaceViewModel.Money(Eligible);
    public string AppliedText => WorkspaceViewModel.Money(Applied);
    public string LimitText => SeparateLimits ?? WorkspaceViewModel.Money(Limit);
    public string RemainingText => SeparateRemaining ?? WorkspaceViewModel.Money(Remaining);
}

public sealed record DashboardAnalysis(ResultTotals Totals, InputProgress Payroll, InputProgress Required,
    IReadOnlyList<InputCheck> Checks, IReadOnlyList<DeductionCard> Cards, IReadOnlyList<AnalysisChart> PrimaryCharts,
    IReadOnlyList<AnalysisChart> DetailedCharts);

public static class DashboardAnalysisBuilder
{
    public static DashboardAnalysis Build(UserProfile user, TaxYearProfile taxYear, DataKind dataset, SettlementBasis basis,
        WorksheetDocument document, WorksheetDocument annualPayroll, IReadOnlyList<EmploymentRecord> jobs,
        IReadOnlyList<MonthlySalary> monthly, IReadOnlyList<AnnualIncomeSummary> annual, AnnualSettlementResult result)
    {
        var kind = PayrollSheet.SettlementPayrollKind(dataset, basis);
        var counts = jobs.SelectMany(job => PayrollSheet.SelectMonths(job, taxYear.TaxYear, kind, monthly)).ToArray();
        var recorded = counts.Where(row => row.InEmploymentPeriod).ToArray();
        var annualByJob = jobs.Select(job => SettlementProjection.GetAnnualPayroll(annualPayroll, jobs.Count, job, annual, kind)).ToArray();
        var payProgress = document.AnnualPayroll
            ? new InputProgress(annualByJob.Count(PayrollSheet.Complete), jobs.Count, "근무지별 연간 급여 입력 10개 항목")
            : new InputProgress(recorded.Count(row => PayrollSheet.Complete(row.Record?.Amounts)), recorded.Length,
                "근로기간에 해당하는 근무지별 월 급여 10개 항목");
        var totals = ResultTotals.From(result);
        var checks = BuildChecks(user, taxYear, document, jobs, payProgress, totals);
        var required = new InputProgress(checks.Count(check => check.Complete), checks.Count, "확인 목록 기준 · 공제 자격과 별도");
        var included = counts.Select(row => row.Record).OfType<MonthlySalary>().Where(row => PayrollSheet.HasValues(row.Amounts)).ToArray();
        var payrollTitle = document.AnnualPayroll
            ? "연간 합계 직접 입력에서 월별 자료를 추정하지 않습니다."
            : "입력된 과세 급여 합계 · 정보가 없는 구간은 비워 둡니다.";
        var withholdingTitle = document.AnnualPayroll
            ? "연간 합계 직접 입력에서 월별 자료를 추정하지 않습니다."
            : "월별 입력 국세와 지방세의 합계 · 종전근무지 영수증 결정세액은 정산 비교에 반영됩니다.";
        var actualLabel = kind == DataKind.Simulated ? "시뮬레이션" : "실제";
        var actualKind = kind == DataKind.Simulated ? DataKind.Simulated : DataKind.Actual;
        var monthlyLabels = Enumerable.Range(1, 12).Select(month => $"{month}월").ToArray();
        var options = result.Selected ?? result.Options.FirstOrDefault();
        var cards = BuildCards(document, result, options);
        var income = options?.Income;
        var inputs = income?.Items.GroupBy(item => item.Label).Select(group =>
            (group.Key, SumKnown(group.Select(item => item.DeductionAmount)))).ToArray() ?? [];
        var creditItems = result.Selected?.Items.Where(item => item.Code is not ("sme" or "otherReduction"))
            .GroupBy(item => WorkspaceViewModel.CreditLabel(item.Code)).Select(group =>
                (group.Key, SumKnown(group.Select(item => item.AppliedAmount)))).ToArray() ?? [];
        var capItems = BuildUsage(result.Selected?.Items ?? [], cards);
        var source = document.AnnualPayroll
            ? new[]
            {
                (actualLabel, kind == actualKind ? totals.Gross : null),
                ("예상", kind == DataKind.Estimated ? totals.Gross : null),
            }
            : new[]
            {
                (actualLabel, SumKnown(included.Where(row => row.DataKind == actualKind).Select(row => PayrollSheet.Gross(row.Amounts)))),
                ("예상", SumKnown(included.Where(row => row.DataKind == DataKind.Estimated).Select(row => PayrollSheet.Gross(row.Amounts)))),
            };
        var knownGross = SumKnown(source.Select(row => row.Item2));
        var share = source.Select(row => (row.Item1, knownGross > 0m ? row.Item2 / knownGross * 100m : null)).ToArray();
        var top = new[]
        {
            new AnalysisChart("월별 급여", payrollTitle, monthlyLabels, Monthly(PayrollSheet.Gross)),
            new AnalysisChart("월별 원천징수세액", withholdingTitle, monthlyLabels, Monthly(PayrollSheet.Withheld)),
            Bars("기납부세액과 결정세액", "국세와 지방세 합계", "세액", [("기납부세액", totals.Prepaid), ("결정세액", totals.Decided)]),
            Bars("실제·예상 급여 구성", "확인된 총급여 금액을 기준으로 계산한 비중", "비중", share, percent: true),
        };
        var details = new[]
        {
            Bars("소득공제 항목별 산정액", "항목별 소득공제액 · 종합한도 초과분 차감 전", "산정액", Rank(inputs), horizontal: true),
            Bars("세액공제 항목별 적용액", "선택된 정산 경로에서 실제로 공제한 세액", "적용액", Rank(creditItems), horizontal: true),
            Bars("공제한도 사용률", "한도와 산정액의 단위가 확인된 항목", "사용률", capItems, percent: true, horizontal: true),
            Bars("연말정산 계산 흐름", "총급여부터 정산 차액까지의 단계별 금액", "금액",
            [
                ("총급여", totals.Gross), ("근로소득", totals.EmploymentIncome), ("과세표준", totals.Base),
                ("산출세액", income?.Tax.CalculatedIncomeTax), ("결정세액", totals.Decided), ("환급·납부", totals.Balance),
            ]),
        };
        return new(totals, payProgress, required, checks, cards, top, details);

        IReadOnlyList<AnalysisChartSeries> Monthly(Func<SalaryAmounts, decimal?> amount)
        {
            if (document.AnnualPayroll) { return []; }
            var groups = included.ToLookup(row => (row.Month, row.DataKind));
            return
            [
                new(actualLabel, Enumerable.Range(1, 12).Select(month => SumKnown(groups[(month, actualKind)].Select(row => amount(row.Amounts)))).ToArray()),
                new("예상", Enumerable.Range(1, 12).Select(month => SumKnown(groups[(month, DataKind.Estimated)].Select(row => amount(row.Amounts)))).ToArray()),
            ];
        }
    }

    private static IReadOnlyList<InputCheck> BuildChecks(UserProfile user, TaxYearProfile year, WorksheetDocument document,
        IReadOnlyList<EmploymentRecord> jobs, InputProgress pay, ResultTotals totals)
    {
        var self = document.List("taxpayer").FirstOrDefault();
        var pension = document.List("pension").FirstOrDefault();
        return
        [
            new("본인 생년월일과 혼인 정보", user.BirthDate.HasValue && user.IsMarried.HasValue
                && (user.IsMarried == false || user.MarriageRegisteredOn.HasValue)),
            new("거주자 및 근무 형태", year.IsResident.HasValue && year.EmploymentType != EmploymentType.Unknown),
            new("근무지·입사일·구분", jobs.Count > 0 && jobs.All(job => job.HiredOn.HasValue && job.Role != EmploymentRole.Unknown)),
            new("본인·부양가족 공제 정보", self?.Flag("familyReviewed") == true
                && self.Flag("disabled").HasValue && self.Flag("woman").HasValue),
            new("급여 및 보험료", pay.Required > 0 && pay.Complete == pay.Required),
            new("국세·지방세 기납부액", totals.Prepaid.HasValue),
            new("카드와 기타 소득공제 확인", document.Reviewed.Contains("card") && document.Reviewed.Contains("otherIncome")),
            new("청약 및 주택차입 금액", document.List("housing").FirstOrDefault()?.Money("savings").HasValue == true
                && document.List("rental").FirstOrDefault()?.Money("amount").HasValue == true
                && document.List("mortgage").FirstOrDefault()?.Money("amount").HasValue == true),
            new("국민연금 외 공적연금", document.List("publicPension").FirstOrDefault()?.Money("amount").HasValue == true),
            new("연금저축·IRP·ISA 금액", pension?.Money("savings").HasValue == true
                && pension.Money("irp").HasValue && pension.Money("isa").HasValue),
            new("보험료·의료비·교육비 목록 확인", document.Reviewed.Contains("insurance")
                && document.Reviewed.Contains("medical") && document.Reviewed.Contains("education")),
            new("월세 입력과 기부금 목록 확인", document.List("rent").FirstOrDefault()?.Money("amount").HasValue == true
                && document.Reviewed.Contains("donations")),
            new("중소기업·기타 감면 목록 확인", document.Reviewed.Contains("sme") && document.Reviewed.Contains("otherReduction")),
        ];
    }

    private static IReadOnlyList<DeductionCard> BuildCards(WorksheetDocument doc, AnnualSettlementResult result, SettlementOption? candidate)
    {
        var selected = result.Selected;
        var income = candidate?.Income;
        var standard = selected?.Choice == SettlementDeductionChoice.Standard;
        var pension = doc.List("pension").FirstOrDefault();
        return
        [
            CardIncome(),
            Credit("연금저축", pension?.Money("savings"), ["pensionSavings"], "납입액 한도 · IRP와 합산", true),
            Credit("IRP", pension?.Money("irp"), ["pensionRetirement"], "납입액 한도 · 연금저축 적용 후", true),
            InsuranceCredit(),
            Credit("의료비", Listed("medical"), ["medical", "medicalUncapped", "medicalPremature", "medicalInfertility"],
                "최저 지출·유형별 한도 적용", false, true),
            Credit("월세", doc.List("rent").FirstOrDefault()?.Money("amount"), ["rent"], "적격 월세액 한도 · 배우자 합산", true, true),
            Income("주택청약", income?.Items.FirstOrDefault(item => item.Code == "housingSavings"),
                doc.List("housing").FirstOrDefault()?.Money("savings"), "공제액 한도 · 임차차입금과 합산",
                income?.Items.FirstOrDefault(item => item.Code == "housingSavings")?.MaximumDeduction),
            Credit("기부금", Listed("donations"), (selected?.Items ?? candidate?.Items ?? [])
                .Where(item => item.Code.StartsWith("donation", StringComparison.Ordinal)).Select(item => item.Code).Distinct().ToArray(),
                "기부 유형·소득·이월 요건별 한도", false),
        ];

        DeductionCard CardIncome()
        {
            var card = selected?.Income?.Card;
            var line = Income("카드 소득공제", income?.Card.Result, Listed("card"), "기본·특별사용처 추가 공제액 한도", null);
            if (card is null || (card.BasicDeductionLimit is null && card.AdditionalDeductionLimit is null)) { return line; }
            var baseUsed = card.Result.DeductionAmount - card.AdditionalDeduction;
            return line with
            {
                SeparateLimits = SplitLimits("기본", card.BasicDeductionLimit, "추가", card.AdditionalDeductionLimit),
                SeparateRemaining = SplitLimits("기본", Remaining(card.BasicDeductionLimit, baseUsed),
                    "추가", Remaining(card.AdditionalDeductionLimit, card.AdditionalDeduction)),
            };
        }

        DeductionCard InsuranceCredit()
        {
            var line = Credit("보험료", Listed("insurance"), ["insurance", "insuranceDisability"], "일반·장애인전용 납입액 한도", false, true);
            var ordinary = selected?.Items.FirstOrDefault(item => item.Code == "insurance");
            var disability = selected?.Items.FirstOrDefault(item => item.Code == "insuranceDisability");
            if (ordinary?.Limit is null && disability?.Limit is null) { return line; }
            return line with
            {
                SeparateLimits = SplitLimits("일반", ordinary?.Limit, "전용", disability?.Limit),
                SeparateRemaining = SplitLimits("일반", Remaining(ordinary?.Limit, ordinary?.EligibleAmount),
                    "전용", Remaining(disability?.Limit, disability?.EligibleAmount)),
            };
        }

        DeductionCard Income(string label, IncomeDeductionResult? item, decimal? entered, string limitLabel, decimal? limit)
        {
            var applied = selected is not null ? item?.DeductionAmount : null;
            var remaining = item?.Eligibility == EligibilityStatus.Eligible && selected is not null ? Remaining(limit, applied) : null;
            return new(label, entered, item?.EligibleAmount, applied, selected is not null ? limit : null, remaining, limitLabel,
                Status(item?.Eligibility, applied, entered), Opportunity(item?.Eligibility, remaining, false));
        }

        DeductionCard Credit(string label, decimal? entered, IReadOnlyList<string> codes, string limitLabel, bool singleLimit,
            bool special = false)
        {
            var items = (selected?.Items ?? candidate?.Items ?? []).Where(item => codes.Contains(item.Code)).ToArray();
            var eligible = items.Any(item => item.Eligibility == EligibilityStatus.Unknown) ? null : SumKnown(items.Select(item => item.EligibleAmount));
            var applied = selected is null ? null : SumKnown(items.Select(item => item.AppliedAmount));
            var limit = singleLimit && selected is not null && items.Length == 1 ? items[0].Limit : null;
            var status = items.Length == 0 ? (EligibilityStatus?)null : items.Any(item => item.Eligibility == EligibilityStatus.Unknown)
                ? EligibilityStatus.Unknown : items.Any(item => item.Eligibility == EligibilityStatus.Eligible)
                    ? EligibilityStatus.Eligible : EligibilityStatus.Ineligible;
            var remaining = status == EligibilityStatus.Eligible ? Remaining(limit, eligible) : null;
            if (special && standard)
            {
                return new(label, entered, null, 0m, null, null, limitLabel, "표준세액공제 선택", "개별공제 비교 필요");
            }

            return new(label, entered, eligible, applied, limit, remaining, limitLabel, Status(status, applied, entered),
                Opportunity(status, remaining, label == "월세"));
        }

        string Status(EligibilityStatus? eligibility, decimal? applied, decimal? entered) =>
            selected is null ? "적용 경로 확인 대기" : applied > 0m ? "적용" : eligibility switch
            {
                EligibilityStatus.Ineligible => "공제 제외",
                EligibilityStatus.Eligible when applied == 0m => "적용액 0원",
                _ => entered == 0m ? "입력 0원" : "확인 필요",
            };
        string Opportunity(EligibilityStatus? eligibility, decimal? remaining, bool simple) =>
            selected is null ? "확인 대기" : result.IncomeTax == 0m ? "현재 결정소득세 0원"
            : eligibility != EligibilityStatus.Eligible ? "자격 확인 필요" : remaining == 0m ? "현재 한도 사용 완료"
            : remaining > 0m && simple ? "추가 적격액 반영 가능성 있음" : "추가 입력 시 비교 필요";
        decimal? Listed(string key) => doc.List(key).Count == 0
            ? doc.Reviewed.Contains(key) ? 0m : null : SumKnown(doc.List(key).Select(item => item.Money("amount")));
    }

    private static IReadOnlyList<(string Label, decimal? Amount)> BuildUsage(IReadOnlyList<TaxCreditResult> applied,
        IReadOnlyList<DeductionCard> cards)
    {
        var limitCodes = new Dictionary<string, string>
        {
            ["pensionSavings"] = "연금저축", ["pensionRetirement"] = "IRP",
            ["insurance"] = "보장성보험", ["insuranceDisability"] = "장애인전용 보험", ["rent"] = "월세",
        };
        var usage = applied.Where(item => limitCodes.ContainsKey(item.Code) && item.Eligibility == EligibilityStatus.Eligible
            && item.Limit > 0m && item.EligibleAmount is >= 0m && item.EligibleAmount <= item.Limit)
            .Select(item => (limitCodes[item.Code], item.EligibleAmount / item.Limit * 100m)).ToList();
        var housing = cards.Single(card => card.Label == "주택청약");
        if (housing.Limit > 0m && housing.Applied is >= 0m && housing.Applied <= housing.Limit)
        {
            usage.Add(("주택청약", housing.Applied / housing.Limit * 100m));
        }

        return usage;
    }

    private static decimal? Remaining(decimal? limit, decimal? used) => limit is >= 0m && used is >= 0m && used <= limit ? limit - used : null;
    private static string SplitLimits(string first, decimal? firstValue, string second, decimal? secondValue) =>
        $"{first} {WorkspaceViewModel.Money(firstValue)}{Environment.NewLine}{second} {WorkspaceViewModel.Money(secondValue)}";

    private static decimal? SumKnown(IEnumerable<decimal?> values)
    {
        decimal? sum = null;
        try
        {
            foreach (var value in values)
            {
                if (value.HasValue) { sum = sum.GetValueOrDefault() + value.Value; }
            }
        }
        catch (OverflowException) { return null; }
        return sum;
    }

    private static IReadOnlyList<(string, decimal?)> Rank(IEnumerable<(string Label, decimal? Amount)> items) =>
        items.Where(item => item.Amount > 0m).OrderByDescending(item => item.Amount).ThenBy(item => item.Label).ToArray();

    private static AnalysisChart Bars(string title, string description, string series, IReadOnlyList<(string Label, decimal? Amount)> points,
        bool percent = false, bool horizontal = false) => new(title, description, points.Select(point => point.Label).ToArray(),
        [new(series, points.Select(point => point.Amount).ToArray())], percent, horizontal);
}
