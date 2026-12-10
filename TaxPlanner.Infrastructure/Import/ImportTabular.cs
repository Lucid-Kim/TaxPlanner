using System.Text;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Import;

internal static class ImportTabular
{
    private static readonly IReadOnlyDictionary<string, string> Columns = ImportLayout.Context.Concat(ImportLayout.Tables.SelectMany(table => table.Columns))
        .SelectMany(column => new[] { (Name: Key(column.Key), column.Key), (Name: Key(column.Label), column.Key) })
        .Distinct().ToDictionary(pair => pair.Name, pair => pair.Key);

    public static string? Column(string value) => Columns.GetValueOrDefault(Key(value)) ?? Key(value) switch
    {
        "귀속년도" or "년도" or "연도" => "year", "지급월" or "귀속월" => "month", "사원명" or "성명" => "user",
        "회사" or "회사명" or "사업장" => "job", "원천징수세액" or "소득세" => "withheldNational", "지방소득세" => "withheldLocal",
        "건강보험료" => "healthInsurance", "장기요양보험료" => "longTermCare", "고용보험료" => "employmentInsurance",
        "거래일" or "사용일" or "납입일" => "date", "증빙번호" or "거래번호" => "receipt", "공제대상금액" or "사용금액" => "amount", _ => null,
    };

    public static string?[]? Header(IReadOnlyList<string> values, string? defaultCategory)
    {
        var columns = values.Select(Column).ToArray();
        var supplied = columns.OfType<string>().ToArray();
        if (supplied.Length == 0 || !(defaultCategory is not null || supplied.Contains("category")
            || supplied.Contains("month") && ImportLayout.Salary.Any(item => supplied.Contains(item.Key)))) { return null; }
        if (supplied.Distinct(StringComparer.Ordinal).Count() != supplied.Length)
            throw new TaxDataException("파일에 같은 의미의 열 머리글이 반복되어 있습니다.");
        return columns;
    }

    public static ImportDraft? Row(string?[] columns, IReadOnlyList<string> data, string? defaultCategory, string location,
        IReadOnlyList<string>? customHeader = null)
    {
        if (data.All(string.IsNullOrWhiteSpace)) { return null; }
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < Math.Min(columns.Length, data.Count); index++)
            if (columns[index] is { } name && !string.IsNullOrWhiteSpace(data[index]))
                fields[name] = SafeText(data[index], name);

        var category = fields.GetValueOrDefault("category") ?? defaultCategory
            ?? (fields.ContainsKey("month") ? ImportLayout.Monthly : "");
        fields.Remove("category");
        if (!fields.ContainsKey("year") && fields.TryGetValue("date", out var dateText)
            && DateOnly.TryParse(dateText, System.Globalization.CultureInfo.GetCultureInfo("ko-KR"), out var date))
            fields["year"] = date.Year.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var original = customHeader is null ? null : customHeader.Select((label, index) => new ImportSourceValue(SafeText(label),
            SafeText(data[index], columns[index] ?? ""))).Where(item => item.Value.Length > 0).ToArray();
        return new(ImportLayout.Find(category)?.Category ?? category, fields, new(location), customHeader is not null, original);
    }

    public static string SafeText(string value, string key = "")
    {
        value = value.Trim();
        if (value.Length > 400) { throw new TaxDataException("입력 칸에 400자를 넘는 값이 있습니다."); }
        return key.Length == 0 || key is "user" or "job" or "family" or "receipt" or "receipts" or "birthKey" or "code"
            ? PdfImportService.RedactNationalNumber(value) : value;
    }

    private static string Key(string value) => string.Concat(value.Trim().TrimStart('\ufeff').Normalize(NormalizationForm.FormKC)
        .Where(character => !char.IsWhiteSpace(character) && character is not '_' and not '-')).ToLowerInvariant();
}
