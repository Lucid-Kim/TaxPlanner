using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Database;

namespace TaxPlanner.Infrastructure.Import;

public sealed record ImportedMonth(Guid? ExistingId, Guid EmploymentId, int Month, SalaryAmounts? Before, SalaryAmounts After);
public sealed record ImportEmployment(Guid Id, string Name, DateOnly? HiredOn, DateOnly? LeftOn, EmploymentRole Role);

public sealed record ImportApplyPlan(TaxYearScope Scope, DataKind Kind, ImportFileFormat Format, string ContentHash,
    int RecordCount, int SelectedCount, Guid? WorksheetRevision, string? WorksheetDocument, IReadOnlyList<ImportedMonth> Months,
    bool RequireNoMonthly, bool CheckAnnualMode, IReadOnlyList<ImportOrigin> Origins,
    IReadOnlyList<ImportEmployment> Employments, IReadOnlyList<Guid> FamilyIds);

public sealed record ImportHistoryEntry(Guid Id, ImportFileFormat? Format, int? RecordCount, DateTimeOffset ImportedAtUtc,
    DateTimeOffset? ReversedAtUtc, ImportStatus Status, bool CanUndo, IReadOnlyList<ImportOrigin> Origins);

public sealed class ImportHistoryService(IDbContextFactory<TaxPlannerDbContext> factory)
{
    public async Task<IReadOnlyList<ImportHistoryEntry>> ListAsync(TaxYearScope scope, DataKind kind, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        var rows = await History(db, scope, kind).AsNoTracking().Select(item => new
        {
            item.Id, item.SourceType, item.RecordCount, item.ImportedAtUtc, item.ReversedAtUtc, item.Status, item.Provenance,
            CanUndo = item.ReversedAtUtc == null && item.UndoDocument != null,
        }).ToListAsync(token).ConfigureAwait(false);
        return rows.OrderByDescending(item => item.ImportedAtUtc).Select(item => new ImportHistoryEntry(item.Id,
            Enum.TryParse<ImportFileFormat>(item.SourceType, out var format) ? format : null, item.RecordCount,
            item.ImportedAtUtc, item.ReversedAtUtc, item.Status, item.CanUndo, ReadOrigins(item.Provenance))).ToArray();
    }

    public async Task<bool> IsAppliedAsync(TaxYearScope scope, DataKind kind, string hash, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        return await Applied(db, scope, kind, hash).AnyAsync(token).ConfigureAwait(false);
    }

    public async Task<Guid> ApplyAsync(ImportApplyPlan plan, CancellationToken token = default)
    {
        if (!Enum.IsDefined(plan.Kind) || !Enum.IsDefined(plan.Format) || plan.ContentHash.Length != 64
            || !plan.ContentHash.All(char.IsAsciiHexDigit) || plan.RecordCount < 1 || plan.RecordCount > plan.SelectedCount
            || plan.WorksheetDocument is null && plan.Months.Count == 0)
            throw new TaxDataException("저장할 불러오기 항목을 검토해 주세요.");

        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        if (await Applied(db, plan.Scope, plan.Kind, plan.ContentHash).AnyAsync(token).ConfigureAwait(false))
            throw new TaxDataException("이 사용자·귀속연도·자료 구분에 이미 적용한 파일입니다.");

        if (plan.Employments.Count > 0)
        {
            var ids = plan.Employments.Select(job => job.Id).ToArray();
            var jobs = await Scoped<EmploymentRecord>(db, plan.Scope).Where(job => ids.Contains(job.Id))
                .Select(job => new ImportEmployment(job.Id, job.CompanyName, job.HiredOn, job.LeftOn, job.Role)).ToListAsync(token).ConfigureAwait(false);
            if (!plan.Employments.ToHashSet().SetEquals(jobs)) { throw Updated(); }
        }
        if (plan.FamilyIds.Count > 0 && await Scoped<FamilyMember>(db, plan.Scope).CountAsync(member => plan.FamilyIds.Contains(member.Id), token)
            .ConfigureAwait(false) != plan.FamilyIds.Count) { throw Updated(); }

        var current = await Worksheet(db, plan.Scope, plan.Kind).SingleOrDefaultAsync(token).ConfigureAwait(false);
        if (current?.Revision != plan.WorksheetRevision) { throw Updated(); }
        var months = Months(db, plan.Scope, plan.Kind);
        if (plan.RequireNoMonthly && await months.AnyAsync(token).ConfigureAwait(false)
            || plan.CheckAnnualMode && await Scoped<AnnualIncomeSummary>(db, plan.Scope).AnyAsync(item => item.DataKind == plan.Kind, token).ConfigureAwait(false))
            throw new TaxDataException("기존 월별 또는 연간 급여 자료와 겹칩니다. 자료 범위를 다시 검토해 주세요.");

        var undoMonths = new List<UndoMonth>();
        foreach (var change in plan.Months)
        {
            var row = await months.SingleOrDefaultAsync(item => item.EmploymentRecordId == change.EmploymentId && item.Month == change.Month, token)
                .ConfigureAwait(false);
            if (row?.Id != change.ExistingId || !Same(row?.Amounts, change.Before)) { throw Updated(); }
            if (row is null)
            {
                row = new MonthlySalary { UserId = plan.Scope.UserId, TaxYear = plan.Scope.TaxYear,
                    EmploymentRecordId = change.EmploymentId, Month = change.Month, DataKind = plan.Kind };
                db.MonthlySalaries.Add(row);
            }
            row.Amounts = change.After;
            undoMonths.Add(new(row.Id, change.Before, change.After));
        }

        UndoWorksheet? undoSheet = null;
        if (plan.WorksheetDocument is { } json)
        {
            var previous = current?.Document;
            if (current is null)
            {
                current = new SettlementWorksheet { UserId = plan.Scope.UserId, TaxYear = plan.Scope.TaxYear, DataKind = plan.Kind };
                db.Set<SettlementWorksheet>().Add(current);
            }
            current.Document = json;
            current.Revision = Guid.NewGuid();
            undoSheet = new(current.Id, previous, Hash(json));
        }

        var history = new ImportHistory
        {
            UserId = plan.Scope.UserId, TaxYear = plan.Scope.TaxYear, DataKind = plan.Kind, ContentHash = plan.ContentHash,
            SourceType = plan.Format.ToString(), RecordCount = plan.RecordCount,
            Status = plan.RecordCount == plan.SelectedCount ? ImportStatus.Succeeded : ImportStatus.PartiallySucceeded,
            UndoDocument = JsonSerializer.Serialize(new UndoBatch(1, undoMonths, undoSheet)),
            Provenance = JsonSerializer.Serialize(plan.Origins),
        };
        db.ImportHistories.Add(history);
        await SaveAsync(db, token).ConfigureAwait(false);
        await tx.CommitAsync(token).ConfigureAwait(false);
        return history.Id;
    }

    public async Task UndoAsync(TaxYearScope scope, DataKind kind, Guid id, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        var history = await History(db, scope, kind).SingleOrDefaultAsync(item => item.Id == id, token).ConfigureAwait(false);
        if (history is not { ReversedAtUtc: null, UndoDocument: { } json })
            throw new TaxDataException("현재 사용자와 귀속연도에서 취소할 수 있는 가져오기 이력을 선택해 주세요.");
        if (JsonSerializer.Deserialize<UndoBatch>(json) is not { Version: 1 } undo)
            throw new TaxDataException("이 가져오기 이력의 복구 기록을 확인할 수 없습니다.");

        foreach (var change in undo.Months)
        {
            var row = await Months(db, scope, kind).SingleOrDefaultAsync(item => item.Id == change.Id, token).ConfigureAwait(false);
            if (row is null || !Same(row.Amounts, change.After)) { throw UndoUpdated(); }
            if (change.Before is null) { db.Remove(row); }
            else { row.Amounts = change.Before; }
        }
        if (undo.Worksheet is { } sheet)
        {
            var current = await Worksheet(db, scope, kind).SingleOrDefaultAsync(token).ConfigureAwait(false);
            if (current is null || current.Id != sheet.Id || Hash(current.Document) != sheet.AppliedHash) { throw UndoUpdated(); }
            if (sheet.Before is null) { db.Remove(current); }
            else { current.Document = sheet.Before; current.Revision = Guid.NewGuid(); }
        }

        history.ReversedAtUtc = DateTimeOffset.UtcNow;
        history.UndoDocument = null;
        await SaveAsync(db, token).ConfigureAwait(false);
        await tx.CommitAsync(token).ConfigureAwait(false);
    }

    private static IQueryable<ImportHistory> History(TaxPlannerDbContext db, TaxYearScope scope, DataKind kind) =>
        Scoped<ImportHistory>(db, scope).Where(item => item.DataKind == kind || kind == DataKind.Actual && item.DataKind == null);
    private static IQueryable<ImportHistory> Applied(TaxPlannerDbContext db, TaxYearScope scope, DataKind kind, string hash) =>
        History(db, scope, kind).Where(item => item.ContentHash == hash && item.ReversedAtUtc == null
            && (item.Status == ImportStatus.Succeeded || item.Status == ImportStatus.PartiallySucceeded));
    private static IQueryable<MonthlySalary> Months(TaxPlannerDbContext db, TaxYearScope scope, DataKind kind) =>
        Scoped<MonthlySalary>(db, scope).Where(item => item.DataKind == kind);
    private static IQueryable<SettlementWorksheet> Worksheet(TaxPlannerDbContext db, TaxYearScope scope, DataKind kind) =>
        Scoped<SettlementWorksheet>(db, scope).Where(item => item.DataKind == kind);
    private static IQueryable<T> Scoped<T>(TaxPlannerDbContext db, TaxYearScope scope) where T : class, IAnnualRecord =>
        db.Set<T>().Where(item => item.UserId == scope.UserId && item.TaxYear == scope.TaxYear);

    private static string Hash(string document) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(document)));
    private static IReadOnlyList<ImportOrigin> ReadOrigins(string? json)
    {
        try { return json is null ? [] : JsonSerializer.Deserialize<ImportOrigin[]>(json) ?? []; }
        catch (JsonException) { return []; }
    }
    private static bool Same(SalaryAmounts? left, SalaryAmounts? right) => left is null || right is null ? left == right
        : Values(left) == Values(right);
    private static (decimal?, decimal?, decimal?, decimal?, decimal?, decimal?, decimal?, decimal?, decimal?, decimal?) Values(SalaryAmounts value) =>
        (value.BasicPay, value.Bonus, value.OtherTaxablePay, value.NonTaxablePay, value.NationalPension, value.HealthInsurance,
            value.LongTermCareInsurance, value.EmploymentInsurance, value.WithheldIncomeTax, value.WithheldLocalIncomeTax);

    private static async Task SaveAsync(TaxPlannerDbContext db, CancellationToken token)
    {
        try { await db.SaveChangesAsync(token).ConfigureAwait(false); }
        catch (DbUpdateException) { throw Updated(); }
    }

    private static TaxDataException Updated() => new("미리보기 이후 자료가 변경됐습니다. 기존 값과 다시 비교해 주세요.");
    private static TaxDataException UndoUpdated() => new("가져오기 이후 관련 값이 바뀌어 취소할 수 없습니다. 이후 변경을 확인해 주세요.");

    private sealed record UndoBatch(int Version, IReadOnlyList<UndoMonth> Months, UndoWorksheet? Worksheet);
    private sealed record UndoMonth(Guid Id, SalaryAmounts? Before, SalaryAmounts After);
    private sealed record UndoWorksheet(Guid Id, string? Before, string AppliedHash);
}
