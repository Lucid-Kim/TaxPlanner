using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

public sealed class IncomeDeductionService
{
    private readonly TaxCalculationService taxCalculator = new();
    private readonly PersonalDeductionCalculator personalCalculator = new();
    private readonly IncomeDeductionLimitCalculator limitCalculator = new();

    public IncomeDeductionSummary Calculate(TaxCalculationInput input, IncomeDeductionDetails details)
    {
        var taxRules = new TaxRuleProvider().LoadBundled(input.TaxYear);
        var deductionRules = new IncomeDeductionRuleProvider().LoadBundled(input.TaxYear);
        return Calculate(input, details, taxRules, deductionRules);
    }

    public IncomeDeductionSummary Calculate(TaxCalculationInput input, IncomeDeductionDetails details,
        TaxYearRules taxRules, IncomeDeductionRules deductionRules)
    {
        if (input.TaxYear != taxRules.TaxYear || input.TaxYear != deductionRules.TaxYear)
        {
            throw new TaxDataException("입력과 세율·소득공제 설정의 귀속연도가 일치해야 합니다.");
        }

        if (input.IncomeDeductions is { Count: > 0 })
        {
            throw new TaxDataException("공제 계산 서비스에는 사전에 합산한 소득공제액을 함께 전달할 수 없습니다.");
        }

        var baseline = taxCalculator.Calculate(input with { IncomeDeductions = [] }, taxRules);
        var items = new List<IncomeDeductionResult>();
        items.AddRange(personalCalculator.Calculate(input.TaxYear, baseline.EmploymentIncomeAmount,
            details.Personal, deductionRules.Personal));
        var pension = new PublicPensionDeductionCalculator().Calculate(details.PublicPension);
        var pensionIndexes = Enumerable.Range(items.Count, pension.Count);
        items.AddRange(pension);
        var specialStart = items.Count;
        items.AddRange(new SocialInsuranceDeductionCalculator().Calculate(details.SocialInsurance));
        items.AddRange(new HousingDeductionCalculator().Calculate(input.TaxYear, baseline.GrossSalary,
            details.Housing, deductionRules.Housing));
        if (baseline.EmploymentIncomeAmount is decimal income)
        {
            var specialIndexes = Enumerable.Range(specialStart, items.Count - specialStart)
                .Where(index => items[index].Code != "housingSavings");
            DeductionResultFactory.ApplyGroupLimit(items, specialIndexes, income,
                "소득세법 제52조제8항의 종합소득금액 한도를 반영했습니다.");
        }

        var childCount = personalCalculator.CountCardLimitDependents(input.TaxYear,
            details.Personal?.Dependents, deductionRules.Personal);
        var card = new CardDeductionCalculator().Calculate(baseline.GrossSalary, details.CardPurchases, deductionRules,
            childCount, details.Personal?.Dependents);
        var cardIndex = items.Count;
        items.Add(card.Result);
        items.AddRange(new OtherIncomeDeductionCalculator().Calculate(baseline.EmploymentIncomeAmount,
            details.Other, deductionRules));

        var limits = limitCalculator.Calculate(items, taxRules.IncomeDeductionLimit);
        if (limits.AllowedDeduction is decimal allowed && baseline.EmploymentIncomeAmount is decimal incomeBeforeDeductions)
        {
            var pensionTotal = pension.Sum(item => item.DeductionAmount.GetValueOrDefault());
            var reduction = Math.Max(0m, allowed - incomeBeforeDeductions);
            if (reduction > 0m && pensionTotal > 0m)
            {
                DeductionResultFactory.ApplyGroupLimit(items, pensionIndexes, Math.Max(0m, pensionTotal - reduction),
                    "소득세법 제51조의3제3항에 따라 종합소득금액 초과분을 공적연금보험료에서 차감했습니다.");
                limits = limitCalculator.Calculate(items, taxRules.IncomeDeductionLimit);
            }
        }

        var finalTax = taxCalculator.Calculate(input with
        {
            IncomeDeductions = limits.AllowedDeduction is not null
                ? IncomeDeductionLimitCalculator.ToEngineInputs(items) : null,
        }, taxRules);
        if (limits.AllowedDeduction is null && finalTax.Status != TaxCalculationStatus.Invalid)
        {
            finalTax = finalTax with
            {
                CalculationWarnings = Array.AsReadOnly(finalTax.CalculationWarnings.Append(
                    "소득공제 자격, 공제액 또는 종합한도를 확인할 항목이 있습니다. 항목별 사유와 필요 입력을 확인해 주세요.").ToArray()),
            };
        }

        decimal? savings = baseline.CalculatedIncomeTax - finalTax.CalculatedIncomeTax;
        if (finalTax.CalculatedIncomeTax is decimal finalAmount)
        {
            for (var index = 0; index < items.Count; index++)
            {
                if (items[index].DeductionAmount is not > 0m)
                {
                    continue;
                }

                // 다른 공제의 현재 금액을 고정하고 이 항목만 뺐을 때의 차이다.
                var withoutItem = items.Where((_, itemIndex) => itemIndex != index);
                var comparison = taxCalculator.Calculate(input with
                {
                    IncomeDeductions = IncomeDeductionLimitCalculator.ToEngineInputs(withoutItem),
                }, taxRules);
                items[index] = items[index] with
                {
                    EstimatedIncomeTaxSavings = comparison.CalculatedIncomeTax - finalAmount,
                };
            }
        }

        return new IncomeDeductionSummary(deductionRules.Version, items.AsReadOnly(),
            card with { Result = items[cardIndex] }, limits, finalTax, savings)
        {
            Sources = deductionRules.Sources,
            DeductionAppliedToTaxBase = limits.AllowedDeduction is decimal deduction && finalTax.TaxBase is not null
                && finalTax.EmploymentIncomeAmount is decimal employmentIncome
                ? Math.Min(deduction, employmentIncome) : null,
        };
    }
}
