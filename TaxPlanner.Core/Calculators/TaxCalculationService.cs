using System.Collections.ObjectModel;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Core.Calculators;

public sealed class TaxCalculationService
{
    private readonly IncomeCalculator incomeCalculator = new();
    private readonly EmploymentIncomeDeductionCalculator employmentDeductionCalculator = new();
    private readonly TaxableIncomeCalculator taxableIncomeCalculator = new();
    private readonly ProgressiveTaxCalculator progressiveTaxCalculator = new();

    public TaxCalculationSummary Calculate(TaxCalculationInput input, TaxYearRules rules)
    {
        var result = new TaxCalculationSummary { TaxYear = input.TaxYear, DataKind = input.DataKind };
        var warnings = new List<string>();
        var trace = new List<CalculationTraceStep>();

        TaxCalculationSummary Finish(TaxCalculationStatus status = TaxCalculationStatus.Incomplete) =>
            result with { Status = status, CalculationWarnings = warnings.AsReadOnly(), CalculationTrace = trace.AsReadOnly() };

        if (input.TaxYear != rules.TaxYear || !Enum.IsDefined(input.DataKind))
        {
            warnings.Add("입력의 귀속연도와 세법의 귀속연도 또는 데이터 구분을 확인해 주세요.");
            return Finish(TaxCalculationStatus.Invalid);
        }

        result = result with { AppliedTaxRuleVersion = rules.Version };
        TaxRule[] requiredRules =
            [rules.Income, rules.EmploymentIncomeDeduction, rules.IncomeDeductionLimit, rules.TaxableIncome, rules.ProgressiveTax];
        warnings.AddRange(requiredRules.Concat(rules.SupplementaryRules)
            .Where(rule => !IsVerified(rule)).Select(UnverifiedWarning));

        if (input.IsResident is not true)
        {
            warnings.Add(input.IsResident is false
                ? "이 계산 엔진은 거주자의 일반 근로소득에 적용합니다."
                : "거주자 여부를 입력해 주세요.");
            return Finish(input.IsResident is false ? TaxCalculationStatus.Invalid : TaxCalculationStatus.Incomplete);
        }

        try
        {
            if (!IsVerified(rules.Income))
            {
                return Finish();
            }

            var incomes = incomeCalculator.Calculate(input.Employments);
            result = result with { AnnualIncome = incomes.AnnualIncome, TaxExemptIncome = incomes.TaxExemptIncome };
            if (incomes.AnnualIncome is decimal annualIncome)
            {
                trace.Add(Step(1, "annualIncome", "모든 근무지의 연간 근로소득을 합산", annualIncome, rules.Income));
            }
            else
            {
                warnings.Add("모든 근무지의 연간 근로소득을 입력해 주세요.");
            }

            if (incomes.TaxExemptIncome is decimal taxExemptIncome)
            {
                trace.Add(Step(2, "taxExemptIncome", "모든 근무지의 확정 비과세 근로소득을 합산", taxExemptIncome, rules.Income));
            }
            else
            {
                warnings.Add("모든 근무지의 비과세 근로소득을 입력해 주세요. 해당 금액이 없으면 0원을 입력합니다.");
            }

            if (incomes.GrossSalary is not decimal grossSalaryBeforeTreatment)
            {
                return Finish();
            }

            var grossSalary = MarginalBracketCalculator.ApplyAmountTreatment(
                grossSalaryBeforeTreatment, rules.Income.AmountTreatment);
            result = result with { GrossSalary = grossSalary };
            trace.Add(Step(3, "grossSalary", "연간 근로소득에서 비과세 근로소득을 차감", grossSalary, rules.Income) with
            {
                AmountBeforeTreatment = grossSalaryBeforeTreatment,
                Inputs = Inputs(("annualIncome", incomes.AnnualIncome!.Value), ("taxExemptIncome", incomes.TaxExemptIncome!.Value)),
            });

            if (!IsVerified(rules.EmploymentIncomeDeduction))
            {
                return Finish();
            }

            var employmentDeduction = employmentDeductionCalculator.CalculateDetailed(grossSalary, rules.EmploymentIncomeDeduction);
            var employmentIncomeAmount = grossSalary - employmentDeduction.Amount;
            result = result with
            {
                EmploymentIncomeDeduction = employmentDeduction.Amount,
                EmploymentIncomeAmount = employmentIncomeAmount,
            };
            trace.Add(Step(4, "employmentIncomeDeduction", "총급여액의 구간별 공제액을 합산한 뒤 공제한도 반영",
                employmentDeduction.Amount, rules.EmploymentIncomeDeduction) with
            {
                AmountBeforeTreatment = employmentDeduction.BeforeTreatment,
                Brackets = employmentDeduction.Brackets,
                Inputs = Inputs(("grossSalary", grossSalary), ("limit", rules.EmploymentIncomeDeduction.Limit!.Value)),
            });
            trace.Add(Step(5, "employmentIncomeAmount", "총급여액에서 근로소득공제를 차감",
                employmentIncomeAmount, rules.EmploymentIncomeDeduction) with
            {
                Inputs = Inputs(("grossSalary", grossSalary), ("employmentIncomeDeduction", employmentDeduction.Amount)),
            });

            var deductions = SummarizeDeductions(input.IncomeDeductions, rules.IncomeDeductionLimit, warnings);
            if (deductions.Total is not decimal deductionTotal)
            {
                return Finish();
            }

            result = result with { IncomeDeductionTotal = deductionTotal };
            trace.Add(Step(6, "incomeDeductionTotal", "자격과 개별 한도를 확인한 입력 공제액의 합계",
                deductionTotal, rules.TaxableIncome));

            if (!IsVerified(rules.IncomeDeductionLimit) || deductions.Covered is not decimal covered)
            {
                return Finish();
            }

            var limitExcess = taxableIncomeCalculator.CalculateDeductionLimitExcess(covered, rules.IncomeDeductionLimit);
            result = result with { DeductionLimitExcess = limitExcess };
            trace.Add(Step(7, "deductionLimitExcess", "종합한도 대상 공제액 합계 중 한도를 초과한 금액",
                limitExcess, rules.IncomeDeductionLimit) with
            {
                Inputs = Inputs(("coveredDeductions", covered), ("limit", rules.IncomeDeductionLimit.Limit!.Value)),
            });

            if (!IsVerified(rules.TaxableIncome))
            {
                return Finish();
            }

            var taxBase = taxableIncomeCalculator.CalculateDetailed(
                employmentIncomeAmount, deductionTotal, limitExcess, rules.TaxableIncome);
            result = result with { TaxBase = taxBase.Amount };
            trace.Add(Step(8, "taxBase", "근로소득금액에서 인정 소득공제를 차감한 금액에 과세표준 끝수 처리 적용",
                taxBase.Amount, rules.TaxableIncome) with
            {
                AmountBeforeTreatment = taxBase.BeforeTreatment,
                Inputs = Inputs(("employmentIncomeAmount", employmentIncomeAmount),
                    ("incomeDeductionTotal", deductionTotal), ("deductionLimitExcess", limitExcess)),
            });

            if (!IsVerified(rules.ProgressiveTax))
            {
                return Finish();
            }

            var tax = progressiveTaxCalculator.CalculateDetailed(taxBase.Amount, rules.ProgressiveTax);
            trace.Add(Step(9, "progressiveTax", "과세표준의 구간별 금액에 한계세율을 적용",
                tax.BeforeTreatment, rules.ProgressiveTax) with
            {
                Brackets = tax.Brackets,
                Inputs = Inputs(("taxBase", taxBase.Amount)),
            });
            result = result with { CalculatedIncomeTax = tax.Amount };
            trace.Add(Step(10, "calculatedIncomeTax", "구간별 세액을 합산하고 산출세액 금액 처리 방식 적용",
                tax.Amount, rules.ProgressiveTax) with { AmountBeforeTreatment = tax.BeforeTreatment });
            return Finish(TaxCalculationStatus.Complete);
        }
        catch (TaxDataException error)
        {
            warnings.Add(error.Message);
            return Finish(TaxCalculationStatus.Invalid);
        }
        catch (OverflowException)
        {
            warnings.Add("입력 금액의 합계가 계산 범위를 초과합니다.");
            return Finish(TaxCalculationStatus.Invalid);
        }
    }

    private static (decimal? Total, decimal? Covered) SummarizeDeductions(
        IReadOnlyList<IncomeDeductionInput>? deductions,
        TaxRule limitRule,
        List<string> warnings)
    {
        if (deductions is null)
        {
            warnings.Add("소득공제 항목을 입력해 주세요. 적용할 공제가 없으면 빈 목록을 지정합니다.");
            return (null, null);
        }

        var codes = new HashSet<string>(StringComparer.Ordinal);
        decimal? total = 0m;
        decimal? covered = 0m;
        var unknownCode = false;
        foreach (var deduction in deductions)
        {
            if (deduction is null)
            {
                total = null;
                continue;
            }

            if (deduction.Amount is < 0m || !codes.Add(deduction.Code))
            {
                throw new TaxDataException("소득공제액은 0원 이상이어야 하며 같은 분류는 한 항목으로 합산해 입력합니다.");
            }

            total += deduction.Amount;
            if (limitRule.CoveredDeductionCodes.Contains(deduction.Code, StringComparer.Ordinal))
            {
                covered += deduction.Amount;
            }
            else if (deduction.Code != IncomeDeductionInput.VerifiedUncappedCode)
            {
                unknownCode = true;
            }
        }

        if (total is null)
        {
            warnings.Add("금액이 비어 있는 소득공제 항목이 있습니다.");
        }

        if (unknownCode && limitRule.VerificationStatus == TaxRuleStatus.Verified)
        {
            warnings.Add("귀속연도 세법 설정에서 종합한도 분류를 확인할 수 없는 소득공제 항목이 있습니다.");
        }

        return (total, unknownCode ? null : covered);
    }

    private static bool IsVerified(TaxRule rule) => rule.VerificationStatus == TaxRuleStatus.Verified;

    private static string UnverifiedWarning(TaxRule rule)
    {
        var status = rule.VerificationStatus switch
        {
            TaxRuleStatus.Draft => "미확정 규칙",
            TaxRuleStatus.Unsupported => "미지원 규칙",
            _ => "검증 대기 규칙",
        };
        return $"{status} ({rule.Code}) {rule.PendingReason}".TrimEnd();
    }

    private static CalculationTraceStep Step(int step, string code, string description, decimal amount, TaxRule rule) =>
        new(step, code, description, amount, rule.Code, rule.Sources);

    private static IReadOnlyDictionary<string, decimal> Inputs(params (string Code, decimal Amount)[] inputs) =>
        new ReadOnlyDictionary<string, decimal>(inputs.ToDictionary(input => input.Code, input => input.Amount, StringComparer.Ordinal));
}
