namespace Hypapdf;

/// <summary>
/// A PDF name such as <c>/Type</c>, without the leading slash. Names read from one document are interned, so equal names
/// are usually the same instance; compare them with <see cref="Equals(PdfName?)"/> or <c>==</c>.
/// </summary>
public sealed partial class PdfName : PdfObject, IEquatable<PdfName>
{
    internal PdfName(string value) => Value = value;

    /// <summary>The name without the leading slash, with <c>#xx</c> escapes decoded (as Latin-1 when not valid UTF-8).</summary>
    public string Value { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Name;

    /// <summary>Compares two names by value.</summary>
    public static bool operator ==(PdfName? left, PdfName? right) =>
        ReferenceEquals(left, right) || (left is not null && right is not null && left.Value == right.Value);

    /// <summary>Compares two names by value.</summary>
    public static bool operator !=(PdfName? left, PdfName? right) => !(left == right);

    /// <inheritdoc/>
    public bool Equals(PdfName? other) => this == other;

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is PdfName other && this == other;

    /// <inheritdoc/>
    public override int GetHashCode() => Value.GetHashCode(StringComparison.Ordinal);

    /// <inheritdoc/>
    public override string ToString() => "/" + Value;
}
