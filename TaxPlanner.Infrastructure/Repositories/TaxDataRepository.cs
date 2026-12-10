using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Core.Rules;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.Infrastructure.Repositories;

public sealed partial class TaxDataRepository(IDbContextFactory<TaxPlannerDbContext> factory) : ITaxDataRepository, IPayrollEditor
{
    public async Task<IReadOnlyList<UserProfile>> ListUsersAsync(CancellationToken cancellationToken = default)
    {
        await using var db = factory.CreateDbContext();
        return await db.Set<UserProfile>().AsNoTracking().OrderBy(profile => profile.DisplayName)
            .ThenBy(profile => profile.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<UserProfile?> GetUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);
        await using var db = factory.CreateDbContext();
        return await db.Set<UserProfile>().AsNoTracking()
            .SingleOrDefaultAsync(profile => profile.Id == userId, cancellationToken).ConfigureAwait(false);
    }

    public Task SaveUserAsync(UserProfile profile, CancellationToken cancellationToken = default)
    {
        ValidateUserId(profile.Id);
        if (string.IsNullOrWhiteSpace(profile.DisplayName))
        {
            throw new TaxDataException("사용자의 표시 이름을 입력해 주세요.");
        }

        return SaveByKeyAsync(profile, [profile.Id], cancellationToken);
    }

    public Task<bool> DeleteUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);
        return WriteAsync((db, token) => RemoveAsync(db, db.Set<UserProfile>().Where(profile => profile.Id == userId), token),
            cancellationToken);
    }

    public async Task<IReadOnlyList<TaxYearProfile>> ListYearsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);
        await using var db = factory.CreateDbContext();
        return await db.Set<TaxYearProfile>().AsNoTracking().Where(profile => profile.UserId == userId)
            .OrderByDescending(profile => profile.TaxYear).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaxYearProfile?> GetYearAsync(TaxYearScope scope, CancellationToken cancellationToken = default)
    {
        ValidateScope(scope);
        await using var db = factory.CreateDbContext();
        return await Years(db, scope).AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task SaveYearAsync(TaxYearScope scope, TaxYearProfile profile, CancellationToken cancellationToken = default)
    {
        ValidateScope(scope);
        if (profile.UserId != scope.UserId || profile.TaxYear != scope.TaxYear)
        {
            throw OutsideScope();
        }

        return SaveByKeyAsync(profile, [scope.UserId, scope.TaxYear], cancellationToken);
    }

    public Task<bool> DeleteYearAsync(TaxYearScope scope, CancellationToken cancellationToken = default)
    {
        ValidateScope(scope);
        return WriteAsync((db, token) => RemoveAsync(db, Years(db, scope), token), cancellationToken);
    }

    public async Task<IReadOnlyList<TaxRuleSet>> ListRuleSetsAsync(int taxYear, CancellationToken cancellationToken = default)
    {
        ValidateTaxYear(taxYear);
        await using var db = factory.CreateDbContext();
        return await db.Set<TaxRuleSet>().AsNoTracking().Where(ruleSet => ruleSet.TaxYear == taxYear)
            .OrderBy(ruleSet => ruleSet.Version).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaxRuleSet?> GetRuleSetAsync(int taxYear, string version, CancellationToken cancellationToken = default)
    {
        ValidateRuleSetKey(taxYear, version);
        await using var db = factory.CreateDbContext();
        return await RuleSets(db, taxYear, version).AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task SaveRuleSetAsync(TaxRuleSet ruleSet, CancellationToken cancellationToken = default)
    {
        ValidateRuleSetKey(ruleSet.TaxYear, ruleSet.Version);
        ValidateJsonObject(ruleSet.JsonContent);
        return WriteAsync(async (db, token) =>
        {
            var existing = await RuleSets(db, ruleSet.TaxYear, ruleSet.Version)
                .SingleOrDefaultAsync(token).ConfigureAwait(false);
            if (existing is null)
            {
                db.Set<TaxRuleSet>().Add(ruleSet);
            }
            else
            {
                if (!string.Equals(existing.JsonContent, ruleSet.JsonContent, StringComparison.Ordinal))
                {
                    throw new TaxDataException("세법 설정을 변경하려면 새 버전으로 저장해 주세요.");
                }

                existing.SourceReference = ruleSet.SourceReference;
            }

            return true;
        }, cancellationToken);
    }

    public Task<bool> DeleteRuleSetAsync(int taxYear, string version, CancellationToken cancellationToken = default)
    {
        ValidateRuleSetKey(taxYear, version);
        return WriteAsync((db, token) => RemoveAsync(db, RuleSets(db, taxYear, version), token), cancellationToken);
    }

    public async Task<IReadOnlyList<T>> ListAsync<T>(TaxYearScope scope, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord
    {
        ValidateScope(scope);
        await using var db = factory.CreateDbContext();
        return await Records<T>(db, scope).AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<T?> GetAsync<T>(TaxYearScope scope, Guid id, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord
    {
        ValidateScope(scope);
        await using var db = factory.CreateDbContext();
        return await Records<T>(db, scope).AsNoTracking().SingleOrDefaultAsync(record => record.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task AddAsync<T>(TaxYearScope scope, T record, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord =>
        AddRangeAsync(scope, [record], cancellationToken);

    public Task AddRangeAsync<T>(TaxYearScope scope, IReadOnlyCollection<T> records, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord
    {
        ValidateScope(scope);
        var ids = new HashSet<Guid>();
        foreach (var record in records)
        {
            ValidateRecord(scope, record);
            if (!ids.Add(record.Id))
            {
                throw new TaxDataException("일괄 저장 목록에 동일한 기록 ID가 있습니다.");
            }
        }

        return WriteAsync((db, _) =>
        {
            db.Set<T>().AddRange(records);
            return Task.FromResult(true);
        }, cancellationToken);
    }

    public Task<bool> UpdateAsync<T>(TaxYearScope scope, T record, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord
    {
        ValidateScope(scope);
        ValidateRecord(scope, record);
        return WriteAsync(async (db, token) =>
        {
            if (record is SettlementWorksheet worksheet)
            {
                var existingWorksheet = await Records<SettlementWorksheet>(db, scope)
                    .SingleOrDefaultAsync(item => item.Id == worksheet.Id, token).ConfigureAwait(false);
                if (existingWorksheet is null || existingWorksheet.DataKind != worksheet.DataKind)
                {
                    return false;
                }

                if (existingWorksheet.Revision != worksheet.Revision)
                {
                    throw new TaxDataException("다른 창에서 이 공제 자료를 변경했습니다. 다시 열어 변경 내용을 확인해 주세요.");
                }

                existingWorksheet.Document = worksheet.Document;
                existingWorksheet.Revision = Guid.NewGuid();
                return true;
            }

            if (!await Records<T>(db, scope).AnyAsync(existing => existing.Id == record.Id, token).ConfigureAwait(false))
            {
                return false;
            }

            db.Entry(record).State = EntityState.Modified;
            return true;
        }, cancellationToken);
    }

    public Task<bool> DeleteAsync<T>(TaxYearScope scope, Guid id, CancellationToken cancellationToken = default)
        where T : class, IAnnualRecord
    {
        ValidateScope(scope);
        return WriteAsync((db, token) => RemoveAsync(db, Records<T>(db, scope).Where(record => record.Id == id), token),
            cancellationToken);
    }

    private Task SaveByKeyAsync<T>(T record, object?[] key, CancellationToken cancellationToken) where T : class =>
        WriteAsync(async (db, token) =>
        {
            var set = db.Set<T>();
            var existing = await set.FindAsync(key, token).ConfigureAwait(false);
            if (existing is null)
            {
                set.Add(record);
            }
            else
            {
                db.Entry(existing).CurrentValues.SetValues(record);
            }

            return true;
        }, cancellationToken);

    private async Task<TResult> WriteAsync<TResult>(
        Func<TaxPlannerDbContext, CancellationToken, Task<TResult>> write,
        CancellationToken cancellationToken)
    {
        await using var db = factory.CreateDbContext();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var result = await write(db, cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19 } sqlite)
        {
            throw new TaxDataException(sqlite.SqliteExtendedErrorCode switch
            {
                1555 or 2067 => "같은 범위에 동일한 기록이 이미 있습니다.",
                787 or 1811 => "연결된 기록의 사용자 또는 귀속연도를 확인해 주세요. 다른 기록에서 사용 중인 항목은 삭제할 수 없습니다.",
                _ => "저장할 항목의 필수 값과 입력 범위를 확인해 주세요.",
            });
        }
    }

    private static async Task<bool> RemoveAsync<T>(TaxPlannerDbContext db, IQueryable<T> query, CancellationToken token)
        where T : class
    {
        var record = await query.SingleOrDefaultAsync(token).ConfigureAwait(false);
        if (record is null)
        {
            return false;
        }

        db.Remove(record);
        return true;
    }

    private static IQueryable<TaxYearProfile> Years(TaxPlannerDbContext db, TaxYearScope scope) =>
        db.Set<TaxYearProfile>().Where(profile => profile.UserId == scope.UserId && profile.TaxYear == scope.TaxYear);

    private static IQueryable<TaxRuleSet> RuleSets(TaxPlannerDbContext db, int taxYear, string version) =>
        db.Set<TaxRuleSet>().Where(ruleSet => ruleSet.TaxYear == taxYear && ruleSet.Version == version);

    private static IQueryable<T> Records<T>(TaxPlannerDbContext db, TaxYearScope scope) where T : class, IAnnualRecord =>
        db.Set<T>().Where(record => record.UserId == scope.UserId && record.TaxYear == scope.TaxYear);

    private static void ValidateRecord(TaxYearScope scope, IAnnualRecord record)
    {
        if (record.UserId != scope.UserId || record.TaxYear != scope.TaxYear)
        {
            throw OutsideScope();
        }

        if (record.Id == Guid.Empty)
        {
            throw new TaxDataException("기록 ID가 필요합니다.");
        }

        if (record is IDeductionExpense expense)
        {
            expense.EvidenceKey = string.IsNullOrWhiteSpace(expense.EvidenceKey)
                ? null
                : NormalizeKey(expense.EvidenceKey);
        }

        switch (record)
        {
            case FamilyMember { PersonId: var personId } when personId == Guid.Empty:
                throw new TaxDataException("가족 구성원의 인물 ID가 필요합니다.");
            case TaxReductionRecord reduction:
                if (string.IsNullOrWhiteSpace(reduction.DeductionCode))
                {
                    throw new TaxDataException("공제 항목 코드를 입력해 주세요.");
                }

                reduction.DeductionCode = NormalizeKey(reduction.DeductionCode);
                break;
            case CardExpense { UserKind: CardUserKind.FamilyMember, FamilyMemberId: null }:
                throw new TaxDataException("카드를 실제로 사용한 가족 구성원을 선택해 주세요.");
            case CardExpense { UserKind: CardUserKind.User, FamilyMemberId: not null }:
                throw new TaxDataException("카드 사용자가 본인이면 가족 구성원 연결을 해제해 주세요.");
        }
    }

    private static string NormalizeKey(string value) => value.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant().Trim();

    private static void ValidateScope(TaxYearScope scope)
    {
        ValidateUserId(scope.UserId);
        ValidateTaxYear(scope.TaxYear);
    }

    private static void ValidateUserId(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new TaxDataException("사용자를 선택해 주세요.");
        }
    }

    private static void ValidateTaxYear(int taxYear)
    {
        if (taxYear is < 1 or > 9999)
        {
            throw new TaxDataException("귀속연도는 1년부터 9999년까지 입력해 주세요.");
        }
    }

    private static void ValidateRuleSetKey(int taxYear, string version)
    {
        ValidateTaxYear(taxYear);
        if (string.IsNullOrWhiteSpace(version))
        {
            throw new TaxDataException("세법 버전을 입력해 주세요.");
        }
    }

    private static void ValidateJsonObject(string? content)
    {
        if (content is not null)
        {
            try
            {
                using var document = JsonDocument.Parse(content);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return;
                }
            }
            catch (JsonException)
            {
                // 손상된 설정 내용은 오류 메시지에 전달하지 않는다.
            }
        }

        throw new TaxDataException("세법 설정을 JSON 객체로 입력해 주세요.");
    }

    private static TaxDataException OutsideScope() =>
        new("현재 사용자와 귀속연도의 기록만 변경할 수 있습니다.");
}
