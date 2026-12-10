using System.Globalization;
using System.Text.RegularExpressions;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Import;

public sealed partial class WithholdingTaxDocumentParser
{
    // 국가법령정보센터 소득세법 시행규칙 별지 제24호서식(1), 2026. 3. 20. 개정 제1쪽, A4 595×841pt.
    internal bool Match(PositionedPdfPage page) => page.Width is >= 594 and <= 596 && page.Height is >= 840 and <= 843
        && Compact(page.Text(26, 37, 215, 49)).Contains("개정2026.3.20.", StringComparison.Ordinal)
        && Compact(page.Text(104, 74, 351, 94)).Contains("근로소득원천징수영수증", StringComparison.Ordinal)
        && Compact(page.Text(47, 612, 168, 631)).Contains("결정세액", StringComparison.Ordinal)
        && Compact(page.Text(75, 676, 171, 692)).Contains("주(현)근무지", StringComparison.Ordinal);

    internal IReadOnlyList<ImportDraft> Read(PositionedPdfPage page)
    {
        var rows = new List<ImportDraft>();
        var common = new Dictionary<string, string>(StringComparer.Ordinal);
        Put("job", page.Text(173, 239, 236, 255));
        Put("user", page.Text(114, 199, 284, 211));
        var years = Year().Matches(Compact(page.Text(173, 270, 236, 287))).Select(match => match.Value).Distinct().ToArray();
        if (years.Length == 1) { Put("year", years[0]); }

        var annual = new Dictionary<string, string>(common, StringComparer.Ordinal);
        AddAmount(annual, "basicPay", 173, 301, 236, 317);
        AddAmount(annual, "bonus", 173, 317, 236, 332);
        AddAmount(annual, "nonTaxable", 173, 568, 236, 583);
        AddAmount(annual, "withheldNational", 251, 676, 331, 692);
        AddAmount(annual, "withheldLocal", 334, 676, 422, 692);
        if (Amount(173, 411, 236, 427) is decimal total && annual.TryGetValue("basicPay", out var basicText))
        {
            var known = decimal.Parse(basicText, CultureInfo.InvariantCulture);
            var hasBonus = annual.TryGetValue("bonus", out var bonusText);
            var bonus = hasBonus ? decimal.Parse(bonusText!, CultureInfo.InvariantCulture) : 0m;
            if (hasBonus && total >= known + bonus) { annual["otherPay"] = (total - known - bonus).ToString(CultureInfo.InvariantCulture); }
            else if (!hasBonus && total == known) { annual["bonus"] = annual["otherPay"] = "0"; }
            else if (total < known + bonus) { annual.Remove("basicPay"); annual.Remove("bonus"); }
        }
        if (annual.Count > common.Count)
            rows.Add(new(ImportLayout.Annual, annual, new($"PDF {page.Number}쪽 · 13~20번 주(현) 급여, 73번 기납부세액", page.Number), true));

        // 해당 영수증을 이전 직장의 자료로 쓰는 경우에만 결정세액을 옮긴다. 이전 근무지 열에 값이 있으면 합산분을 제안하지 않는다.
        if (string.IsNullOrWhiteSpace(page.Text(238, 239, 372, 255)) && string.IsNullOrWhiteSpace(page.Text(238, 411, 372, 427))
            && string.IsNullOrWhiteSpace(page.Text(251, 630, 422, 676)))
        {
            var earlier = new Dictionary<string, string>(common, StringComparer.Ordinal);
            AddAmount(earlier, "national", 251, 614, 331, 630);
            AddAmount(earlier, "local", 334, 614, 422, 630);
            if (earlier.Count > common.Count)
                rows.Add(new(ImportLayout.PreviousTax, earlier, new($"PDF {page.Number}쪽 · 71 결정세액 (종전근무지로 등록할 때)", page.Number), true));
        }
        return rows;

        void Put(string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) { common[key] = PdfImportService.RedactNationalNumber(value); }
        }
        void AddAmount(Dictionary<string, string> values, string key, double left, double top, double right, double bottom)
        {
            if (Amount(left, top, right, bottom) is decimal amount) { values[key] = amount.ToString(CultureInfo.InvariantCulture); }
        }
        decimal? Amount(double left, double top, double right, double bottom)
        {
            var raw = Compact(page.Text(left, top, right, bottom));
            return Won().IsMatch(raw) && decimal.TryParse(raw, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value) ? value : null;
        }
    }

    private static string Compact(string value) => string.Concat(value.Where(character => !char.IsWhiteSpace(character)));

    [GeneratedRegex(@"(?<!\d)(?:19|20)\d{2}(?=[./년-])", RegexOptions.CultureInvariant)]
    private static partial Regex Year();

    [GeneratedRegex(@"^(?:[0-9]+|[0-9]{1,3}(?:,[0-9]{3})+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Won();
}
