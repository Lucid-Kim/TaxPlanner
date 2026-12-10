using TaxPlanner.Core.Calculators;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using Xunit;
using static TaxPlanner.Core.Models.SimpleAmount;

namespace TaxPlanner.Tests.Taxation;

public sealed class SimpleSettlementTests
{
    private readonly SimpleSettlementCalculator calculator = new();

    [Fact]
    public void AnnualAmountsMatchTheRecordedPublicHometaxExample()
    {
        var outcome = calculator.Calculate(Input());
        Assert.Empty(outcome.Issues);
        var result = Assert.IsType<AnnualSettlementResult>(outcome.Settlement);
        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(SettlementDeductionChoice.Standard, result.Selected?.Choice);
        Assert.Equal(3_387_500m, result.IncomeTax);
        Assert.Equal(-387_500m, result.Balance.IncomeTaxBalance);
        Assert.Equal(-38_750m, result.Balance.LocalIncomeTaxBalance);
        Assert.Equal(-426_250m, result.Balance.Total);
        Assert.NotEmpty(result.Selected!.Trace);
    }

    [Fact]
    public void RefundAndExplicitZeroAreSeparateFromMissingWithholding()
    {
        var refund = calculator.Calculate(Input((IncomeTaxPaid, 4_000_000m), (LocalIncomeTaxPaid, 400_000m))).Settlement!;
        Assert.Equal(SettlementBalanceKind.Refund, refund.Balance.Kind);
        Assert.Equal(673_750m, refund.Balance.Total);

        var zero = calculator.Calculate(Input((GrossSalary, 0m), (IncomeTaxPaid, 0m), (LocalIncomeTaxPaid, 0m))).Settlement!;
        Assert.Equal(TaxCalculationStatus.Complete, zero.Status);
        Assert.Equal(SettlementBalanceKind.Even, zero.Balance.Kind);

        var missing = calculator.Calculate(Input((LocalIncomeTaxPaid, null)));
        Assert.Null(missing.Settlement);
        Assert.Contains(missing.Issues, issue => issue.Field == LocalIncomeTaxPaid);
    }

    [Fact]
    public void ScopeAndUnclaimedItemsMustBeExplicitAndPendingYearIsUnavailable()
    {
        var unconfirmed = calculator.Calculate(Input() with { BasicScopeConfirmed = false, EmptyClaimsAreOmitted = false });
        Assert.Null(unconfirmed.Settlement);
        Assert.Equal(2, unconfirmed.Issues.Count);
        Assert.Contains(2026, calculator.SupportedYears);
        Assert.DoesNotContain(2025, calculator.SupportedYears);
        Assert.Null(calculator.Calculate(Input() with { TaxYear = 2025 }).Settlement);
    }

    [Theory]
    [InlineData(-10)]
    [InlineData(1000.5)]
    public void RejectedAmountsDoNotReachTheCalculator(decimal amount)
    {
        var invalid = calculator.Calculate(Input((GrossSalary, amount)));
        Assert.Null(invalid.Settlement);
        Assert.Contains(invalid.Issues, issue => issue.Field == GrossSalary);
    }

    [Fact]
    public void AnnualCreditsDeductReimbursementsAndKeepTheCardSpendingSeparate()
    {
        var input = Input((Medical, 5_000_000m), (MedicalReimbursements, 1_000_000m), (Insurance, 700_000m),
            (Education, 200_000m), (CreditCard, 13_000_000m), (Market, 2_000_000m), (Transit, 1_000_000m));
        Assert.Null(calculator.Calculate(input with { EligibleTotalsConfirmed = false }).Settlement);

        var result = Assert.IsType<AnnualSettlementResult>(calculator.Calculate(input).Settlement);
        var chosen = Assert.IsType<SettlementOption>(result.Selected);
        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(SettlementDeductionChoice.Itemized, chosen.Choice);
        Assert.Equal(375_000m, chosen.Items.Single(item => item.Code == "medicalUncapped").ComputedAmount);
        Assert.Equal(84_000m, chosen.Items.Single(item => item.Code == "insurance").ComputedAmount);
        Assert.Equal(30_000m, chosen.Items.Single(item => item.Code == "education").ComputedAmount);
        Assert.Equal(16_000_000m, chosen.Income!.Card.Result.EligibleAmount);
        Assert.Equal(3, chosen.Income.Card.SpendingDecisions.Count);
    }

    [Fact]
    public void RentRequiresConfirmationAndRejectsPotentialCardDoubleClaim()
    {
        var input = Input((Rent, 8_000_000m), (CashReceipt, 13_000_000m));
        Assert.Contains(calculator.Calculate(input).Issues, issue => issue.Message.Contains("충족 여부", StringComparison.Ordinal));
        var qualified = input with { RentRequirementsMet = true };
        Assert.Null(calculator.Calculate(qualified).Settlement);

        var result = Assert.IsType<AnnualSettlementResult>(calculator.Calculate(qualified with { RentExcludedFromCards = true }).Settlement);
        Assert.Equal(TaxCalculationStatus.Complete, result.Status);
        Assert.Equal(1_360_000m, result.Selected!.Items.Single(item => item.Code == "rent").ComputedAmount);
        Assert.Equal(13_000_000m, result.Selected.Income!.Card.Result.EligibleAmount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(6000000)]
    public void AClaimedMedicalAmountRequiresAValidExplicitReimbursement(int? reimbursement)
    {
        var result = calculator.Calculate(Input((Medical, 5_000_000m), (MedicalReimbursements, reimbursement)));
        Assert.Null(result.Settlement);
        Assert.Contains(result.Issues, issue => issue.Field == MedicalReimbursements);
    }

    private static SimpleSettlementInput Input(params (SimpleAmount Field, decimal? Amount)[] overrides)
    {
        var amounts = new Dictionary<SimpleAmount, decimal?>
        {
            [GrossSalary] = 50_000_000m, [IncomeTaxPaid] = 3_000_000m, [LocalIncomeTaxPaid] = 300_000m,
        };
        foreach (var (field, amount) in overrides) { amounts[field] = amount; }
        return new(2026, amounts) { BasicScopeConfirmed = true, EmptyClaimsAreOmitted = true, EligibleTotalsConfirmed = true };
    }
}
