using System.Text.Json;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Interfaces;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Import;

namespace TaxPlanner.App.Services;

public enum ImportRowState { Ready, Duplicate, Conflict, Invalid, Review }
public sealed record ImportRowReview(ImportRowState State, string Reason, string Existing);
public sealed record ImportReview(IReadOnlyList<ImportRowReview> Rows, ImportApplyPlan? Plan, bool DuplicateFile);

public sealed class ImportValidationService(ITaxDataRepository repository, WorksheetStore store,
    ImportMappingService mapping, ImportHistoryService history)
{
    public async Task<ImportReview> ReviewAsync(TaxYearScope scope, DataKind kind, FileImportDocument file,
        IReadOnlyList<ImportSelection> selections, CancellationToken token = default)
    {
        if (await history.IsAppliedAsync(scope, kind, file.ContentHash, token).ConfigureAwait(false))
            return new(selections.Select(_ => new ImportRowReview(ImportRowState.Duplicate, "이 파일을 이미 적용했습니다.", "")).ToArray(), null, true);

        var ownerTask = repository.GetUserAsync(scope.UserId, token);
        var jobsTask = repository.ListAsync<EmploymentRecord>(scope, token);
        var familyTask = repository.ListAsync<FamilyMember>(scope, token);
        var monthsTask = repository.ListAsync<MonthlySalary>(scope, token);
        var yearsTask = repository.ListAsync<AnnualIncomeSummary>(scope, token);
        var sheetTask = store.LoadAsync(scope, kind);
        await Task.WhenAll(ownerTask, jobsTask, familyTask, monthsTask, yearsTask, sheetTask).ConfigureAwait(false);
        var owner = await ownerTask.ConfigureAwait(false) ?? throw new TaxDataException("사용자 프로필을 다시 선택해 주세요.");
        var worksheet = await sheetTask.ConfigureAwait(false);
        var stage = new Stage(worksheet.Document,
            (await monthsTask.ConfigureAwait(false)).Where(row => row.DataKind == kind).ToDictionary(row => (row.EmploymentRecordId, row.Month)),
            (await yearsTask.ConfigureAwait(false)).FirstOrDefault(row => row.DataKind == kind));
        var jobs = await jobsTask.ConfigureAwait(false);
        var family = await familyTask.ConfigureAwait(false);

        var reviews = new List<ImportRowReview>();
        var origins = new List<ImportOrigin>();
        var employments = new HashSet<ImportEmployment>();
        var relatives = new HashSet<Guid>();
        var selectedCount = 0;
        var blocking = false;
        foreach (var selection in selections)
        {
            token.ThrowIfCancellationRequested();
            if (selection.Include) { selectedCount++; }
            ImportRowReview review;
            ImportMapped? mapped = null;
            try
            {
                mapped = mapping.Map(selection.Draft, scope, owner, jobs, family);
                if (selection.Draft.RequiresReview && !selection.SourceConfirmed)
                    review = new(ImportRowState.Review, "원본의 항목과 값을 대조한 뒤 원본 확인을 선택해 주세요.", "");
                else
                    review = mapped.Salary is null ? stage.ReviewEntry(mapped, selection.Include) : stage.ReviewSalary(mapped, selection.Include);
            }
            catch (TaxDataException error) { review = new(ImportRowState.Invalid, error.Message, ""); }
            reviews.Add(review);
            if (!selection.Include) { continue; }
            if (review.State == ImportRowState.Ready)
            {
                origins.Add(selection.Draft.Origin);
                if (mapped?.Job is { } job) { employments.Add(new(job.Id, job.CompanyName, job.HiredOn, job.LeftOn, job.Role)); }
                if (mapped?.Entry?.Reference("family") is Guid member) { relatives.Add(member); }
            }
            else if (review.State != ImportRowState.Duplicate) { blocking = true; }
        }

        var plan = blocking || origins.Count == 0 ? null : new ImportApplyPlan(scope, kind, file.Format, file.ContentHash,
            origins.Count, selectedCount, worksheet.Record?.Revision, stage.SheetChanged ? JsonSerializer.Serialize(stage.Sheet) : null,
            stage.ChangedMonths, stage.AddedAnnual, stage.AddedAnnual || stage.ChangedMonths.Count > 0, origins,
            employments.ToArray(), relatives.ToArray());
        return new(reviews, plan, false);
    }

    private sealed class Stage(WorksheetDocument sheet, IReadOnlyDictionary<(Guid Job, int Month), MonthlySalary> monthly, AnnualIncomeSummary? legacyAnnual)
    {
        private readonly Dictionary<(Guid Job, int Month), ImportedMonth> changedMonths = [];
        public WorksheetDocument Sheet { get; } = sheet;
        public bool SheetChanged { get; private set; }
        public bool AddedAnnual { get; private set; }
        public IReadOnlyList<ImportedMonth> ChangedMonths => changedMonths.Values.ToArray();

        public ImportRowReview ReviewSalary(ImportMapped row, bool selected)
        {
            var job = row.Job!;
            var before = (SalaryAmounts?)null;
            var conflict = false;
            var annual = row.Table.Category == ImportLayout.Annual;
            if (annual)
            {
                before = Sheet.AnnualByJob.GetValueOrDefault(job.Id) ?? legacyAnnual?.Amounts;
                conflict = monthly.Count > 0 || changedMonths.Count > 0 || legacyAnnual is not null;
            }
            else
            {
                var key = (job.Id, row.Month!.Value);
                before = changedMonths.GetValueOrDefault(key)?.After ?? monthly.GetValueOrDefault(key)?.Amounts;
                conflict = Sheet.AnnualPayroll || Sheet.AnnualByJob.Count > 0 || legacyAnnual is not null;
            }

            var existing = DescribeSalary(before);
            if (conflict)
                return new(ImportRowState.Conflict, "기존 월별·연간 급여와 입력 방식이 겹칩니다. 기존 급여 화면에서 범위를 먼저 확인해 주세요.", existing);
            var after = PayrollSheet.Copy(before);
            var changed = false;
            foreach (var field in PayrollSheet.Columns)
            {
                if (field.Get(row.Salary!) is not decimal value) { continue; }
                if (field.Get(after) is decimal old)
                {
                    if (value != old) { return new(ImportRowState.Conflict, $"기존 {field.Label}과 다릅니다. 저장된 값은 보존됩니다.", existing); }
                    continue;
                }
                field.Set(after, value);
                changed = true;
            }
            if (!changed) { return new(ImportRowState.Duplicate, "같은 급여 값이 이미 입력되어 있습니다.", existing); }
            if (selected)
            {
                if (annual)
                {
                    Sheet.AnnualPayroll = Sheet.AnnualPerJob = true;
                    Sheet.AnnualByJob[job.Id] = after;
                    SheetChanged = AddedAnnual = true;
                }
                else
                {
                    var key = (job.Id, Month: row.Month!.Value);
                    var original = monthly.GetValueOrDefault(key);
                    changedMonths[key] = new(original?.Id, job.Id, key.Month, original?.Amounts, after);
                }
            }
            return new(ImportRowState.Ready, $"{job.CompanyName} · 미입력 급여 값만 채웁니다.", existing);
        }

        public ImportRowReview ReviewEntry(ImportMapped row, bool selected)
        {
            var entry = row.Entry!;
            var section = ImportMappingService.Section(row.Table.Category)!;
            var entries = Sheet.List(section.Key);
            var receipt = entry.Text("receipt");
            var matching = section.Single ? entries.ToArray() : entries.Where(other =>
                section.Key == ImportLayout.PreviousTax ? other.Reference("job") == entry.Reference("job")
                : EvidenceMatches(other, entry, receipt, section.Key)).ToArray();
            if (matching.Length > 1)
                return new(ImportRowState.Conflict, "이미 여러 건에 해당하는 증빙입니다. 기존 항목을 확인해 주세요.", "");
            var current = matching.FirstOrDefault();
            var existing = DescribeEntry(current, section);
            if (current is not null)
            {
                var patch = new Dictionary<string, string>(current.Values, StringComparer.Ordinal);
                foreach (var (key, value) in entry.Values)
                {
                    if (patch.TryGetValue(key, out var before) && !Equivalent(section, key, before, value))
                        return new(ImportRowState.Conflict, "같은 공제 항목에 다른 값이 있습니다. 기존 값을 확인해 주세요.", existing);
                    patch.TryAdd(key, value);
                }
                if (patch.Count == current.Values.Count)
                    return new(ImportRowState.Duplicate, "같은 공제 값이 이미 입력되어 있습니다.", existing);
                entry = new EntryData(current.Id, patch);
            }

            if (selected)
            {
                var next = entries.Where(item => item.Id != entry.Id).ToList();
                next.Add(entry);
                Sheet.Sections[section.Key] = next;
                SheetChanged = true;
            }
            var reason = section.NeedsReview && !Sheet.Reviewed.Contains(section.Key)
                ? "입력 화면에서 목록 확인을 완료하면 계산에 반영됩니다." : "공제 입력 화면에 반영할 수 있습니다.";
            return new(ImportRowState.Ready, reason, existing);
        }

        private static bool EvidenceMatches(EntryData other, EntryData entry, string? receipt, string category)
        {
            if (receipt is not null && other.Text("receipt") is { } previous)
                return ImportMappingService.Key(receipt) == ImportMappingService.Key(previous);
            if (entry.Date("date") is DateOnly date && other.Date("date") == date && other.Money("amount") == entry.Money("amount")
                && other.Reference("family") == entry.Reference("family"))
                return category != "card" || other.Text("method") == entry.Text("method");
            if (category is "donations" or "otherIncome")
                return other.Money("amount") == entry.Money("amount") && other.Text("kind") == entry.Text("kind")
                    && other.Text("year") == entry.Text("year") && other.Text("code") == entry.Text("code")
                    && other.Reference("family") == entry.Reference("family");
            return false;
        }

        private static bool Equivalent(EntrySection section, string key, string left, string right) => left == right
            || key == "receipt" && ImportMappingService.Key(left) == ImportMappingService.Key(right)
            || section.Fields.Any(field => field.Key == key && field.Kind == FieldKind.Money)
                && FieldEditor.TryMoney(left, out var a) && FieldEditor.TryMoney(right, out var b) && a == b;

        private static string DescribeSalary(SalaryAmounts? values) => values is null ? "미입력"
            : string.Join(" · ", PayrollSheet.Columns.Where(column => column.Get(values).HasValue)
                .Select(column => $"{column.Label} {WorkspaceViewModel.Money(column.Get(values))}"));

        private static string DescribeEntry(EntryData? entry, EntrySection section) => entry is null ? "미입력"
            : string.Join(" · ", section.Fields.Where(field => entry.Text(field.Key) is not null && field.Kind is not (FieldKind.Job or FieldKind.Family))
                .Select(field => $"{field.Label} {(field.Kind == FieldKind.Money ? WorkspaceViewModel.Money(entry.Money(field.Key)) : entry.Text(field.Key))}"));
    }
}
