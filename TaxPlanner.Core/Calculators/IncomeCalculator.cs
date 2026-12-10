using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Calculators;

public sealed class IncomeCalculator
{
    public (decimal? AnnualIncome, decimal? TaxExemptIncome, decimal? GrossSalary) Calculate(
        IReadOnlyList<EmploymentIncomeInput>? employments)
    {
        if (employments is null || employments.Count == 0)
        {
            return (null, null, null);
        }

        decimal? annualIncome = 0m;
        decimal? taxExemptIncome = 0m;
        foreach (var employment in employments)
        {
            if (employment is null)
            {
                annualIncome = null;
                taxExemptIncome = null;
                continue;
            }

            if (employment.TotalIncome is < 0m || employment.TaxExemptIncome is < 0m)
            {
                throw new TaxDataException("근로소득과 비과세 근로소득은 0원 이상이어야 합니다.");
            }

            if (employment.TaxExemptIncome > employment.TotalIncome)
            {
                throw new TaxDataException("근무지별 비과세 근로소득은 해당 근무지의 전체 근로소득 이하여야 합니다.");
            }

            annualIncome += employment.TotalIncome;
            taxExemptIncome += employment.TaxExemptIncome;
        }

        return (annualIncome, taxExemptIncome, annualIncome - taxExemptIncome);
    }
}
