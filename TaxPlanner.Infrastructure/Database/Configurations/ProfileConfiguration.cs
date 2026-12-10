using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;

namespace TaxPlanner.Infrastructure.Database.Configurations;

internal sealed class ProfileConfiguration :
    IEntityTypeConfiguration<UserProfile>,
    IEntityTypeConfiguration<TaxYearProfile>,
    IEntityTypeConfiguration<TaxRuleSet>
{
    public void Configure(EntityTypeBuilder<UserProfile> builder)
    {
        builder.ToTable("UserProfiles", table =>
            table.HasCheckConstraint("CK_UserProfiles_DisplayName", "length(trim(\"DisplayName\")) > 0"));
        builder.HasKey(profile => profile.Id);
        builder.Property(profile => profile.Id).ValueGeneratedNever();
    }

    public void Configure(EntityTypeBuilder<TaxYearProfile> builder)
    {
        builder.ToTable("TaxYearProfiles", table =>
        {
            table.HasCheckConstraint("CK_TaxYearProfiles_TaxYear", "\"TaxYear\" BETWEEN 1 AND 9999");
            table.HasCheckConstraint("CK_TaxYearProfiles_EmploymentType",
                AnnualRecordConfiguration.AllowedValues<EmploymentType>("EmploymentType"));
            table.HasCheckConstraint("CK_TaxYearProfiles_FilingStatus",
                AnnualRecordConfiguration.AllowedValues<TaxFilingStatus>("FilingStatus"));
        });
        builder.HasKey(profile => new { profile.UserId, profile.TaxYear });
        builder.HasOne<UserProfile>().WithMany()
            .HasForeignKey(profile => profile.UserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<TaxRuleSet>().WithMany()
            .HasForeignKey(profile => new { profile.TaxYear, profile.TaxRuleVersion })
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<TaxRuleSet> builder)
    {
        builder.ToTable("TaxRuleSets", table =>
        {
            table.HasCheckConstraint("CK_TaxRuleSets_TaxYear", "\"TaxYear\" BETWEEN 1 AND 9999");
            table.HasCheckConstraint("CK_TaxRuleSets_Version", "length(trim(\"Version\")) > 0");
        });
        builder.HasKey(rule => new { rule.TaxYear, rule.Version });
    }
}
