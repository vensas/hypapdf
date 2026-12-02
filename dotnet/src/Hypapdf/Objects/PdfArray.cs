using System.Collections;
using Hypapdf.Internal;

namespace Hypapdf;

/// <summary>A PDF array. The indexer returns entries as stored; <see cref="Get(int)"/> resolves references.</summary>
public sealed class PdfArray : PdfObject, IReadOnlyList<PdfObject>
{
    internal static readonly PdfArray Empty = new([], null);

    private readonly PdfObject[] _items;

    internal PdfArray(PdfObject[] items, ObjectStore? store)
    {
        _items = items;
        Store = store;
    }

    internal ObjectStore? Store { get; }

    /// <inheritdoc/>
    public override PdfObjectKind Kind => PdfObjectKind.Array;

    /// <inheritdoc/>
    public int Count => _items.Length;

    /// <summary>The entry at <paramref name="index"/> as stored, possibly a <see cref="PdfReference"/>.</summary>
    public PdfObject this[int index] => _items[index];

    internal ReadOnlySpan<PdfObject> Items => _items;

    /// <summary>
    /// The entry at <paramref name="index"/> with references resolved; <see cref="PdfNull"/> if a reference is dangling
    /// or <paramref name="index"/> is outside the array, so a damaged file with a short array reads as a missing entry.
    /// </summary>
    public PdfObject Get(int index) => (uint)index < (uint)_items.Length ? Resolve(_items[index]) : PdfNull.Instance;

    /// <summary>The numeric value of the entry at <paramref name="index"/>, or <paramref name="fallback"/> if it is not a number.</summary>
    public double GetNumber(int index, double fallback = 0)
    {
        if ((uint)index >= (uint)_items.Length)
        {
            return fallback;
        }

        var item = Get(index);
        return item.IsNumber ? item.NumberValue : fallback;
    }

    /// <summary>The numeric values of all entries; entries that are not numbers count as 0.</summary>
    public double[] ToNumbers()
    {
        var result = new double[_items.Length];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = GetNumber(i);
        }

        return result;
    }

    /// <inheritdoc/>
    public IEnumerator<PdfObject> GetEnumerator() => ((IEnumerable<PdfObject>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    public override string ToString() => "[" + string.Join(" ", _items.Select(i => i.ToString())) + "]";

    private PdfObject Resolve(PdfObject item) => item is PdfReference r && Store is not null ? Store.Resolve(r) : item;
}
