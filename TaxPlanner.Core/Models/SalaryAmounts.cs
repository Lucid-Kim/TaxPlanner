namespace TaxPlanner.Core.Models;

public sealed class SalaryAmounts
{
    public decimal? BasicPay { get; set; }
    public decimal? Bonus { get; set; }
    public decimal? OtherTaxablePay { get; set; }
    public decimal? NonTaxablePay { get; set; }
    public decimal? NationalPension { get; set; }
    public decimal? HealthInsurance { get; set; }
    public decimal? LongTermCareInsurance { get; set; }
    public decimal? EmploymentInsurance { get; set; }
    public decimal? WithheldIncomeTax { get; set; }
    public decimal? WithheldLocalIncomeTax { get; set; }
}
