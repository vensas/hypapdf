using System.Collections.Concurrent;
using System.Globalization;

namespace Hypapdf.Fonts;

/// <summary>Glyph widths of the standard 14 fonts, used when a font dictionary has no /Widths.</summary>
internal static partial class StandardFontMetrics
{
    private static readonly ConcurrentDictionary<string, Dictionary<string, int>?> Cache = new(StringComparer.Ordinal);

    /// <summary>The standard font a base font name refers to (handles Arial, TimesNewRoman, ",Bold" styles and so on), or null.</summary>
    public static string? Normalize(string? baseFont)
    {
        if (string.IsNullOrEmpty(baseFont))
        {
            return null;
        }

        var name = StripSubset(baseFont).Replace(" ", string.Empty, StringComparison.Ordinal);
        var bold = name.Contains("Bold", StringComparison.OrdinalIgnoreCase);
        var italic = name.Contains("Italic", StringComparison.OrdinalIgnoreCase) || name.Contains("Oblique", StringComparison.OrdinalIgnoreCase);
        var family = name.Split(',', '-')[0];
        if (family.StartsWith("Courier", StringComparison.OrdinalIgnoreCase))
        {
            return "Courier" + Style(bold, italic, "Oblique");
        }

        if (family.StartsWith("Helvetica", StringComparison.OrdinalIgnoreCase) || family.StartsWith("Arial", StringComparison.OrdinalIgnoreCase))
        {
            return "Helvetica" + Style(bold, italic, "Oblique");
        }

        if (family.StartsWith("Times", StringComparison.OrdinalIgnoreCase))
        {
            var style = Style(bold, italic, "Italic");
            return "Times" + (style.Length == 0 ? "-Roman" : style);
        }

        if (family.Equals("Symbol", StringComparison.OrdinalIgnoreCase))
        {
            return "Symbol";
        }

        if (family.StartsWith("ZapfDingbats", StringComparison.OrdinalIgnoreCase) || family.StartsWith("Dingbats", StringComparison.OrdinalIgnoreCase))
        {
            return "ZapfDingbats";
        }

        return null;
    }

    public static string StripSubset(string name) =>
        name.Length > 7 && name[6] == '+' && name.AsSpan(0, 6).IndexOfAnyExceptInRange('A', 'Z') < 0 ? name[7..] : name;

    public static int? Width(string standardFont, string glyphName)
    {
        if (standardFont.StartsWith("Courier", StringComparison.Ordinal))
        {
            return 600;
        }

        var widths = Cache.GetOrAdd(standardFont, static font => Parse(PackedWidths(font)));
        return widths is not null && widths.TryGetValue(glyphName, out var w) ? w : null;
    }

    private static string Style(bool bold, bool italic, string italicName) =>
        bold && italic ? "-Bold" + italicName : bold ? "-Bold" : italic ? "-" + italicName : string.Empty;

    private static Dictionary<string, int>? Parse(string? packed)
    {
        if (packed is null)
        {
            return null;
        }

        var parts = packed.Split(' ');
        var map = new Dictionary<string, int>(parts.Length / 2, StringComparer.Ordinal);
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            map[parts[i]] = int.Parse(parts[i + 1], CultureInfo.InvariantCulture);
        }

        return map;
    }
}
