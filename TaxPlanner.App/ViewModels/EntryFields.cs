using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TaxPlanner.Core.Models;

namespace TaxPlanner.App.ViewModels;

public enum FieldKind { Text, Money, Number, Date, Choice, Family, Job }

public sealed record FieldOption(string Value, string Label);
public sealed record EntryField(string Key, string Label, FieldKind Kind, string Hint = "",
    bool Required = false, IReadOnlyList<FieldOption>? Choices = null, string? DependsOn = null,
    string? ShowWhen = null);
public sealed record EntrySection(string Key, string Label, string Hint, IReadOnlyList<EntryField> Fields,
    bool Single = false, bool NeedsReview = false);

public sealed record EntryData(Guid Id, Dictionary<string, string> Values)
{
    public static EntryData New() => new(Guid.NewGuid(), new());
    public string? Text(string key) => Values.GetValueOrDefault(key);
    public decimal? Money(string key) => decimal.TryParse(Text(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    public int? Number(string key) => int.TryParse(Text(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    public bool? Flag(string key) => bool.TryParse(Text(key), out var value) ? value : null;
    public DateOnly? Date(string key) => DateOnly.TryParseExact(Text(key), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;
    public Guid? Reference(string key) => Guid.TryParse(Text(key), out var value) ? value : null;
    public T? Choice<T>(string key) where T : struct, Enum =>
        Enum.TryParse<T>(Text(key), out var value) && Enum.IsDefined(value) ? value : null;
}

public sealed class WorksheetDocument
{
    public int Version { get; init; } = 1;
    public bool AnnualPayroll { get; set; }
    public bool AnnualPerJob { get; set; }
    public Dictionary<Guid, SalaryAmounts> AnnualByJob { get; init; } = [];
    public Dictionary<string, List<EntryData>> Sections { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> Reviewed { get; init; } = new(StringComparer.Ordinal);

    public IReadOnlyList<EntryData> List(string key) => Sections.TryGetValue(key, out var entries) ? entries : [];
}

public sealed partial class FieldEditor : ObservableObject
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("ko-KR");

    [ObservableProperty] private string? value;
    [ObservableProperty] private string? error;
    [ObservableProperty] private bool visible = true;

    public FieldEditor(EntryField field, string? original, IReadOnlyList<FieldOption>? options)
    {
        Field = field;
        Options = options ?? field.Choices;
        value = field.Kind == FieldKind.Money && TryMoney(original, out var amount) && amount.HasValue
            ? Format(amount.Value) : original;
    }

    public EntryField Field { get; }
    public IReadOnlyList<FieldOption>? Options { get; }
    public bool HasOptions => Options is not null;
    public string Hint => string.IsNullOrEmpty(Field.Hint) ? Field.Kind switch
    {
        FieldKind.Money => "원 단위. 빈칸은 미입력이고 0은 0원으로 저장합니다.",
        FieldKind.Date => "연도-월-일 형식으로 입력합니다. 예 2026-01-01",
        _ => Field.Label,
    } : Field.Hint;

    public bool Normalize(out string? normalized)
    {
        normalized = Visible ? Value?.Trim() : null;
        if (string.IsNullOrEmpty(normalized))
        {
            normalized = null;
            Error = Visible && Field.Required ? "필수 항목입니다." : null;
            return Error is null;
        }

        switch (Field.Kind)
        {
            case FieldKind.Money:
                if (!TryMoney(normalized, out var amount) || !amount.HasValue)
                {
                    Error = "0원 이상의 금액을 입력해 주세요.";
                    return false;
                }

                normalized = amount.Value.ToString(CultureInfo.InvariantCulture);
                break;
            case FieldKind.Number:
                if (!int.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    Error = "0 이상의 정수를 입력해 주세요.";
                    return false;
                }

                normalized = number.ToString(CultureInfo.InvariantCulture);
                break;
            case FieldKind.Date:
                if (!DateOnly.TryParseExact(normalized, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    Error = "날짜를 연도-월-일 형식으로 입력해 주세요.";
                    return false;
                }

                break;
            case FieldKind.Choice:
            case FieldKind.Family:
            case FieldKind.Job:
                var selected = normalized;
                if (Options?.Any(item => item.Value == selected) != true)
                {
                    Error = "목록에서 사용할 수 있는 값을 선택해 주세요.";
                    return false;
                }

                break;
            default:
                if (normalized.Length > 400)
                {
                    Error = "400자 이내로 입력해 주세요.";
                    return false;
                }

                break;
        }

        Error = null;
        return true;
    }

    public void FormatMoney()
    {
        if (Field.Kind == FieldKind.Money && TryMoney(Value, out var amount) && amount.HasValue)
        {
            Value = Format(amount.Value);
        }
    }

    public static string Format(decimal amount) => amount.ToString("#,0.############################", Culture);

    public static bool TryMoney(string? text, out decimal? amount)
    {
        amount = null;
        if (string.IsNullOrWhiteSpace(text)) { return true; }
        var value = text.Trim();
        var parts = value.Split('.');
        if (parts.Length > 2 || parts[0].Length == 0 || (parts.Length == 2 && (parts[1].Length == 0 || !parts[1].All(char.IsAsciiDigit))))
        {
            return false;
        }

        var groups = parts[0].Split(',');
        if (groups.Any(group => group.Length == 0 || !group.All(char.IsAsciiDigit))
            || groups.Length > 1 && (groups[0].Length > 3 || groups.Skip(1).Any(group => group.Length != 3)))
        {
            return false;
        }

        var exact = value.Replace(",", string.Empty, StringComparison.Ordinal);
        if (!decimal.TryParse(exact, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        var canonical = parts[0].Replace(",", string.Empty, StringComparison.Ordinal).TrimStart('0');
        canonical = canonical.Length == 0 ? "0" : canonical;
        var fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : string.Empty;
        if (fraction.Length > 0) { canonical += "." + fraction; }
        if (parsed.ToString("0.############################", CultureInfo.InvariantCulture) != canonical)
        {
            return false;
        }

        amount = parsed;
        return true;
    }
}
