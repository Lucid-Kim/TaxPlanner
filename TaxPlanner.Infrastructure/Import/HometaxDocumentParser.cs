namespace TaxPlanner.Infrastructure.Import;

public sealed class HometaxDocumentParser
{
    public bool Match(IReadOnlyList<string> lines) => lines.Any(line =>
        line.Replace(" ", "", StringComparison.Ordinal).Contains("소득·세액공제", StringComparison.Ordinal)
        || line.Replace(" ", "", StringComparison.Ordinal).Contains("연말정산간소화", StringComparison.Ordinal));

    public string Notice => "홈택스 간소화 관련 문서를 찾았습니다. 검증된 자동 매핑이 없어 페이지를 보며 입력하세요. 연간 합계를 거래별 지출로 등록하지 마세요.";
}
