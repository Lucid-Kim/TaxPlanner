using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Database;

public sealed class TaxYearService(IDbContextFactory<TaxPlannerDbContext> factory)
{
    public async Task CreateAsync(Guid userId, int year, int? copyFrom = null, CancellationToken token = default)
    {
        if (userId == Guid.Empty || year is < 1900 or > 9998 || copyFrom >= year)
            throw new TaxDataException("사용자와 대상 귀속연도, 그보다 앞선 복사 기준을 확인해 주세요.");
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        if (!await db.UserProfiles.AnyAsync(profile => profile.Id == userId, token).ConfigureAwait(false))
            throw new TaxDataException("현재 사용자 프로필을 확인해 주세요.");
        if (await db.TaxYearProfiles.AnyAsync(item => item.UserId == userId && item.TaxYear == year, token).ConfigureAwait(false))
            throw new TaxDataException("이미 만든 귀속연도입니다.");
        var previous = copyFrom is null ? null : await db.TaxYearProfiles
            .SingleOrDefaultAsync(item => item.UserId == userId && item.TaxYear == copyFrom, token).ConfigureAwait(false)
            ?? throw new TaxDataException("복사할 이전 귀속연도가 없습니다.");

        db.TaxYearProfiles.Add(new TaxYearProfile { UserId = userId, TaxYear = year,
            IsResident = previous?.IsResident, EmploymentType = previous?.EmploymentType ?? EmploymentType.Unknown });
        if (previous is not null)
        {
            var family = await db.FamilyMembers.Where(row => row.UserId == userId && row.TaxYear == copyFrom).ToListAsync(token).ConfigureAwait(false);
            db.FamilyMembers.AddRange(family.Select(row => new FamilyMember
            {
                UserId = userId, TaxYear = year, PersonId = row.PersonId, DisplayName = row.DisplayName,
                Relationship = row.Relationship, BirthDate = row.BirthDate, Eligibility = EligibilityStatus.Unknown,
            }));
        }
        try { await db.SaveChangesAsync(token).ConfigureAwait(false); }
        catch (DbUpdateException) { throw new TaxDataException("새 귀속연도와 복사한 기본정보를 저장하지 못했습니다."); }
        await tx.CommitAsync(token).ConfigureAwait(false);
    }
}
