using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.Infrastructure.Repositories;

public sealed class HouseholdRepository(IDbContextFactory<TaxPlannerDbContext> factory) : IHouseholdRepository
{
    public async Task<HouseholdRegistration?> GetAsync(TaxYearScope scope, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        return await FindAsync(db, scope, token);
    }

    public async Task SaveAsync(TaxYearScope scope, Guid spouseId, string name, bool ownNoIncome, bool otherNoIncome,
        CancellationToken token = default)
    {
        name = name.Trim();
        if (scope.UserId == spouseId || spouseId == Guid.Empty || name.Length is 0 or > 100)
            throw new TaxDataException("100자 이내의 가구 이름과 서로 다른 두 프로필을 선택해 주세요.");

        await using var db = await factory.CreateDbContextAsync(token);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var existing = await FindAsync(db, scope, token);
        if (existing is not null)
        {
            var isPrimary = existing.Primary.UserId == scope.UserId;
            if ((isPrimary ? existing.Spouse : existing.Primary).UserId != spouseId)
                throw new TaxDataException("이 귀속연도에는 이미 다른 배우자 프로필과 연결되어 있습니다.");
            existing.Household.Name = name;
            (isPrimary ? existing.Primary : existing.Spouse).ConfirmedNoIncome = ownNoIncome;
            (isPrimary ? existing.Spouse : existing.Primary).ConfirmedNoIncome = otherNoIncome;
        }
        else
        {
            var profiles = await db.TaxYearProfiles.CountAsync(item => item.TaxYear == scope.TaxYear
                && (item.UserId == scope.UserId || item.UserId == spouseId), token);
            if (profiles != 2)
                throw new TaxDataException("두 프로필에 같은 귀속연도를 각각 만들어 주세요.");
            if (await db.HouseholdMembers.AnyAsync(item => item.UserId == spouseId && item.TaxYear == scope.TaxYear, token))
                throw new TaxDataException("선택한 배우자는 이 귀속연도에 다른 가구에 연결되어 있습니다.");

            var household = new Household { UserId = scope.UserId, TaxYear = scope.TaxYear, Name = name };
            db.Households.Add(household);
            db.HouseholdMembers.AddRange(CreateMember(scope.UserId, HouseholdRole.Primary, ownNoIncome),
                CreateMember(spouseId, HouseholdRole.Spouse, otherNoIncome));

            HouseholdMember CreateMember(Guid id, HouseholdRole role, bool noIncome) => new()
            {
                HouseholdId = household.Id, OwnerUserId = scope.UserId, TaxYear = scope.TaxYear,
                UserId = id, Role = role, ConfirmedNoIncome = noIncome,
            };
        }
        await SaveChangesAsync(db, token);
        await tx.CommitAsync(token);
    }

    public async Task SaveDependentAsync(TaxYearScope scope, Guid ownFamilyId, Guid otherFamilyId, bool confirmed,
        CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var registration = await RequireAsync(db, scope, token);
        var primary = registration.Primary.UserId;
        var spouse = registration.Spouse.UserId;
        var (firstId, secondId) = primary == scope.UserId ? (ownFamilyId, otherFamilyId) : (otherFamilyId, ownFamilyId);
        var records = await db.FamilyMembers.Where(item => item.TaxYear == scope.TaxYear
            && (item.UserId == primary && item.Id == firstId || item.UserId == spouse && item.Id == secondId)).ToListAsync(token);
        if (records.Count != 2 || records.Any(item => item.Relationship == FamilyRelationship.Spouse)
            || records[0].BirthDate is null || records[0].BirthDate != records[1].BirthDate)
            throw new TaxDataException("각 프로필에서 생년월일이 일치하는 동일 부양가족을 선택해 주세요.");

        var existing = registration.Dependents.SingleOrDefault(item => item.PrimaryFamilyId == firstId && item.SpouseFamilyId == secondId);
        if (existing is not null)
            existing.NoExternalClaimConfirmed = confirmed;
        else
        {
            if (registration.Dependents.Any(item => item.PrimaryFamilyId == firstId || item.SpouseFamilyId == secondId))
                throw new TaxDataException("이미 다른 가족과 연결된 항목입니다.");
            db.SharedHouseholdDependents.Add(new()
            {
                HouseholdId = registration.Household.Id, TaxYear = scope.TaxYear,
                PrimaryUserId = primary, SpouseUserId = spouse, PrimaryFamilyId = firstId, SpouseFamilyId = secondId,
                NoExternalClaimConfirmed = confirmed,
            });
        }
        await SaveChangesAsync(db, token);
        await tx.CommitAsync(token);
    }

    public async Task RemoveDependentAsync(TaxYearScope scope, Guid linkId, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        var registration = await RequireAsync(db, scope, token);
        var link = registration.Dependents.SingleOrDefault(item => item.Id == linkId)
            ?? throw new TaxDataException("이 가구에 등록된 부양가족 연결이 없습니다.");
        db.SharedHouseholdDependents.Remove(link);
        await SaveChangesAsync(db, token);
    }

    public async Task UnlinkAsync(TaxYearScope scope, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        await using var tx = await db.Database.BeginTransactionAsync(token);
        var registration = await RequireAsync(db, scope, token);
        db.SharedHouseholdDependents.RemoveRange(registration.Dependents);
        db.HouseholdMembers.RemoveRange(registration.Primary, registration.Spouse);
        if (!await db.FamilyMembers.AnyAsync(member => member.HouseholdId == registration.Household.Id, token))
            db.Households.Remove(registration.Household);
        await SaveChangesAsync(db, token);
        await tx.CommitAsync(token);
    }

    private static async Task<HouseholdRegistration?> FindAsync(TaxPlannerDbContext db, TaxYearScope scope, CancellationToken token)
    {
        var own = await db.HouseholdMembers.SingleOrDefaultAsync(item => item.UserId == scope.UserId && item.TaxYear == scope.TaxYear, token);
        if (own is null) { return null; }
        var household = await db.Households.SingleAsync(item => item.Id == own.HouseholdId, token);
        var members = await db.HouseholdMembers.Where(item => item.HouseholdId == own.HouseholdId).ToListAsync(token);
        var dependents = await db.SharedHouseholdDependents.Where(item => item.HouseholdId == own.HouseholdId).ToListAsync(token);
        return new(household, members.Single(item => item.Role == HouseholdRole.Primary),
            members.Single(item => item.Role == HouseholdRole.Spouse), dependents);
    }

    private static async Task<HouseholdRegistration> RequireAsync(TaxPlannerDbContext db, TaxYearScope scope, CancellationToken token) =>
        await FindAsync(db, scope, token) ?? throw new TaxDataException("가구를 먼저 저장해 주세요.");

    private static async Task SaveChangesAsync(TaxPlannerDbContext db, CancellationToken token)
    {
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException)
        {
            throw new TaxDataException("가구 연결을 저장하지 못했습니다. 다른 연결이나 삭제된 항목이 있는지 다시 확인해 주세요.");
        }
    }
}
