using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using PromptPocket.Core.Models;
using PromptPocket.Core.Services;

namespace PromptPocket.Storage.Transfer;

public sealed record ImportRow(int SourceRow, string Title, string Body, string Tags,
    bool IsDuplicate, string? Error)
{
    public bool CanImport => !IsDuplicate && Error is null;
    public string Status => Error ?? (IsDuplicate ? "重复，跳过" : "可导入");
}

public sealed class ImportPreview(string filePath, IReadOnlyList<ImportRow> rows)
{
    public string FilePath { get; } = filePath;
    public IReadOnlyList<ImportRow> Rows { get; } = rows;
    public int NewCount => Rows.Count(row => row.CanImport);
    public int DuplicateCount => Rows.Count(row => row.IsDuplicate);
    public int ErrorCount => Rows.Count(row => row.Error is not null);
    public bool CanCommit => NewCount > 0 && ErrorCount == 0;
}

public sealed class PromptTransferService
{
    private const int MaximumFileBytes = 5 * 1024 * 1024;
    private const int MaximumRows = 1000;
    private static readonly JsonSerializerOptions ExportJsonOptions = new() { WriteIndented = true };

    public ImportPreview Preview(string filePath, IEnumerable<string> existingBodies)
    {
        var file = new FileInfo(filePath);
        if (!file.Exists || file.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("文件不存在或超过 5 MB。");
        }

        var source = File.ReadAllText(filePath, new UTF8Encoding(false, throwOnInvalidBytes: true));
        var rawRows = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".json" => ParseJson(source),
            ".csv" => ParseCsv(source),
            _ => throw new InvalidDataException("仅支持 JSON 和 CSV 文件。")
        };
        if (rawRows.Count == 0 || rawRows.Count > MaximumRows)
        {
            throw new InvalidDataException("文件必须包含 1～1000 条记录。");
        }

        var known = existingBodies.Select(PromptCandidateClassifier.NormalizeForDuplicate)
            .ToHashSet(StringComparer.Ordinal);
        var rows = new List<ImportRow>(rawRows.Count);
        foreach (var raw in rawRows)
        {
            var title = raw.Title.Trim();
            var tags = raw.Tags.Trim();
            var error = raw.Error ?? (string.IsNullOrWhiteSpace(title) ? "标题不能为空"
                : title.Length > 120 ? "标题不能超过 120 个字符"
                : string.IsNullOrWhiteSpace(raw.Body) ? "正文不能为空"
                : raw.Body.Length > 100_000 ? "正文不能超过 100,000 个字符"
                : tags.Length > 1000 ? "标签不能超过 1,000 个字符"
                : null);
            var normalized = PromptCandidateClassifier.NormalizeForDuplicate(raw.Body);
            var duplicate = error is null && !known.Add(normalized);
            rows.Add(new ImportRow(raw.Row, title, raw.Body, tags, duplicate, error));
        }

        return new ImportPreview(filePath, rows);
    }

    public void Export(string filePath, IEnumerable<PromptEntry> prompts)
    {
        var data = prompts.Where(prompt => !prompt.IsDeleted)
            .Select(prompt => new TransferItem(prompt.Title, prompt.Body, prompt.Tags)).ToArray();
        var content = Path.GetExtension(filePath).ToLowerInvariant() switch
        {
            ".json" => JsonSerializer.Serialize(new ExportDocument(1, data), ExportJsonOptions),
            ".csv" => ExportCsv(data),
            _ => throw new InvalidDataException("仅支持 JSON 和 CSV 文件。")
        };
        var tempPath = filePath + ".tmp";
        File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        File.Move(tempPath, filePath, overwrite: true);
    }

    private static List<RawRow> ParseJson(string source)
    {
        using var document = JsonDocument.Parse(source);
        var root = document.RootElement;
        var array = root.ValueKind == JsonValueKind.Array
            ? root
            : root.ValueKind == JsonValueKind.Object && TryGet(root, "Prompts", out var prompts)
                ? prompts
                : throw new InvalidDataException("JSON 顶层应为数组或包含 Prompts 数组。");
        if (array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Prompts 必须是数组。");
        }

        var rows = new List<RawRow>();
        foreach (var item in array.EnumerateArray())
        {
            var number = rows.Count + 1;
            if (item.ValueKind != JsonValueKind.Object)
            {
                rows.Add(new RawRow(number, string.Empty, string.Empty, string.Empty, "记录必须是对象"));
                continue;
            }

            var error = InvalidField(item, "Title") ?? InvalidField(item, "Body")
                ?? InvalidField(item, "Tags");
            rows.Add(new RawRow(number, GetString(item, "Title"), GetString(item, "Body"),
                GetString(item, "Tags"), error));
        }

        return rows;
    }

    private static List<RawRow> ParseCsv(string source)
    {
        using var parser = new TextFieldParser(new StringReader(source))
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        string[] header;
        try
        {
            header = parser.ReadFields() ?? [];
        }
        catch (MalformedLineException exception)
        {
            throw new InvalidDataException($"CSV 表头格式错误：{exception.Message}", exception);
        }

        var titleColumn = Array.FindIndex(header, field => field.Trim().Equals("Title", StringComparison.OrdinalIgnoreCase));
        var bodyColumn = Array.FindIndex(header, field => field.Trim().Equals("Body", StringComparison.OrdinalIgnoreCase));
        var tagsColumn = Array.FindIndex(header, field => field.Trim().Equals("Tags", StringComparison.OrdinalIgnoreCase));
        if (titleColumn < 0 || bodyColumn < 0)
        {
            throw new InvalidDataException("CSV 表头必须包含 Title 和 Body，Tags 可选。");
        }

        var rows = new List<RawRow>();
        while (!parser.EndOfData)
        {
            var line = (int)parser.LineNumber;
            string[] fields;
            try
            {
                fields = parser.ReadFields() ?? [];
            }
            catch (MalformedLineException exception)
            {
                throw new InvalidDataException($"CSV 第 {exception.LineNumber} 行格式错误：{exception.Message}", exception);
            }

            if (fields.Length != header.Length)
            {
                throw new InvalidDataException($"CSV 第 {line} 行列数与表头不一致。");
            }

            rows.Add(new RawRow(line, GetField(fields, titleColumn), GetField(fields, bodyColumn),
                GetField(fields, tagsColumn)));
        }

        return rows;
    }

    private static string GetField(string[] fields, int index) =>
        index >= 0 && index < fields.Length ? fields[index] : string.Empty;

    private static string GetString(JsonElement item, string name) =>
        TryGet(item, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty : string.Empty;

    private static string? InvalidField(JsonElement item, string name) =>
        TryGet(item, name, out var value) && value.ValueKind != JsonValueKind.String
            ? $"{name} 必须是文本" : null;

    private static bool TryGet(JsonElement item, string name, out JsonElement value)
    {
        foreach (var property in item.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string ExportCsv(IEnumerable<TransferItem> items)
    {
        var builder = new StringBuilder("Title,Body,Tags\r\n");
        foreach (var item in items)
        {
            builder.Append(CsvField(item.Title)).Append(',')
                .Append(CsvField(item.Body)).Append(',')
                .Append(CsvField(item.Tags)).Append("\r\n");
        }

        return builder.ToString();
    }

    private static string CsvField(string value) =>
        '"' + value.Replace("\"", "\"\"") + '"';

    private sealed record RawRow(int Row, string Title, string Body, string Tags, string? Error = null);
    private sealed record TransferItem(string Title, string Body, string Tags);
    private sealed record ExportDocument(int Version, TransferItem[] Prompts);
}
