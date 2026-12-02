using System.Globalization;

namespace Hypapdf;

/// <summary>The document information dictionary (/Info). Every entry is null when absent.</summary>
public sealed class PdfDocumentInfo
{
    internal PdfDocumentInfo(PdfDictionary? dictionary)
    {
        Dictionary = dictionary ?? PdfDictionary.Empty;
    }

    /// <summary>The raw dictionary; empty if the document has none.</summary>
    public PdfDictionary Dictionary { get; }

    /// <summary>The document title.</summary>
    public string? Title => Dictionary.GetText("Title");

    /// <summary>The author.</summary>
    public string? Author => Dictionary.GetText("Author");

    /// <summary>The subject.</summary>
    public string? Subject => Dictionary.GetText("Subject");

    /// <summary>The keywords.</summary>
    public string? Keywords => Dictionary.GetText("Keywords");

    /// <summary>The application that created the original document.</summary>
    public string? Creator => Dictionary.GetText("Creator");

    /// <summary>The application that produced the PDF.</summary>
    public string? Producer => Dictionary.GetText("Producer");

    /// <summary>The creation date, or null if it is absent or cannot be parsed.</summary>
    public DateTimeOffset? CreationDate => ParseDate(Dictionary.GetText("CreationDate"));

    /// <summary>The modification date, or null if it is absent or cannot be parsed.</summary>
    public DateTimeOffset? ModificationDate => ParseDate(Dictionary.GetText("ModDate"));

    /// <summary>Parses a PDF date string such as <c>D:20240131120000+01'00'</c>.</summary>
    public static DateTimeOffset? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var s = value.Trim();
        if (s.StartsWith("D:", StringComparison.Ordinal))
        {
            s = s[2..];
        }

        var digits = 0;
        while (digits < s.Length && digits < 14 && char.IsAsciiDigit(s[digits]))
        {
            digits++;
        }

        if (digits < 4)
        {
            return null;
        }

        int Part(int start, int length, int fallback) =>
            digits >= start + length ? int.Parse(s.AsSpan(start, length), NumberStyles.None, CultureInfo.InvariantCulture) : fallback;

        var year = Part(0, 4, 1);
        var month = Math.Clamp(Part(4, 2, 1), 1, 12);
        var day = Math.Clamp(Part(6, 2, 1), 1, DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month));
        var hour = Part(8, 2, 0);
        var minute = Part(10, 2, 0);
        var second = Part(12, 2, 0);
        if (year is < 1 or > 9999 || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        var offset = TimeSpan.Zero;
        var rest = s[digits..];
        if (rest.Length > 0 && (rest[0] == '+' || rest[0] == '-'))
        {
            var sign = rest[0] == '-' ? -1 : 1;
            var tz = rest[1..].Replace("'", string.Empty, StringComparison.Ordinal);
            var tzHours = tz.Length >= 2 && int.TryParse(tz.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var h) ? h : 0;
            var tzMinutes = tz.Length >= 4 && int.TryParse(tz.AsSpan(2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var m) ? m : 0;
            if (tzHours <= 14 && tzMinutes < 60)
            {
                offset = new TimeSpan(sign * tzHours, sign * tzMinutes, 0);
            }
        }

        return new DateTimeOffset(year, month, day, hour, minute, second, offset);
    }
}
