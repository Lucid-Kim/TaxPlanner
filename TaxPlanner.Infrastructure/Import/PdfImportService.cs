using System.Text.RegularExpressions;
using TaxPlanner.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace TaxPlanner.Infrastructure.Import;

public sealed partial class PdfImportService(HometaxDocumentParser hometax, WithholdingTaxDocumentParser withholding, SalaryStatementParser salary)
{
    public FileImportDocument Read(byte[] bytes, string hash, CancellationToken token = default)
    {
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) { throw new TaxDataException("실제 PDF 파일을 선택해 주세요."); }
        try
        {
            using var document = PdfDocument.Open(bytes);
            if (document.IsEncrypted) { throw Encrypted(); }
            if (document.NumberOfPages > 120) { throw new TaxDataException("PDF는 한 파일에 최대 120쪽까지 불러올 수 있습니다."); }
            var pages = new List<ImportPdfPage>();
            var notices = new HashSet<string>(StringComparer.Ordinal);
            var rows = new List<ImportDraft>();
            foreach (var page in document.GetPages())
            {
                token.ThrowIfCancellationRequested();
                if (page.Letters.Count > 30_000) { throw new TaxDataException("한 쪽의 PDF 텍스트가 허용 범위를 넘습니다."); }
                var text = new PositionedPdfPage(page.Number, page.Width, page.Height,
                    page.Letters.Select(letter => new PdfGlyph(letter.Value,
                        (letter.BoundingBox.Left + letter.BoundingBox.Right) / 2,
                        page.Height - (letter.BoundingBox.Top + letter.BoundingBox.Bottom) / 2,
                        page.Height - letter.StartBaseLine.Y)).ToArray());
                var lines = RedactNationalNumber(string.Join('\n', text.GetLines())).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                pages.Add(new(page.Number, lines));
                if (lines.Length == 0)
                {
                    notices.Add("텍스트가 없는 PDF 페이지가 있습니다. 스캔·이미지 페이지는 OCR을 지원하지 않습니다.");
                    continue;
                }
                if (withholding.Match(text))
                {
                    var extracted = withholding.Read(text);
                    rows.AddRange(extracted);
                    notices.Add(extracted.Count == 0 ? "공식 원천징수 양식을 찾았습니다. 채워진 금액을 확인할 수 없습니다."
                        : "공식 원천징수 양식의 금액 후보입니다. 페이지와 근무지, 기간 및 세액 열을 확인해 주세요.");
                }
                else if (hometax.Match(lines)) { notices.Add(hometax.Notice); }
                else if (salary.Match(lines)) { notices.Add(salary.Notice); }
            }
            if (pages.Count == 0 || notices.Count == 0)
                notices.Add("지원이 검증된 표를 찾지 못했습니다. 추출된 텍스트를 보며 항목을 직접 추가할 수 있습니다.");
            return new(ImportFileFormat.Pdf, hash, rows, notices.ToArray(), pages);
        }
        catch (PdfDocumentEncryptedException) { throw Encrypted(); }
    }

    public static string RedactNationalNumber(string text) => NationalNumber().Replace(text, "[식별번호 숨김]");

    [GeneratedRegex(@"(?<!\d)\d{6}\s*(?:[-‐‑–−]\s*)?(?:\d[\s\u00A0]*){6}\d(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex NationalNumber();

    private static TaxDataException Encrypted() => new("암호화된 PDF입니다. 발급처에서 권한이 있는 암호 없는 사본을 준비해 주세요.");
}

internal sealed record PdfGlyph(string Value, double X, double Top, double Baseline);

internal sealed record PositionedPdfPage(int Number, double Width, double Height, IReadOnlyList<PdfGlyph> Glyphs)
{
    public string Text(double x1, double y1, double x2, double y2) => string.Concat(Glyphs
        .Where(item => item.X >= x1 && item.X < x2 && item.Top >= y1 && item.Top < y2)
        .OrderBy(item => item.X).Select(item => item.Value)).Trim();

    public IEnumerable<string> GetLines() => Glyphs.GroupBy(item => Math.Round(item.Baseline / 2))
        .OrderBy(group => group.Key).Select(group => string.Concat(group.OrderBy(item => item.X).Select(item => item.Value)).Trim());
}
