using System.Globalization;

namespace Hypapdf;

/// <summary>The type of a <see cref="PdfObject"/>.</summary>
public enum PdfObjectKind
{
    /// <summary>The null object.</summary>
    Null,

    /// <summary>A <see cref="PdfBoolean"/>.</summary>
    Boolean,

    /// <summary>A <see cref="PdfInteger"/>.</summary>
    Integer,

    /// <summary>A <see cref="PdfReal"/>.</summary>
    Real,

    /// <summary>A <see cref="PdfString"/>.</summary>
    String,

    /// <summary>A <see cref="PdfName"/>.</summary>
    Name,

    /// <summary>A <see cref="PdfArray"/>.</summary>
    Array,

    /// <summary>A <see cref="PdfDictionary"/>.</summary>
    Dictionary,

    /// <summary>A <see cref="PdfStream"/>.</summary>
    Stream,

    /// <summary>A <see cref="PdfReference"/> to an indirect object.</summary>
    Reference,
}

/// <summary>
/// A PDF object as parsed from the file. Objects are immutable. Arrays and dictionaries hold their entries as stored, so
/// an entry may be a <see cref="PdfReference"/>; their typed getters resolve references.
/// </summary>
public abstract class PdfObject
{
    private protected PdfObject()
    {
    }

    /// <summary>The object type.</summary>
    public abstract PdfObjectKind Kind { get; }

    /// <summary>True for <see cref="PdfInteger"/> and <see cref="PdfReal"/>.</summary>
    public bool IsNumber => Kind is PdfObjectKind.Integer or PdfObjectKind.Real;

    /// <summary>The numeric value of an integer or real; 0 for any other object.</summary>
    public virtual double NumberValue => 0;
}

/// <summary>The PDF null object.</summary>
public sealed class PdfNull : PdfObject
{
    /// <summary>The single instance.</summary>
    public static readonly PdfNull Instance = new();

    private PdfNull()
    {
    }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Null;

    /// <inheritdoc/>
    public override string ToString() => "null";
}

/// <summary>A PDF boolean.</summary>
public sealed class PdfBoolean : PdfObject
{
    /// <summary>The value true.</summary>
    public static readonly PdfBoolean True = new(true);

    /// <summary>The value false.</summary>
    public static readonly PdfBoolean False = new(false);

    private PdfBoolean(bool value) => Value = value;

    /// <summary>The value.</summary>
    public bool Value { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Boolean;

    /// <inheritdoc/>
    public override string ToString() => Value ? "true" : "false";
}

/// <summary>A PDF integer.</summary>
public sealed class PdfInteger : PdfObject
{
    private const int CacheMin = -16;
    private const int CacheMax = 1024;
    private static readonly PdfInteger[] Cache = CreateCache();

    private PdfInteger(long value) => Value = value;

    /// <summary>The value.</summary>
    public long Value { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Integer;

    /// <inheritdoc/>
    public override double NumberValue => Value;

    /// <summary>Returns an integer object; small values are shared instances.</summary>
    public static PdfInteger Get(long value)
    {
        return value is >= CacheMin and <= CacheMax ? Cache[value - CacheMin] : new PdfInteger(value);
    }

    /// <inheritdoc/>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);

    private static PdfInteger[] CreateCache()
    {
        var cache = new PdfInteger[CacheMax - CacheMin + 1];
        for (var i = 0; i < cache.Length; i++)
        {
            cache[i] = new PdfInteger(i + CacheMin);
        }

        return cache;
    }
}

/// <summary>A PDF real number.</summary>
public sealed class PdfReal : PdfObject
{
    /// <summary>Creates a real.</summary>
    public PdfReal(double value) => Value = value;

    /// <summary>The value.</summary>
    public double Value { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Real;

    /// <inheritdoc/>
    public override double NumberValue => Value;

    /// <inheritdoc/>
    public override string ToString() => Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A reference to an indirect object.</summary>
public sealed class PdfReference : PdfObject
{
    internal PdfReference(int objectNumber, int generation)
    {
        ObjectNumber = objectNumber;
        Generation = generation;
    }

    /// <summary>The object number.</summary>
    public int ObjectNumber { get; }

    /// <summary>The generation number.</summary>
    public int Generation { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Reference;

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{ObjectNumber} {Generation} R");
}
