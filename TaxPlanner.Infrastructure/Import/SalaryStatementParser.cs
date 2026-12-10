namespace TaxPlanner.Infrastructure.Import;

public sealed class SalaryStatementParser
{
    public bool Match(IReadOnlyList<string> lines) => lines.Select(line => line.Replace(" ", "", StringComparison.Ordinal))
        .Any(line => line.Contains("급여명세서", StringComparison.Ordinal) || line.Contains("임금명세서", StringComparison.Ordinal));

    public string Notice => "급여명세서를 찾았습니다. 회사별 항목의 과세·비과세 구분을 확인해 월별 급여 행을 추가하세요.";
}
