namespace Hypapdf.Fonts;

internal static partial class Encodings
{
    public static string?[]? ByName(string? name) => name switch
    {
        "StandardEncoding" => Standard,
        "WinAnsiEncoding" => WinAnsi,
        "MacRomanEncoding" => MacRoman,
        "MacExpertEncoding" => MacExpert,
        "SymbolSetEncoding" => Symbol,
        "ZapfDingbatsEncoding" => ZapfDingbats,
        _ => null,
    };
}
