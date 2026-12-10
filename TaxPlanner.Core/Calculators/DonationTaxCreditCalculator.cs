using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using static TaxPlanner.Core.Calculators.SettlementCredit;

namespace TaxPlanner.Core.Calculators;

public sealed record DonationCreditCalculation(IReadOnlyList<TaxCreditResult> Items, IReadOnlyList<DonationCarryforward> Carryforwards);

public sealed class DonationTaxCreditCalculator
{
    public DonationCreditCalculation Calculate(int year, decimal income, decimal availableTax,
        IReadOnlyList<DonationCreditInput>? entries, bool claimSpecialCredits, TaxCreditPolicy rule)
    {
        if (rule.Status != TaxRuleStatus.Verified || entries is null || income < 0m || availableTax < 0m
            || !UniqueReceiptIds(entries.Select(entry => entry.RecordId))
            || entries.Any(entry => !Enum.IsDefined(entry.Kind) || entry.OriginYear < 1900 || entry.OriginYear > year
                || (entry.OriginYear != year && !CanCarry(entry.Kind))
                || (entry.Eligibility != EligibilityStatus.Ineligible && entry.Principal is not >= 0m)))
        {
            return Pending("중복 없는 기부금 증빙, 귀속연도, 유형, 적격 금액과 검증된 설정을 확인해 주세요.");
        }

        var years = (int)rule["carryYears"];
        var items = new List<TaxCreditResult>();
        var carry = new List<DonationCarryforward>();
        var candidates = new List<DonationCreditInput>();
        foreach (var entry in entries)
        {
            if (entry.Eligibility == EligibilityStatus.Ineligible || entry.OriginYear + years < year)
            {
                items.Add(Excluded(Code(entry.Kind), "기부금이 공제 대상이 아니거나 이월 적용기간이 지났습니다."));
                continue;
            }

            if (!claimSpecialCredits && CanCarry(entry.Kind))
            {
                if (entry.OriginYear < year && entry is { Principal: > 0m, Eligibility: EligibilityStatus.Eligible })
                {
                    AddCarry(entry, entry.Principal.Value);
                }

                items.Add(Excluded(Code(entry.Kind), "표준세액공제 경로에서는 이 기부금의 공제를 선택하지 않았습니다."));
                continue;
            }

            if (entry.Principal == 0m)
            {
                continue;
            }

            if (entry.Eligibility != EligibilityStatus.Eligible)
            {
                return Pending("본인·가족별 기부금의 공제 자격 및 이월 미사용 잔액을 확인해 주세요.");
            }

            candidates.Add(entry);
        }

        // 별지 제45호서식: 정치자금, 고향사랑, 특례, 우리사주, 일반(종교단체 외, 종교단체).
        var ordered = candidates.OrderBy(entry => entry.Kind).ThenBy(entry => entry.OriginYear)
            .ThenBy(entry => entry.RecordId, StringComparer.Ordinal).ToArray();
        var deductions = new List<(DonationCreditInput Entry, decimal Allowed, decimal Limit, IReadOnlyList<Segment> Segments)>();
        var political = 0m;
        var hometown = 0m;
        var special = 0m;
        var stock = 0m;
        var general = 0m;
        var secular = 0m;
        var ordinary = 0m;
        var hasReligion = ordered.Any(entry => entry.Kind == DonationCreditKind.Religious);
        var hometownDisaster = ordered.Any(entry => entry.Kind == DonationCreditKind.HometownDisaster);
        var hometownRegular = ordered.Any(entry => entry.Kind == DonationCreditKind.Hometown);
        if (hometownDisaster && hometownRegular
            && ordered.Where(entry => entry.Kind is DonationCreditKind.Hometown or DonationCreditKind.HometownDisaster)
                .Sum(entry => entry.Principal!.Value) > rule["hometownMidCut"])
        {
            return Pending("일반·특별재난지역 고향사랑기부가 혼합된 누진구간 배분의 공식 사례가 필요합니다.");
        }

        foreach (var entry in ordered)
        {
            var netAfterSpecial = Math.Max(0m, income - political - hometown - special);
            var generalIncome = Math.Max(0m, netAfterSpecial - stock);
            var limit = entry.Kind switch
            {
                DonationCreditKind.Political => income - political,
                DonationCreditKind.Hometown or DonationCreditKind.HometownDisaster => rule["hometownLimit"] - hometown,
                DonationCreditKind.Special => netAfterSpecial,
                DonationCreditKind.EmployeeStock => netAfterSpecial * rule["stockRate"] - stock,
                DonationCreditKind.General => generalIncome * rule["secularRate"] - general,
                _ => (hasReligion ? generalIncome * rule["religiousRate"]
                    + Math.Min(generalIncome * (rule["secularRate"] - rule["religiousRate"]), secular)
                    : generalIncome * rule["secularRate"]) - general,
            };
            limit = Math.Max(0m, decimal.Truncate(limit));
            var amount = Math.Min(entry.Principal!.Value, limit);
            var covid = entry.OriginYear >= rule["specialCovidStart"] && entry.OriginYear <= rule["specialCovidEnd"];
            var firstRate = rule["firstExactNumerator"] / rule["firstExactDenominator"];
            IReadOnlyList<Segment> segments = entry.Kind switch
            {
                DonationCreditKind.Political => Split(political, amount,
                    (rule["politicalCut"], firstRate), (rule["politicalUpper"], rule["politicalRate"]), (null, rule["politicalHighRate"])),
                DonationCreditKind.Hometown or DonationCreditKind.HometownDisaster => Split(hometown, amount,
                    (rule["hometownLowCut"], firstRate), (rule["hometownMidCut"], rule["hometownMidRate"]),
                    (null, entry.Kind == DonationCreditKind.HometownDisaster ? rule["disasterRate"] : rule["hometownRate"])),
                _ => Split(ordinary, amount, (rule["firstCut"], covid ? rule["covidLowRate"] : rule["lowRate"]),
                    (null, covid ? rule["covidHighRate"] : rule["highRate"])),
            };
            switch (entry.Kind)
            {
                case DonationCreditKind.Political: political += amount; break;
                case DonationCreditKind.Hometown:
                case DonationCreditKind.HometownDisaster: hometown += amount; break;
                case DonationCreditKind.Special: special += amount; ordinary += amount; break;
                case DonationCreditKind.EmployeeStock: stock += amount; ordinary += amount; break;
                case DonationCreditKind.General: general += amount; secular += amount; ordinary += amount; break;
                case DonationCreditKind.Religious: general += amount; ordinary += amount; break;
            }

            deductions.Add((entry, amount, limit, segments));
        }

        var ordinaryDeductions = deductions.Where(item => item.Entry.Kind >= DonationCreditKind.Special && item.Allowed > 0m).ToArray();
        if (ordinary > rule["firstCut"] && ordinaryDeductions.Select(item =>
            item.Entry.OriginYear >= rule["specialCovidStart"] && item.Entry.OriginYear <= rule["specialCovidEnd"]).Distinct().Count() > 1)
        {
            return Pending("서로 다른 기부연도의 공제율이 섞인 1천만원 초과 누진 구간에 공식 서식 대조가 필요합니다.");
        }

        if (ordinary > rule["secondCut"] && ordinaryDeductions.Any(item => item.Entry.OriginYear == rule["enhancedYear"]))
        {
            return Pending("2024년 고액기부 특례의 2026년 이월 적용을 공식 계산 사례로 확인해야 합니다.");
        }

        // 세액의 소진은 소득세법 제60조에 따라 이월되지 않는 항목부터 처리한다.
        var politicalExact = 0m;
        var hometownExact = 0m;
        foreach (var (entry, allowed, limit, segments) in deductions.OrderBy(item => CanCarry(item.Entry.Kind)))
        {
            var computed = segments.Sum(segment => segment.Principal * segment.Rate);
            if (entry.Kind == DonationCreditKind.Political)
            {
                computed = WholeWonIncrement(ref politicalExact, computed, rule);
            }
            else if (entry.Kind is DonationCreditKind.Hometown or DonationCreditKind.HometownDisaster)
            {
                computed = WholeWonIncrement(ref hometownExact, computed, rule);
            }

            var applied = Math.Min(availableTax, computed);
            availableTax -= applied;
            var principalUsed = allowed;
            if (applied < computed)
            {
                principalUsed = UsedPrincipal(segments, applied);
            }

            items.Add(Known(Code(entry.Kind), computed,
                $"기부연도 {entry.OriginYear}년, 유형별 소득 한도와 누진세율을 적용했습니다.", allowed, limit: limit)
                with
                {
                    AppliedAmount = applied,
                    RateLines = Array.AsReadOnly(segments.Select(segment =>
                        new CalculationRateLine(segment.Principal, segment.Rate, segment.Principal * segment.Rate)).ToArray()),
                });
            if (CanCarry(entry.Kind))
            {
                AddCarry(entry, entry.Principal!.Value - principalUsed);
            }
        }

        return new(items.AsReadOnly(), carry.AsReadOnly());

        void AddCarry(DonationCreditInput entry, decimal remaining)
        {
            if (remaining > 0m && entry.OriginYear + years > year)
            {
                carry.Add(new(entry.RecordId, entry.Kind, entry.OriginYear, remaining, entry.OriginYear + years));
            }
        }
    }

    private static DonationCreditCalculation Pending(string reason) => new([Unknown("donation", reason)], []);

    private static decimal WholeWonIncrement(ref decimal total, decimal amount, TaxCreditPolicy rule)
    {
        // 하나의 법정 항목 내에서 여러 영수증을 합산한 뒤 원 단위로 처리한다.
        var before = Treat(total, rule);
        total += amount;
        return Treat(total, rule) - before;
    }

    private static string Code(DonationCreditKind kind) => kind switch
    {
        DonationCreditKind.Political => "donationPolitical",
        DonationCreditKind.Hometown => "donationHometown",
        DonationCreditKind.HometownDisaster => "donationHometownDisaster",
        DonationCreditKind.EmployeeStock => "donationEmployeeStock",
        DonationCreditKind.Special => "donationSpecial",
        DonationCreditKind.General => "donationGeneral",
        DonationCreditKind.Religious => "donationReligious",
        _ => "donation",
    };

    private static bool CanCarry(DonationCreditKind kind) =>
        kind is DonationCreditKind.Special or DonationCreditKind.General or DonationCreditKind.Religious;

    private static IReadOnlyList<Segment> Split(decimal prior, decimal principal, params (decimal? Upper, decimal Rate)[] brackets)
    {
        var segments = new List<Segment>(brackets.Length);
        foreach (var (upper, rate) in brackets)
        {
            var size = upper.HasValue ? Math.Min(principal, Math.Max(0m, upper.Value - prior)) : principal;
            if (size > 0m)
            {
                segments.Add(new(size, rate));
                prior += size;
                principal -= size;
            }
        }

        return segments;
    }

    private static decimal UsedPrincipal(IEnumerable<Segment> segments, decimal appliedCredit)
    {
        var used = 0m;
        foreach (var segment in segments)
        {
            var credit = segment.Principal * segment.Rate;
            if (appliedCredit < credit)
            {
                return used + Math.Min(segment.Principal, decimal.Ceiling(appliedCredit / segment.Rate));
            }

            used += segment.Principal;
            appliedCredit -= credit;
        }

        return used;
    }

    private sealed record Segment(decimal Principal, decimal Rate);
}
