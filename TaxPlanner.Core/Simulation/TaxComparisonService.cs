using TaxPlanner.Core.Models;

namespace TaxPlanner.Core.Simulation;

public sealed class TaxComparisonService
{
    public TaxComparison Compare(AnnualSettlementResult before, AnnualSettlementResult? after, SimulationCashFlow? cash)
    {
        var beforeTax = before.IncomeTax + before.LocalIncomeTax;
        var afterTax = after?.IncomeTax + after?.LocalIncomeTax;
        var savings = Difference(beforeTax, afterTax);
        var beforeBalance = before.Balance.Total;
        var afterBalance = after?.Balance.Total;
        var outflow = cash?.Total;
        var efficiency = savings.HasValue && outflow is > 0m ? Ratio(savings.Value, outflow.Value) : null;
        return new(beforeTax, afterTax, beforeBalance, afterBalance,
            before.Balance.PrepaidIncomeTax + before.Balance.PrepaidLocalIncomeTax,
            after?.Balance.PrepaidIncomeTax + after?.Balance.PrepaidLocalIncomeTax,
            cash, savings, Difference(afterBalance, beforeBalance), Difference(outflow, savings), efficiency);
    }

    private static decimal? Difference(decimal? left, decimal? right)
    {
        try { return left - right; }
        catch (OverflowException) { return null; }
    }

    private static decimal? Ratio(decimal savings, decimal outflow)
    {
        try { return savings / outflow; }
        catch (OverflowException) { return null; }
    }
}
