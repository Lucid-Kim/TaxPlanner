using System.Globalization;
using System.Text;
using TaxPlanner.App.ViewModels;
using TaxPlanner.Core.Enums;
using TaxPlanner.Core.Models;
using TaxPlanner.Infrastructure.Import;

namespace TaxPlanner.App.Services;

public sealed record ImportSelection(ImportDraft Draft, bool Include, bool SourceConfirmed);

internal sealed record ImportMapped(ImportTable Table, EmploymentRecord? Job, int? Month, SalaryAmounts? Salary, EntryData? Entry);

public sealed class ImportMappingService
{
    public static EntrySection? Section(string category) => SettlementSections.ForPage("소득공제")
        .Concat(SettlementSections.ForPage("세액공제")).Append(SettlementSections.PriorEmployer).FirstOrDefault(item => item.Key == category);

    public static IReadOnlyList<ImportColumn> EditableColumns(ImportTable table)
    {
        var scoped = ImportLayout.Context.Where(column => column.Key switch
        {
            "category" => false, "job" => table.Category is ImportLayout.Monthly or ImportLayout.Annual or ImportLayout.PreviousTax,
            "month" => table.Category == ImportLayout.Monthly, _ => true,
        });
        var extra = Section(table.Category)?.Fields.Where(field => !table.Columns.Any(column => EntryKey(column.Key) == field.Key)
            && field.Key != "job").Select(field => new ImportColumn(field.Key, field.Label)) ?? [];
        return [.. scoped, .. table.Columns, .. extra];
    }

    internal ImportMapped Map(ImportDraft draft, TaxYearScope scope, UserProfile owner,
        IReadOnlyList<EmploymentRecord> jobs, IReadOnlyList<FamilyMember> family)
    {
        var table = ImportLayout.Find(draft.Category) ?? throw new TaxDataException("자료 종류를 지정해 주세요.");
        var values = draft.Values;
        if (values.Values.Any(value => value.Length > 400)) { throw new TaxDataException("한 입력 칸에 400자까지 입력할 수 있습니다."); }
        if (Text("user") is { } user && Key(user) != Key(owner.DisplayName))
            throw new TaxDataException("파일의 사용자 이름이 현재 프로필과 다릅니다.");
        if (Text("year") is { } year && (!int.TryParse(year, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed != scope.TaxYear))
            throw new TaxDataException("파일의 귀속연도가 현재 열린 연도와 다릅니다.");
        if (Text("date") is { } rawDate && DateOnly.TryParse(rawDate, CultureInfo.GetCultureInfo("ko-KR"), DateTimeStyles.None, out var paid)
            && paid.Year != scope.TaxYear)
            throw new TaxDataException("지급일이 현재 열린 귀속연도에 속하지 않습니다.");

        EmploymentRecord? job = null;
        if (table.Category is ImportLayout.Monthly or ImportLayout.Annual or ImportLayout.PreviousTax)
        {
            var employer = Text("job");
            var match = employer is null ? jobs.ToArray() : jobs.Where(item => Matches(employer, item.Id, item.CompanyName)).ToArray();
            if (match.Length != 1) { throw new TaxDataException("현재 프로필에 등록된 근무지를 정확히 지정해 주세요."); }
            job = match[0];
            if (table.Category == ImportLayout.PreviousTax && job.Role != EmploymentRole.Former)
                throw new TaxDataException("결정세액은 종전근무지로 등록한 근무지에만 적용할 수 있습니다.");
        }

        if (table.Category is ImportLayout.Monthly or ImportLayout.Annual)
        {
            int? month = null;
            if (table.Category == ImportLayout.Monthly)
            {
                if (!int.TryParse(Text("month")?.TrimEnd('월'), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < 1 or > 12)
                    throw new TaxDataException("급여 월은 1월부터 12월 중 하나로 입력해 주세요.");
                var first = new DateOnly(scope.TaxYear, value, 1);
                if (job!.HiredOn >= first.AddMonths(1) || job.LeftOn < first)
                    throw new TaxDataException("급여 월이 선택한 근무지의 근로기간을 벗어납니다.");
                month = value;
            }
            var result = new SalaryAmounts();
            for (var index = 0; index < ImportLayout.Salary.Count; index++)
            {
                var column = ImportLayout.Salary[index];
                if (!FieldEditor.TryMoney(Text(column.Key), out var amount)) { throw new TaxDataException($"{column.Label}에 0원 이상의 금액을 입력해 주세요."); }
                PayrollSheet.Columns[index].Set(result, amount);
            }
            if (!PayrollSheet.HasValues(result)) { throw new TaxDataException("급여 또는 원천징수액을 한 항목 이상 입력해 주세요."); }
            return new(table, job, month, result, null);
        }

        var section = Section(table.Category) ?? throw new TaxDataException("지원하는 공제 항목을 선택해 주세요.");
        var normalized = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var spec in section.Fields)
        {
            var input = Text(ImportKey(spec.Key, table.Category));
            switch (spec.Kind)
            {
                case FieldKind.Job:
                    input = job?.Id.ToString();
                    break;
                case FieldKind.Family when input is not null:
                    var matches = family.Where(member => Matches(input, member.Id, member.DisplayName)).ToArray();
                    if (matches.Length != 1) { throw new TaxDataException("현재 프로필에 등록된 가족을 정확히 지정해 주세요."); }
                    input = matches[0].Id.ToString();
                    break;
                case FieldKind.Choice when input is not null:
                    input = spec.Choices?.FirstOrDefault(option => Key(option.Value) == Key(input) || Key(option.Label) == Key(input))?.Value
                        ?? throw new TaxDataException($"{spec.Label}의 지원 값을 확인해 주세요.");
                    break;
                case FieldKind.Date when input is not null:
                    if (!DateOnly.TryParse(input, CultureInfo.GetCultureInfo("ko-KR"), DateTimeStyles.None, out var date))
                        throw new TaxDataException($"{spec.Label}의 날짜가 올바르지 않습니다.");
                    input = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    break;
            }
            var editor = new FieldEditor(spec, input, null);
            if (!editor.Normalize(out var value)) { throw new TaxDataException($"{spec.Label} · {editor.Error}"); }
            if (value is not null) { normalized[spec.Key] = spec.Kind == FieldKind.Text ? PdfImportService.RedactNationalNumber(value) : value; }
        }
        var entry = new EntryData(Guid.NewGuid(), normalized);
        if (!section.Fields.Where(field => field.Kind == FieldKind.Money).Any(field => entry.Money(field.Key).HasValue))
            throw new TaxDataException("불러올 금액을 한 항목 이상 입력해 주세요. 빈칸은 미입력입니다.");
        if (table.Category is "card" or "medical" or "insurance" or "education" && entry.Date("date") is null)
            throw new TaxDataException("증빙의 거래·지급일을 입력해 주세요. 연간 합계는 거래 한 건으로 등록할 수 없습니다.");
        if (table.Category == "card" && (entry.Choice<CardPaymentMethod>("method") is null or CardPaymentMethod.Unknown
            || entry.Choice<CardSpendingCategory>("category") is null or CardSpendingCategory.Unknown
            || entry.Choice<CardPurchaseKind>("kind") is null or CardPurchaseKind.Unknown))
            throw new TaxDataException("결제수단, 사용처와 지출 유형을 각각 확인해 주세요.");
        if (table.Category == "medical" && entry.Money("indemnity") + entry.Money("reimbursement") > entry.Money("amount"))
            throw new TaxDataException("의료비 보전액의 합계가 입력 금액을 초과합니다.");
        if (table.Category == "donations" && (entry.Number("year") is not int origin || origin < 1900 || origin > scope.TaxYear))
            throw new TaxDataException("기부금의 최초 기부연도를 확인해 주세요.");
        return new(table, job, null, null, entry);

        string? Text(string key) => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    internal static string ImportKey(string entryKey, string category) => (category, entryKey) switch
    {
        ("card", "category") => "categoryUse", ("donations", "year") => "originYear", _ => entryKey,
    };

    private static string EntryKey(string column) => column switch { "categoryUse" => "category", "originYear" => "year", _ => column };

    private static bool Matches(string source, Guid id, string label) => Guid.TryParse(source, out var parsed) ? id == parsed : Key(source) == Key(label);

    internal static string Key(string value) => string.Concat(value.Normalize(NormalizationForm.FormKC).Where(character => !char.IsWhiteSpace(character)))
        .ToUpperInvariant();
}
