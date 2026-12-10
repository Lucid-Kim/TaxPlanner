namespace TaxPlanner.Core.Models;

public enum ImportFileFormat { Xlsx, Csv, Pdf, Json }

public sealed record ImportOrigin(string Location, int? PdfPage = null);
public sealed record ImportSourceValue(string Label, string Value);

public sealed record ImportDraft(string Category, IReadOnlyDictionary<string, string> Values, ImportOrigin Origin,
    bool RequiresReview = false, IReadOnlyList<ImportSourceValue>? SourceValues = null);

public sealed record FileImportDocument(ImportFileFormat Format, string ContentHash, IReadOnlyList<ImportDraft> Rows,
    IReadOnlyList<string> Notices, IReadOnlyList<ImportPdfPage>? PdfPages = null);

public sealed record ImportPdfPage(int Number, IReadOnlyList<string> Lines);

public sealed record ImportColumn(string Key, string Label);

public sealed record ImportTable(string Category, string Label, IReadOnlyList<ImportColumn> Columns);

public static class ImportLayout
{
    public const int MaximumRows = 5000;
    public const int MaximumColumns = 75;
    public const string Monthly = "monthly";
    public const string Annual = "annual";
    public const string PreviousTax = "priorTax";

    public static IReadOnlyList<ImportColumn> Context { get; } =
        [new("category", "자료 종류"), new("year", "귀속연도"), new("user", "사용자"), new("job", "근무지"), new("month", "월")];

    public static IReadOnlyList<ImportColumn> Salary { get; } =
    [
        new("basicPay", "기본급"), new("bonus", "상여금"), new("otherPay", "기타 과세급여"), new("nonTaxable", "비과세 급여"),
        new("nationalPension", "국민연금"), new("healthInsurance", "건강보험"), new("longTermCare", "장기요양보험"),
        new("employmentInsurance", "고용보험"), new("withheldNational", "원천징수 소득세"), new("withheldLocal", "원천징수 지방소득세"),
    ];

    private static readonly ImportColumn Date = new("date", "지급일");
    private static readonly ImportColumn Receipt = new("receipt", "증빙 키");
    private static readonly ImportColumn Amount = new("amount", "금액");
    private static readonly ImportColumn Family = new("family", "가족");
    private static readonly ImportColumn Kind = new("kind", "세부 유형");
    private static readonly ImportColumn Eligibility = new("eligible", "자격");

    public static IReadOnlyList<ImportTable> Tables { get; } =
    [
        new(Monthly, "월별 급여", Salary), new(Annual, "연간 급여", Salary),
        new(PreviousTax, "종전근무지 세액", [new("national", "종전 결정소득세"), new("local", "종전 결정지방소득세")]),
        new("card", "카드", [Date, Receipt, Amount, Family, Kind, new("method", "결제수단"), new("categoryUse", "특별 사용처"),
            new("sports", "체육시설 이용분"), new("householdUser", "실제 사용자 확인")]),
        new("insurance", "보험료", [Date, Receipt, Amount, Family, Eligibility, new("special", "장애인전용 보험"), new("householdPayer", "실제 납부자 확인")]),
        new("medical", "의료비", [Date, Receipt, Amount, Family, Kind, Eligibility, new("indemnity", "실손보험금"),
            new("reimbursement", "기타 보전금"), new("birthKey", "출산 식별명"), new("uncapped", "한도 없는 대상"), new("householdPayer", "실제 납부자 확인")]),
        new("education", "교육비", [Date, Receipt, Amount, Family, Kind, Eligibility, new("grade", "연말 학년"), new("householdPayer", "실제 납부자 확인")]),
        new("donations", "기부금", [Receipt, Amount, Family, Kind, Eligibility, new("originYear", "최초 기부연도")]),
        new("pension", "연금계좌", [new("savings", "연금저축·청약 납입액"), new("irp", "IRP"), new("isa", "ISA 이전금"),
            new("within", "ISA 기한 충족"), new("split", "ISA 두 해 납입"), new("prior", "직전 사용액"), new("savingsAccount", "ISA 연금저축 계좌")]),
        new("rent", "월세", [Amount, Eligibility, new("noHome", "무주택 세대"), new("head", "세대주 요건"),
            new("address", "계약자·주소 확인"), new("size", "면적·가격 요건"), new("card", "카드 공제 포함"), new("receipts", "관련 카드 증빙 키"),
            new("separate", "분리 거주 특례"), new("spouse", "배우자 사용 한도")]),
        new("housing", "주택청약", [new("savings", "연금저축·청약 납입액"), new("proof", "적격 증빙 확인")]),
        new("rental", "임차차입금", [Amount]), new("mortgage", "장기주택대출", [Amount]),
        new("publicPension", "기타 공적연금", [Amount]),
        new("otherIncome", "기타 소득공제", [new("code", "공제 코드"), Amount, Eligibility]),
    ];

    public static ImportTable? Find(string? category) => Tables.FirstOrDefault(table =>
        string.Equals(category?.Trim(), table.Category, StringComparison.OrdinalIgnoreCase) || category?.Trim() == table.Label);
}
