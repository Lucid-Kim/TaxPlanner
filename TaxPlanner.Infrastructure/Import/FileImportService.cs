using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using TaxPlanner.Core.Models;

namespace TaxPlanner.Infrastructure.Import;

public sealed class FileImportService(ExcelImportService excel, CsvImportService csv, PdfImportService pdf)
{
    public const int MaximumBytes = 20 * 1024 * 1024;

    public async Task<FileImportDocument> ReadAsync(string path, CancellationToken token = default)
    {
        var format = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".xlsx" => ImportFileFormat.Xlsx, ".csv" => ImportFileFormat.Csv, ".pdf" => ImportFileFormat.Pdf,
            ".json" => ImportFileFormat.Json, _ => throw new TaxDataException("XLSX, CSV, PDF 또는 TaxPlanner JSON 파일을 선택해 주세요."),
        };

        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.Asynchronous);
            if (file.Length is <= 0 or > MaximumBytes) { throw new TaxDataException("비어 있지 않은 20MB 이하의 파일을 선택해 주세요."); }
            var buffer = new byte[checked((int)file.Length)];
            await file.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
            return await Task.Run(() => Parse(format, buffer, token), token).ConfigureAwait(false);
        }
        catch (TaxDataException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is not (OutOfMemoryException or StackOverflowException))
        {
            throw new TaxDataException("파일을 읽을 수 없습니다. 파일 형식, 내용과 읽기 권한을 확인해 주세요.");
        }
    }

    private FileImportDocument Parse(ImportFileFormat format, byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        if (format == ImportFileFormat.Pdf) { return pdf.Read(bytes, hash, token); }
        var rows = format switch
        {
            ImportFileFormat.Xlsx => excel.Read(bytes, token), ImportFileFormat.Csv => csv.Read(bytes),
            ImportFileFormat.Json => ReadJson(bytes), _ => throw new TaxDataException("지원하는 파일 형식을 선택해 주세요."),
        };
        if (rows.Count == 0) { throw new TaxDataException("불러올 데이터 행을 찾지 못했습니다."); }
        return new(format, hash, rows, []);
    }

    private static IReadOnlyList<ImportDraft> ReadJson(byte[] bytes)
    {
        var json = bytes.AsSpan();
        if (json.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) { json = json[3..]; }
        var file = JsonSerializer.Deserialize<ImportJsonFile>(json, new JsonSerializerOptions
        {
            MaxDepth = 8, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        });
        if (file is not { Format: "TaxPlanner.Import", Version: 1, Rows.Count: <= ImportLayout.MaximumRows })
            throw new TaxDataException("TaxPlanner.Import 버전 1 JSON 파일을 선택해 주세요.");
        return file.Rows.Select((row, index) =>
        {
            if (row?.Category is not { } category || row.Values is not { Count: <= ImportLayout.MaximumColumns })
                throw new TaxDataException($"JSON {index + 1}행의 분류 또는 입력값이 올바르지 않습니다.");
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in row.Values)
            {
                if (ImportTabular.Column(key) is not { } field || value.ValueKind == JsonValueKind.Null) { continue; }
                var normalized = value.ValueKind switch
                {
                    JsonValueKind.String => value.GetString()!, JsonValueKind.Number => value.GetRawText(),
                    JsonValueKind.True => "True", JsonValueKind.False => "False",
                    _ => throw new TaxDataException($"JSON {index + 1}행의 값은 문자, 숫자 또는 참·거짓이어야 합니다."),
                };
                if (!fields.TryAdd(field, ImportTabular.SafeText(normalized, field)))
                    throw new TaxDataException($"JSON {index + 1}행에 같은 필드가 중복되어 있습니다.");
            }
            if (file.TaxYear is int year && !fields.ContainsKey("year")) { fields["year"] = year.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            return new ImportDraft(ImportLayout.Find(category)?.Category ?? ImportTabular.SafeText(category), fields, new($"JSON {index + 1}행"));
        }).ToArray();
    }

    private sealed record ImportJsonFile(string? Format, int Version, int? TaxYear, List<ImportJsonRow?>? Rows);
    private sealed record ImportJsonRow(string? Category, Dictionary<string, JsonElement>? Values);
}
