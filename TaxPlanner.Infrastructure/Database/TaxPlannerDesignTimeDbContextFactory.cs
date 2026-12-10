using Microsoft.EntityFrameworkCore.Design;

namespace TaxPlanner.Infrastructure.Database;

public sealed class TaxPlannerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<TaxPlannerDbContext>
{
    public TaxPlannerDbContext CreateDbContext(string[] args) =>
        new TaxPlannerDatabase(Path.Combine(Path.GetTempPath(), "TaxPlanner.Design.db")).CreateDbContext();
}
