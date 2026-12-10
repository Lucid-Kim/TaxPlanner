using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Core.Simulation;

namespace TaxPlanner.Infrastructure.Database.Configurations;

internal static class AnnualRecordConfiguration
{
    public static void ConfigureAll(ModelBuilder model)
    {
        ConfigureHousehold(Configure<Household>(model, "Households"));
        ConfigureFamilyMember(Configure<FamilyMember>(model, "FamilyMembers"));
        ConfigureEmployment(Configure<EmploymentRecord>(model, "EmploymentRecords"));
        ConfigureSalary(Configure<MonthlySalary>(model, "MonthlySalaries"));
        ConfigureAnnualIncome(Configure<AnnualIncomeSummary>(model, "AnnualIncomeSummaries"));
        var worksheet = Configure<SettlementWorksheet>(model, "SettlementWorksheets");
        worksheet.HasIndex(item => new { item.UserId, item.TaxYear, item.DataKind }).IsUnique();
        worksheet.Property(item => item.Revision).IsConcurrencyToken();
        worksheet.ToTable(table => table.HasCheckConstraint("CK_SettlementWorksheets_DataKind", AllowedValues<DataKind>("DataKind")));

        ConfigureCardExpense(ConfigureExpense<CardExpense>(model, "CardExpenses"));
        ConfigureExpense<MedicalExpense>(model, "MedicalExpenses");
        ConfigureExpense<EducationExpense>(model, "EducationExpenses");
        ConfigureExpense<InsuranceExpense>(model, "InsuranceExpenses");
        ConfigureExpense<PensionContribution>(model, "PensionContributions");
        ConfigureExpense<HousingExpense>(model, "HousingExpenses");
        ConfigureExpense<DonationExpense>(model, "DonationExpenses");

        ConfigureReduction(Configure<TaxReductionRecord>(model, "TaxReductionRecords"));
        ConfigureSimulation(Configure<SimulationScenario>(model, "SimulationScenarios"));
        ConfigureResult(Configure<TaxCalculationResult>(model, "TaxCalculationResults"));
        ConfigureImportHistory(Configure<ImportHistory>(model, "ImportHistories"));
        var changes = Configure<TaxRuleVersionChange>(model, "TaxRuleVersionChanges");
        changes.HasOne<TaxRuleSet>().WithMany().HasForeignKey(item => new { item.TaxYear, item.SelectedVersion })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static EntityTypeBuilder<TRecord> Configure<TRecord>(ModelBuilder model, string tableName)
        where TRecord : class, IAnnualRecord
    {
        var record = model.Entity<TRecord>();
        record.ToTable(tableName);
        record.HasKey(item => item.Id);
        record.Property(item => item.Id).ValueGeneratedNever();
        record.HasOne<TaxYearProfile>().WithMany()
            .HasForeignKey(item => new { item.UserId, item.TaxYear })
            .OnDelete(DeleteBehavior.Restrict);
        return record;
    }

    private static void ConfigureHousehold(EntityTypeBuilder<Household> builder)
    {
        builder.HasAlternateKey(household => new { household.UserId, household.TaxYear, household.Id });
    }

    private static void ConfigureFamilyMember(EntityTypeBuilder<FamilyMember> builder)
    {
        builder.HasAlternateKey(member => new { member.UserId, member.TaxYear, member.Id });
        builder.HasIndex(member => new { member.UserId, member.TaxYear, member.PersonId }).IsUnique();
        builder.HasIndex(member => new
            {
                member.UserId,
                member.TaxYear,
                member.Relationship,
                member.NormalizedDisplayName,
                member.BirthDate,
            })
            .IsUnique()
            .HasFilter("\"BirthDate\" IS NOT NULL");
        builder.HasOne<Household>().WithMany()
            .HasForeignKey(member => new { member.UserId, member.TaxYear, member.HouseholdId })
            .HasPrincipalKey(household => new { household.UserId, household.TaxYear, household.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_FamilyMembers_DisplayName", "length(trim(\"NormalizedDisplayName\")) > 0");
            table.HasCheckConstraint("CK_FamilyMembers_PersonId", "\"PersonId\" <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("CK_FamilyMembers_Eligibility", AllowedValues<EligibilityStatus>("Eligibility"));
            table.HasCheckConstraint("CK_FamilyMembers_Relationship", AllowedValues<FamilyRelationship>("Relationship"));
        });
    }

    private static void ConfigureEmployment(EntityTypeBuilder<EmploymentRecord> builder)
    {
        builder.HasAlternateKey(employment => new { employment.UserId, employment.TaxYear, employment.Id });
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_EmploymentRecords_CompanyName", "length(trim(\"CompanyName\")) > 0");
            table.HasCheckConstraint("CK_EmploymentRecords_Role", AllowedValues<EmploymentRole>("Role"));
            table.HasCheckConstraint("CK_EmploymentRecords_Dates",
                "\"HiredOn\" IS NULL OR \"LeftOn\" IS NULL OR \"HiredOn\" <= \"LeftOn\"");
        });
    }

    private static void ConfigureSalary(EntityTypeBuilder<MonthlySalary> builder)
    {
        builder.ComplexProperty(salary => salary.Amounts).IsRequired();
        builder.HasIndex(salary => new { salary.UserId, salary.TaxYear, salary.EmploymentRecordId, salary.Month, salary.DataKind })
            .IsUnique();
        builder.HasOne<EmploymentRecord>().WithMany()
            .HasForeignKey(salary => new { salary.UserId, salary.TaxYear, salary.EmploymentRecordId })
            .HasPrincipalKey(employment => new { employment.UserId, employment.TaxYear, employment.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_MonthlySalaries_Month", "\"Month\" BETWEEN 1 AND 12");
            table.HasCheckConstraint("CK_MonthlySalaries_DataKind", AllowedValues<DataKind>("DataKind"));
        });
    }

    private static void ConfigureAnnualIncome(EntityTypeBuilder<AnnualIncomeSummary> builder)
    {
        builder.ComplexProperty(summary => summary.Amounts).IsRequired();
        builder.HasIndex(summary => new { summary.UserId, summary.TaxYear, summary.DataKind }).IsUnique();
        builder.ToTable(table =>
            table.HasCheckConstraint("CK_AnnualIncomeSummaries_DataKind", AllowedValues<DataKind>("DataKind")));
    }

    private static EntityTypeBuilder<TExpense> ConfigureExpense<TExpense>(ModelBuilder model, string tableName)
        where TExpense : class, IDeductionExpense
    {
        var builder = Configure<TExpense>(model, tableName);
        builder.HasIndex(expense => new { expense.UserId, expense.TaxYear, expense.DataKind, expense.EvidenceKey })
            .IsUnique()
            .HasFilter("\"EvidenceKey\" IS NOT NULL");
        builder.HasOne<FamilyMember>().WithMany()
            .HasForeignKey(expense => new { expense.UserId, expense.TaxYear, expense.FamilyMemberId })
            .HasPrincipalKey(member => new { member.UserId, member.TaxYear, member.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(table =>
        {
            table.HasCheckConstraint($"CK_{tableName}_DataKind", AllowedValues<DataKind>("DataKind"));
            table.HasCheckConstraint($"CK_{tableName}_Eligibility", AllowedValues<EligibilityStatus>("Eligibility"));
            table.HasCheckConstraint($"CK_{tableName}_EvidenceStatus", AllowedValues<EvidenceStatus>("EvidenceStatus"));
            table.HasCheckConstraint($"CK_{tableName}_EvidenceKey", "\"EvidenceKey\" IS NULL OR length(trim(\"EvidenceKey\")) > 0");
        });
        return builder;
    }

    private static void ConfigureCardExpense(EntityTypeBuilder<CardExpense> builder)
    {
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_CardExpenses_PaymentMethod", AllowedValues<CardPaymentMethod>("PaymentMethod"));
            table.HasCheckConstraint("CK_CardExpenses_SpendingCategory", AllowedValues<CardSpendingCategory>("SpendingCategory"));
            table.HasCheckConstraint("CK_CardExpenses_UserKind", AllowedValues<CardUserKind>("UserKind"));
            table.HasCheckConstraint("CK_CardExpenses_FamilyUser",
                FormattableString.Invariant($"\"UserKind\" <> {(int)CardUserKind.FamilyMember} OR \"FamilyMemberId\" IS NOT NULL"));
        });
    }

    private static void ConfigureReduction(EntityTypeBuilder<TaxReductionRecord> builder)
    {
        builder.HasIndex(reduction => new { reduction.UserId, reduction.TaxYear, reduction.DeductionCode, reduction.DataKind })
            .IsUnique();
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_TaxReductionRecords_DataKind", AllowedValues<DataKind>("DataKind"));
            table.HasCheckConstraint("CK_TaxReductionRecords_Eligibility", AllowedValues<EligibilityStatus>("Eligibility"));
            table.HasCheckConstraint("CK_TaxReductionRecords_EvidenceStatus", AllowedValues<EvidenceStatus>("EvidenceStatus"));
            table.HasCheckConstraint("CK_TaxReductionRecords_DeductionCode", "length(trim(\"DeductionCode\")) > 0");
        });
    }

    private static void ConfigureSimulation(EntityTypeBuilder<SimulationScenario> builder)
    {
        builder.HasAlternateKey(scenario => new { scenario.UserId, scenario.TaxYear, scenario.Id });
    }

    private static void ConfigureResult(EntityTypeBuilder<TaxCalculationResult> builder)
    {
        builder.HasOne<TaxRuleSet>().WithMany()
            .HasForeignKey(result => new { result.TaxYear, result.TaxRuleVersion })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SimulationScenario>().WithMany()
            .HasForeignKey(result => new { result.UserId, result.TaxYear, result.SimulationScenarioId })
            .HasPrincipalKey(scenario => new { scenario.UserId, scenario.TaxYear, scenario.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ToTable(table =>
            table.HasCheckConstraint("CK_TaxCalculationResults_DataKind", AllowedValues<DataKind>("DataKind")));
    }

    private static void ConfigureImportHistory(EntityTypeBuilder<ImportHistory> builder)
    {
        builder.HasIndex(item => new { item.UserId, item.TaxYear, item.DataKind, item.ContentHash }).IsUnique()
            .HasFilter("\"ReversedAtUtc\" IS NULL AND \"DataKind\" IS NOT NULL AND \"ContentHash\" IS NOT NULL");
        builder.ToTable(table =>
        {
            table.HasCheckConstraint("CK_ImportHistories_Status", AllowedValues<ImportStatus>("Status"));
            table.HasCheckConstraint("CK_ImportHistories_RecordCount", "\"RecordCount\" IS NULL OR \"RecordCount\" >= 0");
        });
    }

    internal static string AllowedValues<TEnum>(string columnName) where TEnum : struct, Enum
    {
        var values = Enum.GetValues<TEnum>().Select(value => Convert.ToInt32(value, CultureInfo.InvariantCulture));
        return $"\"{columnName}\" IN ({string.Join(", ", values)})";
    }
}
