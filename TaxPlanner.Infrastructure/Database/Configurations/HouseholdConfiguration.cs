using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Database.Configurations;

internal static class HouseholdConfiguration
{
    public static void Configure(ModelBuilder model)
    {
        var members = model.Entity<HouseholdMember>();
        members.ToTable("HouseholdMembers", table => table.HasCheckConstraint("CK_HouseholdMembers_Role",
            "(\"Role\" = 0 AND \"UserId\" = \"OwnerUserId\") OR (\"Role\" = 1 AND \"UserId\" <> \"OwnerUserId\")"));
        members.HasKey(item => new { item.HouseholdId, item.TaxYear, item.UserId });
        members.HasIndex(item => new { item.UserId, item.TaxYear }).IsUnique();
        members.HasIndex(item => new { item.HouseholdId, item.Role }).IsUnique();
        members.HasOne<Household>().WithMany()
            .HasForeignKey(item => new { item.OwnerUserId, item.TaxYear, item.HouseholdId })
            .HasPrincipalKey(item => new { item.UserId, item.TaxYear, item.Id }).OnDelete(DeleteBehavior.Restrict);
        members.HasOne<TaxYearProfile>().WithMany().HasForeignKey(item => new { item.UserId, item.TaxYear })
            .OnDelete(DeleteBehavior.Restrict);

        var dependents = model.Entity<SharedHouseholdDependent>();
        dependents.ToTable("SharedHouseholdDependents", table => table.HasCheckConstraint("CK_SharedHouseholdDependents_DistinctUsers",
            "\"PrimaryUserId\" <> \"SpouseUserId\""));
        dependents.HasKey(item => item.Id);
        dependents.HasIndex(item => new { item.HouseholdId, item.PrimaryFamilyId }).IsUnique();
        dependents.HasIndex(item => new { item.HouseholdId, item.SpouseFamilyId }).IsUnique();
        dependents.HasOne<Household>().WithMany()
            .HasForeignKey(item => new { item.PrimaryUserId, item.TaxYear, item.HouseholdId })
            .HasPrincipalKey(item => new { item.UserId, item.TaxYear, item.Id }).OnDelete(DeleteBehavior.Restrict);
        dependents.HasOne<HouseholdMember>().WithMany()
            .HasForeignKey(item => new { item.HouseholdId, item.TaxYear, item.PrimaryUserId }).OnDelete(DeleteBehavior.Restrict);
        dependents.HasOne<HouseholdMember>().WithMany()
            .HasForeignKey(item => new { item.HouseholdId, item.TaxYear, item.SpouseUserId }).OnDelete(DeleteBehavior.Restrict);
        dependents.HasOne<FamilyMember>().WithMany()
            .HasForeignKey(item => new { item.PrimaryUserId, item.TaxYear, item.PrimaryFamilyId })
            .HasPrincipalKey(item => new { item.UserId, item.TaxYear, item.Id }).OnDelete(DeleteBehavior.Restrict);
        dependents.HasOne<FamilyMember>().WithMany()
            .HasForeignKey(item => new { item.SpouseUserId, item.TaxYear, item.SpouseFamilyId })
            .HasPrincipalKey(item => new { item.UserId, item.TaxYear, item.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
