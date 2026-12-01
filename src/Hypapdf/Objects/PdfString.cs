using System.Text;

namespace Hypapdf;

/// <summary>A PDF string: raw bytes (decrypted), and their decoding as text string.</summary>
public sealed class PdfString : PdfObject
{
    private static readonly char[] PdfDocHigh =
    [
        '•', '†', '‡', '…', '—', '–', 'ƒ', '⁄', '‹', '›', '−',
        '‰', '„', '“', '”', '‘', '’', '‚', '™', 'ﬁ', 'ﬂ', 'Ł',
        'Œ', 'Š', 'Ÿ', 'Ž', 'ı', 'ł', 'œ', 'š', 'ž', '�', '€',
    ];

    private static readonly char[] PdfDocLow = ['˘', 'ˇ', 'ˆ', '˙', '˝', '˛', '˚', '˜'];

    private string? _text;

    internal PdfString(byte[] bytes, bool isHex)
    {
        Bytes = bytes;
        IsHex = isHex;
    }

    /// <summary>The string bytes, after decryption.</summary>
    public byte[] Bytes { get; }

    /// <summary>True if the string was written in hexadecimal form.</summary>
    public bool IsHex { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.String;

    /// <summary>
    /// The bytes decoded as a PDF text string: UTF-16BE or UTF-8 when they start with a byte order mark, PDFDocEncoding
    /// otherwise.
    /// </summary>
    public string Text => _text ??= DecodeText(Bytes);

    /// <inheritdoc/>
    public override string ToString() => Text;

    internal static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return StripLanguageEscapes(Encoding.BigEndianUnicode.GetString(bytes[2..(bytes.Length & ~1)]));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes[2..(bytes.Length & ~1)]);
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }

        return string.Create(bytes.Length, bytes.ToArray(), static (chars, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var b = source[i];
                chars[i] = b switch
                {
                    >= 0x18 and <= 0x1F => PdfDocLow[b - 0x18],
                    >= 0x80 and <= 0xA0 => PdfDocHigh[b - 0x80],
                    _ => (char)b,
                };
            }
        });
    }

    private static string StripLanguageEscapes(string text)
    {
        var start = text.IndexOf('\u001B');
        if (start < 0)
        {
            return text;
        }

        var sb = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '\u001B')
            {
                var end = text.IndexOf('\u001B', i + 1);
                i = end < 0 ? text.Length : end + 1;
                continue;
            }

            sb.Append(text[i++]);
        }

        return sb.ToString();
    }
}
