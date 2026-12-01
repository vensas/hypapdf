using System.Collections;
using Hypapdf.Internal;

namespace Hypapdf;

/// <summary>
/// A PDF dictionary. <see cref="GetRaw(string)"/> returns entries as stored; the other getters resolve references. A
/// key whose value is null counts as absent, as the PDF specification requires.
/// </summary>
public sealed class PdfDictionary : PdfObject, IReadOnlyCollection<KeyValuePair<PdfName, PdfObject>>
{
    internal static readonly PdfDictionary Empty = new([], [], null);

    private readonly PdfName[] _keys;
    private readonly PdfObject[] _values;

    internal PdfDictionary(PdfName[] keys, PdfObject[] values, ObjectStore? store)
    {
        _keys = keys;
        _values = values;
        Store = store;
    }

    internal ObjectStore? Store { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Dictionary;

    /// <summary>The number of entries.</summary>
    public int Count => _keys.Length;

    /// <summary>The keys in file order.</summary>
    public IEnumerable<PdfName> Keys => _keys;

    /// <summary>True if the dictionary has a non-null entry for <paramref name="key"/>.</summary>
    public bool ContainsKey(string key) => Get(key) is not null;

    /// <summary>The entry for <paramref name="key"/> as stored (possibly a <see cref="PdfReference"/>), or null.</summary>
    public PdfObject? GetRaw(string key)
    {
        for (var i = 0; i < _keys.Length; i++)
        {
            if (_keys[i].Value == key)
            {
                return _values[i];
            }
        }

        return null;
    }

    /// <summary>The entry for <paramref name="key"/> with references resolved, or null if it is absent or null.</summary>
    public PdfObject? Get(string key) => Resolve(GetRaw(key));

    /// <summary>The dictionary entry (or the dictionary of a stream entry) for <paramref name="key"/>, or null.</summary>
    public PdfDictionary? GetDictionary(string key) => AsDictionary(Get(key));

    /// <summary>The array entry for <paramref name="key"/>, or null.</summary>
    public PdfArray? GetArray(string key) => Get(key) as PdfArray;

    /// <summary>The stream entry for <paramref name="key"/>, or null.</summary>
    public PdfStream? GetStream(string key) => Get(key) as PdfStream;

    /// <summary>The name entry for <paramref name="key"/> without the slash, or null.</summary>
    public string? GetName(string key) => (Get(key) as PdfName)?.Value;

    /// <summary>The string entry for <paramref name="key"/> decoded as text, or null.</summary>
    public string? GetText(string key) => (Get(key) as PdfString)?.Text;

    /// <summary>The numeric entry for <paramref name="key"/>, or <paramref name="fallback"/>.</summary>
    public double GetNumber(string key, double fallback = 0) => Get(key) is { IsNumber: true } n ? n.NumberValue : fallback;

    /// <summary>The integer entry for <paramref name="key"/> (reals are truncated), or <paramref name="fallback"/>.</summary>
    public long GetInteger(string key, long fallback = 0) => Get(key) switch
    {
        PdfInteger i => i.Value,
        PdfReal r when double.IsFinite(r.Value) && Math.Abs(r.Value) < long.MaxValue => (long)r.Value,
        _ => fallback,
    };

    /// <summary>The boolean entry for <paramref name="key"/>, or <paramref name="fallback"/>.</summary>
    public bool GetBoolean(string key, bool fallback = false) => Get(key) is PdfBoolean b ? b.Value : fallback;

    /// <inheritdoc/>
    public IEnumerator<KeyValuePair<PdfName, PdfObject>> GetEnumerator()
    {
        for (var i = 0; i < _keys.Length; i++)
        {
            yield return new KeyValuePair<PdfName, PdfObject>(_keys[i], _values[i]);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public override string ToString() => "<<" + string.Concat(this.Select(e => $" {e.Key} {e.Value}")) + " >>";

    internal PdfObject? GetRaw(PdfName key)
    {
        var keys = _keys;
        for (var i = 0; i < keys.Length; i++)
        {
            if (ReferenceEquals(keys[i], key))
            {
                return _values[i];
            }
        }

        for (var i = 0; i < keys.Length; i++)
        {
            if (keys[i].Value == key.Value)
            {
                return _values[i];
            }
        }

        return null;
    }

    internal PdfObject? Get(PdfName key) => Resolve(GetRaw(key));

    internal PdfDictionary? GetDictionary(PdfName key) => AsDictionary(Get(key));

    internal PdfArray? GetArray(PdfName key) => Get(key) as PdfArray;

    internal PdfStream? GetStream(PdfName key) => Get(key) as PdfStream;

    internal PdfName? GetName(PdfName key) => Get(key) as PdfName;

    internal double GetNumber(PdfName key, double fallback) => Get(key) is { IsNumber: true } n ? n.NumberValue : fallback;

    internal long GetInteger(PdfName key, long fallback) => Get(key) switch
    {
        PdfInteger i => i.Value,
        PdfReal r when double.IsFinite(r.Value) && Math.Abs(r.Value) < long.MaxValue => (long)r.Value,
        _ => fallback,
    };

    internal bool IsType(PdfName key, PdfName value) => GetName(key) == value;

    private static PdfDictionary? AsDictionary(PdfObject? value) => value switch
    {
        PdfDictionary d => d,
        PdfStream s => s.Dictionary,
        _ => null,
    };

    private PdfObject? Resolve(PdfObject? value)
    {
        if (value is PdfReference r)
        {
            value = Store?.Resolve(r);
        }

        return value is PdfNull ? null : value;
    }
}
