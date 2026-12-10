using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Simulation;
using TaxPlanner.Infrastructure.Database.Configurations;

namespace TaxPlanner.Infrastructure.Database;

public sealed class TaxPlannerDbContext(DbContextOptions<TaxPlannerDbContext> options) : DbContext(options)
{
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<TaxYearProfile> TaxYearProfiles => Set<TaxYearProfile>();
    public DbSet<FamilyMember> FamilyMembers => Set<FamilyMember>();
    public DbSet<EmploymentRecord> EmploymentRecords => Set<EmploymentRecord>();
    public DbSet<MonthlySalary> MonthlySalaries => Set<MonthlySalary>();
    public DbSet<CardExpense> CardExpenses => Set<CardExpense>();
    public DbSet<MedicalExpense> MedicalExpenses => Set<MedicalExpense>();
    public DbSet<EducationExpense> EducationExpenses => Set<EducationExpense>();
    public DbSet<InsuranceExpense> InsuranceExpenses => Set<InsuranceExpense>();
    public DbSet<PensionContribution> PensionContributions => Set<PensionContribution>();
    public DbSet<HousingExpense> HousingExpenses => Set<HousingExpense>();
    public DbSet<DonationExpense> DonationExpenses => Set<DonationExpense>();
    public DbSet<TaxReductionRecord> TaxReductionRecords => Set<TaxReductionRecord>();
    public DbSet<TaxCalculationResult> TaxCalculationResults => Set<TaxCalculationResult>();
    public DbSet<SimulationScenario> SimulationScenarios => Set<SimulationScenario>();
    public DbSet<TaxRuleSet> TaxRuleSets => Set<TaxRuleSet>();
    public DbSet<ImportHistory> ImportHistories => Set<ImportHistory>();
    public DbSet<Household> Households => Set<Household>();
    public DbSet<HouseholdMember> HouseholdMembers => Set<HouseholdMember>();
    public DbSet<SharedHouseholdDependent> SharedHouseholdDependents => Set<SharedHouseholdDependent>();
    public DbSet<AnnualIncomeSummary> AnnualIncomeSummaries => Set<AnnualIncomeSummary>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Microsoft.Data.Sqlite의 decimal TEXT 매핑으로 부동소수점 변환 없이 저장한다.
        configurationBuilder.Properties<decimal>().HaveColumnType("TEXT");
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var profiles = new ProfileConfiguration();
        modelBuilder.ApplyConfiguration<UserProfile>(profiles);
        modelBuilder.ApplyConfiguration<TaxYearProfile>(profiles);
        modelBuilder.ApplyConfiguration<TaxRuleSet>(profiles);
        AnnualRecordConfiguration.ConfigureAll(modelBuilder);
        HouseholdConfiguration.Configure(modelBuilder);
    }
}
