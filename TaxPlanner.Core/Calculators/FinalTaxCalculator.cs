using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Validators;
using static TaxPlanner.Core.Calculators.SettlementCredit;

namespace TaxPlanner.Core.Calculators;

public sealed class FinalTaxCalculator
{
    private readonly IncomeDeductionService incomeService = new();
    private readonly RefundCalculator refundCalculator = new();

    public AnnualSettlementResult Calculate(AnnualSettlementInput input)
    {
        try
        {
            if (input.RulePackage is { } package)
                return CalculatePackage(input, new TaxRuleValidator().Validate(package));
            return Calculate(input, new TaxRuleProvider().LoadBundled(input.TaxYear),
                new IncomeDeductionRuleProvider().LoadBundled(input.TaxYear),
                new TaxCreditRuleProvider().LoadBundled(input.TaxYear));
        }
        catch (TaxRuleValidationException)
        {
            return Failure(input, TaxCalculationStatus.Incomplete, "귀속연도 세법 설정이 손상되었거나 유효하지 않습니다.");
        }
        catch (IOException)
        {
            return Failure(input, TaxCalculationStatus.Incomplete, "이 귀속연도의 계산에 필요한 세법 설정을 읽을 수 없습니다.");
        }
        catch (UnauthorizedAccessException)
        {
            return Failure(input, TaxCalculationStatus.Incomplete, "귀속연도의 세법 설정을 읽을 권한이 없습니다.");
        }
        catch (OverflowException)
        {
            return AmountOverflow(input);
        }
    }

    private AnnualSettlementResult CalculatePackage(AnnualSettlementInput input, ValidatedTaxRules rules)
    {
        if (rules.Release.TaxYear != input.TaxYear || !Enum.IsDefined(input.Choice) || !Enum.IsDefined(input.DataKind) || HasInvalidValues(input))
            return Failure(input, TaxCalculationStatus.Invalid, "귀속연도, 근무지 또는 계산 입력 형식을 확인해 주세요.");
        if (rules.Release.Status is TaxRuleStatus.Draft or TaxRuleStatus.Unsupported)
            return Failure(input, TaxCalculationStatus.Incomplete, "이 규칙 버전은 계산에 적용할 수 없습니다.");
        if (rules.Release.Status == TaxRuleStatus.Verified && rules.Deductions is { } deductions && rules.Credits is { } credits)
            return Calculate(input, rules.Basic, deductions, credits);

        const string warning = "이 귀속연도의 소득공제·세액공제 전체가 검증되기 전에는 결정세액과 환급액을 확정할 수 없습니다.";
        if (rules.Deductions is not { } verifiedDeductions) { return Failure(input, TaxCalculationStatus.Incomplete, warning); }
        var tax = new TaxCalculationInput { TaxYear = input.TaxYear, IsResident = input.IsResident, DataKind = input.DataKind,
            Employments = input.Employments?.Select(job => job.Income).ToArray() };
        var partial = incomeService.Calculate(tax, input.IncomeDeductions ?? new IncomeDeductionDetails(), rules.Basic, verifiedDeductions);
        var option = new SettlementOption(SettlementDeductionChoice.Itemized, TaxCalculationStatus.Incomplete, partial, null, null,
            null, null, [], [], [warning], partial.Tax.CalculationTrace);
        return new(input.TaxYear, input.DataKind, TaxCalculationStatus.Incomplete, null, option, [option],
            refundCalculator.Calculate(input.Employments, null, null), [warning], option.Trace);
    }

    public AnnualSettlementResult Calculate(AnnualSettlementInput input, TaxYearRules taxRules,
        IncomeDeductionRules incomeRules, TaxCreditRules rules)
    {
        try { return CalculateVerified(input, taxRules, incomeRules, rules); }
        catch (OverflowException) { return AmountOverflow(input); }
    }

    private AnnualSettlementResult CalculateVerified(AnnualSettlementInput input, TaxYearRules taxRules,
        IncomeDeductionRules incomeRules, TaxCreditRules rules)
    {
        if (input.TaxYear != taxRules.TaxYear || input.TaxYear != incomeRules.TaxYear || input.TaxYear != rules.TaxYear
            || !Enum.IsDefined(input.Choice) || !Enum.IsDefined(input.DataKind) || HasInvalidValues(input))
        {
            return Failure(input, TaxCalculationStatus.Invalid,
                "귀속연도, 입력 형식, 중복 근무지, 근무기간 또는 음수 금액을 확인해 주세요.");
        }

        var taxInput = new TaxCalculationInput
        {
            TaxYear = input.TaxYear, IsResident = input.IsResident, DataKind = input.DataKind,
            Employments = input.Employments?.Select(job => job.Income).ToArray(),
        };
        IReadOnlyList<SettlementOption> options = input.Choice == SettlementDeductionChoice.Automatic
            ? Array.AsReadOnly(new[]
            {
                CalculateOption(input, taxInput, SettlementDeductionChoice.Itemized, taxRules, incomeRules, rules),
                CalculateOption(input, taxInput, SettlementDeductionChoice.Standard, taxRules, incomeRules, rules),
            })
            : Array.AsReadOnly(new[] { CalculateOption(input, taxInput, input.Choice, taxRules, incomeRules, rules) });

        var allComplete = options.All(option => option.Status == TaxCalculationStatus.Complete);
        // 세액이 같으면 당해 기부금의 실제 공제 및 이월을 남길 수 있는 개별공제 경로를 우선한다.
        var selected = allComplete ? options.MinBy(option => option.IncomeTax + option.LocalIncomeTax)
            : options.Count == 1 ? options[0] : null;
        var warnings = options.SelectMany(option => option.Warnings).Distinct().ToList();
        if (selected is null)
        {
            warnings.Add("개별공제와 표준공제 중 유리한 경로를 확정하려면 두 경로의 필수 정보를 확인해 주세요.");
        }

        var balance = refundCalculator.Calculate(input.Employments, selected?.IncomeTax, selected?.LocalIncomeTax);
        if (balance.PrepaidIncomeTax is null || balance.PrepaidLocalIncomeTax is null)
        {
            warnings.Add("현·종전근무지별 기납부 소득세와 지방소득세를 각각 확인해 주세요.");
        }

        var status = options.Any(option => option.Status == TaxCalculationStatus.Invalid) ? TaxCalculationStatus.Invalid
            : allComplete && balance.Total.HasValue ? TaxCalculationStatus.Complete : TaxCalculationStatus.Incomplete;
        var trace = selected?.Trace.ToList() ?? [];
        AddTrace(trace, "prepaidIncomeTax", "현·종전근무지의 기납부 소득세를 합산했습니다.", balance.PrepaidIncomeTax, "settlement", rules);
        AddTrace(trace, "prepaidLocalIncomeTax", "현·종전근무지의 기납부 지방소득세를 합산했습니다.", balance.PrepaidLocalIncomeTax, "local", rules);
        AddTrace(trace, "incomeTaxBalance", "기납부 소득세에서 결정소득세를 차감했습니다.", balance.IncomeTaxBalance, "settlement", rules);
        AddTrace(trace, "localIncomeTaxBalance", "기납부 지방소득세에서 결정 지방소득세를 차감했습니다.", balance.LocalIncomeTaxBalance, "local", rules);
        AddTrace(trace, "totalBalance", "국세와 지방세의 정산 차액을 합산했습니다. 양수는 환급, 음수는 추가 납부입니다.",
            balance.Total, "settlement", rules);
        return new(input.TaxYear, input.DataKind, status, rules.Version, selected, options, balance, warnings.AsReadOnly(), trace.AsReadOnly());
    }

    private SettlementOption CalculateOption(AnnualSettlementInput input, TaxCalculationInput taxInput,
        SettlementDeductionChoice choice, TaxYearRules taxRules, IncomeDeductionRules incomeRules, TaxCreditRules rules)
    {
        var standard = choice == SettlementDeductionChoice.Standard;
        var incomeDetails = input.IncomeDeductions ?? new IncomeDeductionDetails();
        var credits = input.Credits ?? new TaxCreditDetails();
        if (standard)
        {
            incomeDetails = incomeDetails with
            {
                SocialInsurance = new(0m, 0m, 0m),
                Housing = (incomeDetails.Housing ?? new HousingDeductionInput()) with
                {
                    Rental = new(0m), Mortgage = new(0m),
                },
            };
        }
        var income = incomeService.Calculate(taxInput, incomeDetails, taxRules, incomeRules);
        var rentCalculator = new RentTaxCreditCalculator();
        TaxCreditResult? rentDecision = null;
        if (!standard && credits.Rent is { CardReceiptIds.Count: > 0 } rent && incomeDetails.CardPurchases is { } purchases
            && income.Tax.GrossSalary is decimal candidateGross && income.Tax.EmploymentIncomeAmount is decimal candidateIncome)
        {
            var rentIds = rent.CardReceiptIds.Select(EvidenceIdentifier.Normalize).ToHashSet(StringComparer.Ordinal);
            // 월세와 동일 증빙으로 지정한 현금영수증만 제거한다. 의료비 등의 합법적 카드 중복공제는 유지한다.
            var matching = purchases.Where(purchase => rentIds.Contains(EvidenceIdentifier.Normalize(purchase.TransactionKey))).ToArray();
            var candidate = rent with { IncludedInCardDeduction = false };
            var proposed = rentCalculator.Calculate(candidateGross, candidateIncome, candidate, rules["rent"]);
            var matchesAll = rentIds.Count == rent.CardReceiptIds.Count && !rentIds.Contains(string.Empty)
                && matching.Length == rentIds.Count
                && matching.Select(purchase => EvidenceIdentifier.Normalize(purchase.TransactionKey)).Distinct().Count() == rentIds.Count
                && matching.All(purchase => purchase.PaymentMethod == CardPaymentMethod.CashReceipt);
            if (matchesAll && proposed.ComputedAmount > 0m)
            {
                incomeDetails = incomeDetails with
                {
                    CardPurchases = purchases.Where(purchase => !rentIds.Contains(EvidenceIdentifier.Normalize(purchase.TransactionKey))).ToArray(),
                };
                income = incomeService.Calculate(taxInput, incomeDetails, taxRules, incomeRules);
                rentDecision = proposed;
            }
            else if (!matchesAll && proposed.ComputedAmount != 0m)
            {
                rentDecision = Unknown("rent", "월세의 카드 거래 키가 현금영수증과 일대일로 일치하는지 확인해 주세요.");
            }
            else { rentDecision = proposed; }
        }

        var tax = income.Tax;
        var trace = tax.CalculationTrace.ToList();
        var warnings = tax.CalculationWarnings.ToList();
        var items = new List<TaxCreditResult>();
        if (tax.Status != TaxCalculationStatus.Complete || tax.CalculatedIncomeTax is not decimal assessed
            || tax.GrossSalary is not decimal gross || tax.EmploymentIncomeAmount is not decimal employmentIncome)
        {
            return new(choice, tax.Status, income, null, null, null, null, [], [], warnings.AsReadOnly(), trace.AsReadOnly());
        }

        if (rules["settlement"].Status != TaxRuleStatus.Verified)
        {
            items.Add(Unknown("settlement", rules["settlement"].Conditions));
        }

        var remaining = assessed;
        var reductions = new TaxReductionCalculator().Calculate(input.TaxYear, gross, employmentIncome, assessed,
            input.Employments!, credits.SmeReductions, credits.OtherReductions, rules["sme"], rules["otherReduction"]);
        foreach (var reduction in reductions)
        {
            Apply(reduction);
        }

        var reductionTotal = assessed - remaining;
        var sme = items.First(item => item.Code == "sme").AppliedAmount ?? 0m;
        Apply(new EmploymentTaxCreditCalculator().Calculate(gross, assessed, sme, rules["employment"]));
        foreach (var credit in new ChildTaxCreditCalculator().Calculate(input.TaxYear, credits.Children,
            incomeDetails.Personal?.Dependents, income.Items, rules["child"]))
        {
            Apply(credit);
        }

        Apply(new MarriageTaxCreditCalculator().Calculate(input.TaxYear, credits.Marriage, rules["marriage"]));
        foreach (var credit in new PensionTaxCreditCalculator().Calculate(gross, credits.Pension, rules["pension"]))
        {
            Apply(credit);
        }

        if (standard)
        {
            Apply(new StandardTaxCreditCalculator().Calculate(rules["standard"]));
        }
        else
        {
            foreach (var credit in new InsuranceTaxCreditCalculator().Calculate(input.TaxYear, credits.Insurance, input.Employments, rules["insurance"])
                .Concat(new MedicalTaxCreditCalculator().Calculate(input.TaxYear, gross, credits.Medical, input.Employments, rules["medical"]))
                .Concat(new EducationTaxCreditCalculator().Calculate(input.TaxYear, credits.Education, input.Employments, rules["education"])))
            {
                Apply(credit);
            }

            Apply(rentDecision ?? rentCalculator.Calculate(gross, employmentIncome, credits.Rent, rules["rent"]));
        }

        var donations = new DonationTaxCreditCalculator().Calculate(input.TaxYear, employmentIncome, remaining,
            credits.Donations, !standard, rules["donation"]);
        foreach (var donation in donations.Items)
        {
            Apply(donation);
        }

        warnings.AddRange(items.Where(item => item.Eligibility == EligibilityStatus.Unknown).Select(item => item.Reason));
        if (rules["local"].Status != TaxRuleStatus.Verified)
        {
            warnings.Add(rules["local"].Conditions);
        }

        var allItemsCalculated = items.All(item => item.ComputedAmount.HasValue);
        decimal? decided = allItemsCalculated ? Treat(remaining, rules["settlement"]) : null;
        var local = new LocalIncomeTaxCalculator().Calculate(decided, rules["local"]);
        var status = decided.HasValue && local.HasValue ? TaxCalculationStatus.Complete : TaxCalculationStatus.Incomplete;
        AddTrace(trace, "decidedIncomeTax", "감면과 공제를 적용한 후 원 단위의 결정소득세를 산정했습니다.", decided,
            "settlement", rules, remaining, additional:
            [("assessedTax", assessed), ("taxReduction", reductionTotal), ("taxCredits", assessed - reductionTotal - remaining)]);
        AddTrace(trace, "decidedLocalTax", "결정소득세에 지방소득세 특별징수율을 적용했습니다.", local, "local", rules,
            local.HasValue ? decided * rules["local"]["rate"] : null, additional:
            local.HasValue ? [("decidedIncomeTax", decided!.Value), ("rate", rules["local"]["rate"])] : null);
        return new(choice, status, income, allItemsCalculated ? reductionTotal : null,
            allItemsCalculated ? assessed - reductionTotal - remaining : null, decided, local, items.AsReadOnly(),
            allItemsCalculated ? donations.Carryforwards : [], warnings.AsReadOnly(), trace.AsReadOnly());

        void Apply(TaxCreditResult item)
        {
            var applied = item.ComputedAmount is decimal amount ? Math.Min(remaining, item.AppliedAmount ?? amount) : (decimal?)null;
            remaining -= applied.GetValueOrDefault();
            items.Add(item with { AppliedAmount = applied });
            AddTrace(trace, item.Code, item.Reason, applied, PolicyCode(item.Code), rules, item.ComputedAmount, item);
        }
    }

    private static string PolicyCode(string code) =>
        code.StartsWith("donation", StringComparison.Ordinal) ? "donation"
        : code.StartsWith("pension", StringComparison.Ordinal) ? "pension"
        : code.StartsWith("insurance", StringComparison.Ordinal) ? "insurance"
        : code.StartsWith("medical", StringComparison.Ordinal) ? "medical"
        : code == "birthAdoption" ? "child" : code;

    private static void AddTrace(List<CalculationTraceStep> trace, string code, string description, decimal? value,
        string policy, TaxCreditRules rules, decimal? raw = null, TaxCreditResult? item = null,
        IReadOnlyList<(string Name, decimal Value)>? additional = null)
    {
        if (value is not decimal amount)
        {
            return;
        }

        var inputs = new Dictionary<string, decimal>();
        if (item?.EligibleAmount is decimal basis) { inputs["eligibleAmount"] = basis; }
        if (item?.Rate is decimal rate) { inputs["rate"] = rate; }
        if (item?.Limit is decimal limit) { inputs["limit"] = limit; }
        if (additional is not null)
        {
            foreach (var (name, input) in additional) { inputs[name] = input; }
        }
        trace.Add(new(trace.Count + 1, code, description, amount, policy, rules[policy].Sources)
        {
            AmountBeforeTreatment = raw,
            RateLines = item?.RateLines ?? [],
            Inputs = new System.Collections.ObjectModel.ReadOnlyDictionary<string, decimal>(inputs),
        });
    }

    private AnnualSettlementResult Failure(AnnualSettlementInput input, TaxCalculationStatus status, string warning)
    {
        try
        {
            return new(input.TaxYear, input.DataKind, status, null, null, [],
                refundCalculator.Calculate(input.Employments, null, null), [warning], []);
        }
        catch (OverflowException) { return AmountOverflow(input); }
    }

    private static AnnualSettlementResult AmountOverflow(AnnualSettlementInput input) =>
        new(input.TaxYear, input.DataKind, TaxCalculationStatus.Invalid, null, null, [], new(null, null, null, null),
            ["급여·공제 또는 기납부세액의 합계가 계산 가능한 금액 범위를 벗어났습니다."], []);

    private static bool HasInvalidValues(AnnualSettlementInput input)
    {
        if (input.Employments is { } jobs && (jobs.Any(job => job.EmploymentId == Guid.Empty || job.Income is null
            || job.StartedOn > job.EndedOn || job.PrepaidIncomeTax is < 0m || job.PrepaidLocalIncomeTax is < 0m)
            || jobs.Select(job => job.EmploymentId).Distinct().Count() != jobs.Count))
        {
            return true;
        }

        var credits = input.Credits;
        return credits?.Pension is { } pension && (pension.Savings is < 0m || pension.Retirement is < 0m || pension.IsaTransfer is < 0m)
            || credits?.Rent?.EligiblePaid is < 0m || credits?.Insurance?.Any(item => item.Paid is < 0m) == true
            || credits?.Medical?.Any(item => item.Paid is < 0m || item.Reimbursed is < 0m) == true
            || credits?.Education?.Any(item => item.NetPaid is < 0m) == true
            || credits?.Donations?.Any(item => item.Principal is < 0m) == true
            || credits?.SmeReductions?.Any(item => item.QualifiedGrossSalary is < 0m) == true
            || credits?.OtherReductions?.Any(item => item.QualifiedEmploymentIncome is < 0m) == true;
    }
}
