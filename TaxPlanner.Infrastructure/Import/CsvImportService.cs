using System.Text;
using Microsoft.VisualBasic.FileIO;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Import;

public sealed class CsvImportService
{
    public IReadOnlyList<ImportDraft> Read(byte[] bytes)
    {
        var content = Decode(bytes);
        if (content.IndexOf('\0') >= 0) { throw new TaxDataException("텍스트 CSV 파일을 선택해 주세요."); }
        using var reader = new TextFieldParser(new StringReader(content));
        reader.Delimiters = [content.Split('\n', 2)[0].Contains('\t') ? "\t" : ","];
        reader.HasFieldsEnclosedInQuotes = true;
        var header = reader.ReadFields();
        if (header is null || header.Length is < 2 or > ImportLayout.MaximumColumns)
            throw new TaxDataException("CSV 첫 행에 두 개 이상의 열 머리글이 필요합니다.");
        var columns = ImportTabular.Header(header, null);
        var custom = columns is null;
        if (custom && (header.Any(string.IsNullOrWhiteSpace) || header.Select(item => item.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != header.Length))
            throw new TaxDataException("사용자 정의 CSV 첫 행에 서로 다른 열 이름을 입력해 주세요.");
        columns ??= header.Select(ImportTabular.Column).ToArray();
        var rows = new List<ImportDraft>();
        while (!reader.EndOfData)
        {
            var line = reader.LineNumber;
            var values = reader.ReadFields() ?? [];
            if (values.Length != columns.Length)
                throw new TaxDataException($"CSV {line}행의 열 수가 머리글과 다릅니다.");
            if (ImportTabular.Row(columns, values, null, $"CSV {line}행", custom ? header : null) is { } row) { rows.Add(row); }
            if (rows.Count > ImportLayout.MaximumRows) { throw new TaxDataException("한 번에 최대 5,000행까지 불러올 수 있습니다."); }
        }
        return rows;
    }

    private static string Decode(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) { return new UnicodeEncoding(false, true, true).GetString(bytes, 2, bytes.Length - 2); }
        if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) { return new UnicodeEncoding(true, true, true).GetString(bytes, 2, bytes.Length - 2); }
        try { return new UTF8Encoding(false, true).GetString(bytes).TrimStart('\ufeff'); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(bytes);
        }
    }
}
