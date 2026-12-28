using System.Text;

namespace HospitalityOS.BuildingBlocks.Text;

/// <summary>
/// Minimal RFC 4180 CSV (task 5.9): comma-separated, double quotes around fields with commas, quotes or line breaks,
/// a doubled quote inside them; CRLF or LF line ends; the first row is the header. No library (CLAUDE.md §3).
/// </summary>
public static class Csv
{
    public const int MaxRows = 5000;

    /// <summary>The rows of <paramref name="text"/> (a trailing empty line ignored); a missing closing quote throws <see cref="FormatException"/>.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var start = text.Length > 0 && text[0] == '﻿' ? 1 : 0; // a byte order mark from a spreadsheet
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"' when field.Length == 0:
                    quoted = true;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (quoted)
        {
            throw new FormatException("A quoted field is not closed.");
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>The rows as CSV text (header first), fields quoted when needed; formula-like starts (<c>= + - @</c>) are prefixed with an apostrophe.</summary>
    public static string Write(IEnumerable<IReadOnlyList<string?>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        foreach (var row in rows)
        {
            text.AppendJoin(',', row.Select(Field)).Append("\r\n");
        }

        return text.ToString();
    }

    private static string Field(string? value)
    {
        var safe = value ?? string.Empty;
        // CSV injection: a spreadsheet would run a cell starting with = + - @ as a formula.
        if (safe.Length > 0 && safe[0] is '=' or '+' or '-' or '@' && !decimal.TryParse(safe, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            safe = "'" + safe;
        }

        return safe.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : safe;
    }
}

/// <summary>
/// One problem of an import: the CSV line (1 = header), the column, a code the screens translate (<c>number_taken</c>, …)
/// and the problem in English.
/// </summary>
public sealed record CsvRowError(int Line, string? Column, string Code, string Message);

/// <summary>
/// What an import found and did (task 5.9): data rows read, valid rows, rows written (0 for a check or when any row is
/// invalid — an import is all or nothing) and every problem.
/// </summary>
public sealed record CsvImportReport(int Rows, int Valid, int Written, bool DryRun, IReadOnlyList<CsvRowError> Errors);

/// <summary>The body of an import: the CSV text (a file the browser read).</summary>
public sealed record CsvImportBody(string Csv);
