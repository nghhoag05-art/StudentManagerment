using System.Runtime.CompilerServices;
using System.Text;

namespace StudentManagement.Application.Csv;

/// <summary>
/// SRP streaming RFC-4180 CSV reader/writer supporting large datasets with constant O(1) memory overhead.
/// </summary>
public sealed class CsvStreamEngine : ICsvStreamEngine
{
    private const int BufferSize = 64 * 1024;
    public async IAsyncEnumerable<CsvRowParseResult<T>> ReadStreamAsync<T>(
        Stream input,
        ICsvRecordMapper<T> mapper,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(input, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: BufferSize, leaveOpen: true);
        var rowNumber = 0;
        var headerSkipped = false;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fields = await ReadLogicalRecordAsync(reader, cancellationToken);
            if (fields is null)
            {
                yield break;
            }
            rowNumber++;
            if (fields.Length == 1 && string.IsNullOrWhiteSpace(fields[0]))
            {
                continue;
            }
            if (!headerSkipped)
            {
                headerSkipped = true;
                if (IsHeaderRow(fields, mapper.Headers))
                {
                    continue;
                }
            }
            if (mapper.TryParseRow(fields, rowNumber, out var item, out var error) && item is not null)
            {
                yield return new CsvRowParseResult<T>(rowNumber, true, item, null);
            }
            else
            {
                yield return new CsvRowParseResult<T>(rowNumber, false, default, error ?? "Dữ liệu dòng CSV không hợp lệ.");
            }
        }
    }

    public async Task<long> WriteStreamAsync<T>(
        Stream output,
        IAsyncEnumerable<T> records,
        ICsvRecordMapper<T> mapper,
        CancellationToken cancellationToken = default)
    {
        // UTF-8 with BOM so Vietnamese text opens cleanly in Microsoft Excel & LibreOffice
        await using var writer = new StreamWriter(
            output,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            bufferSize: BufferSize,
            leaveOpen: true);

        await writer.WriteLineAsync(FormatLine(mapper.Headers));
        long count = 0;

        await foreach (var item in records.WithCancellation(cancellationToken))
        {
            await writer.WriteLineAsync(FormatLine(mapper.FormatRow(item)));
            count++;
            if (count % 1000 == 0)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        await writer.FlushAsync(cancellationToken);
        return count;
    }

    public static string FormatLine(string[] fields)
    {
        var sb = new StringBuilder(fields.Length * 16);
        for (var i = 0; i < fields.Length; i++)
        {
            if (i > 0) sb.Append(',');
            var value = fields[i] ?? string.Empty;
            var needsQuotes = value.IndexOfAny([',', '"', '\r', '\n']) >= 0;
            if (!needsQuotes)
            {
                sb.Append(value);
            }
            else
            {
                sb.Append('"');
                foreach (var ch in value)
                {
                    if (ch == '"') sb.Append("\"\"");
                    else sb.Append(ch);
                }
                sb.Append('"');
            }
        }
        return sb.ToString();
    }

    private static bool IsHeaderRow(string[] fields, string[] expectedHeaders)
    {
        if (fields.Length == 0 || expectedHeaders.Length == 0) return false;
        var first = fields[0].Trim().TrimStart('\uFEFF');
        return string.Equals(first, expectedHeaders[0], StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string[]?> ReadLogicalRecordAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var firstLine = await reader.ReadLineAsync(cancellationToken);
        if (firstLine is null)
        {
            return null;
        }

        var buffer = new StringBuilder(firstLine);
        while (HasUnclosedQuotes(buffer))
        {
            var nextLine = await reader.ReadLineAsync(cancellationToken);
            if (nextLine is null)
            {
                break;
            }
            buffer.Append('\n').Append(nextLine);
        }

        return ParseFields(buffer.ToString());
    }

    private static bool HasUnclosedQuotes(StringBuilder text)
    {
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"')
            {
                inQuotes = !inQuotes;
            }
        }
        return inQuotes;
    }

    public static string[] ParseFields(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(ch);
                }
            }
            else
            {
                if (ch == ',')
                {
                    fields.Add(current.ToString());
                    current.Clear();
                }
                else if (ch == '"' && current.Length == 0)
                {
                    inQuotes = true;
                }
                else
                {
                    current.Append(ch);
                }
            }
        }

        fields.Add(current.ToString());
        return [.. fields];
    }
}
