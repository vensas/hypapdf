using System.Text;
using Hypapdf.Internal;
using Hypapdf.Fonts;

namespace Hypapdf;

/// <summary>
/// A PDF document opened for reading.
/// </summary>
/// <remarks>
/// Opening reads the cross-reference data and the trailer; objects, pages and fonts are parsed on first use and
/// cached. The whole file is held in memory (it is not copied when you pass a byte array). A damaged cross-reference
/// table is rebuilt by scanning the file. All members are safe to call from several threads at once, so pages can be
/// read in parallel; see <see cref="ExtractText(PdfTextOptions?)"/>.
/// </remarks>
/// <example>
/// <code>
/// using var pdf = await PdfDocument.OpenAsync("report.pdf");
/// Console.WriteLine($"{pdf.PageCount} pages, title: {pdf.Info.Title}");
/// foreach (var page in pdf.Pages)
/// {
///     Console.WriteLine(page.ExtractText());
/// }
/// </code>
/// </example>
public sealed class PdfDocument : IDisposable
{
    private readonly ObjectStore _store;
    private readonly Lazy<PdfPage[]> _pages;
    private readonly Lazy<PdfDocumentInfo> _info;
    private readonly Lazy<IReadOnlyList<PdfFormField>> _formFields;
    private readonly Lazy<Navigation.NavigationReader> _navigation;
    private readonly Lazy<IReadOnlyList<PdfOutlineItem>> _outlines;
    private readonly Lazy<IReadOnlyList<PdfEmbeddedFile>> _embeddedFiles;
    private readonly Lazy<PdfElectronicInvoice?> _invoice;
    private readonly Lazy<Text.StructureTree?> _structure;
    private readonly FontCache _fonts;

    private PdfDocument(ReadOnlyMemory<byte> data, PdfReadOptions? options)
    {
        options ??= PdfReadOptions.Default;
        options.Validate();
        var span = data.Span;
        var header = span[..Math.Min(span.Length, 1024)].IndexOf("%PDF-"u8);
        if (header < 0)
        {
            if (span.Length >= 4 && (span.StartsWith("PK\u0003\u0004"u8) || span.StartsWith("ÐÏ\u0011à"u8)))
            {
                throw new PdfFormatException("The input is not a PDF file (it looks like an Office document).");
            }

            if (span.IndexOf("obj"u8) < 0)
            {
                throw new PdfFormatException("The input is not a PDF file (no %PDF- header).");
            }
        }
        else
        {
            var versionStart = header + 5;
            var end = versionStart;
            while (end < span.Length && end - versionStart < 4 && (Chars.IsDigit(span[end]) || span[end] == '.'))
            {
                end++;
            }

            HeaderVersion = Encoding.ASCII.GetString(span[versionStart..end]);
        }

        _store = new ObjectStore(data, options);
        _store.Load();
        _store.SetUpSecurity(options.Password);
        Catalog = _store.Trailer.GetDictionary(PdfName.Root) ?? throw new PdfFormatException("The document catalog is missing.");
        _fonts = new FontCache(_store);
        _pages = new Lazy<PdfPage[]>(LoadPages, LazyThreadSafetyMode.ExecutionAndPublication);
        _navigation = new Lazy<Navigation.NavigationReader>(() => new Navigation.NavigationReader(this), LazyThreadSafetyMode.ExecutionAndPublication);
        _outlines = new Lazy<IReadOnlyList<PdfOutlineItem>>(() => _navigation.Value.ReadOutlines(), LazyThreadSafetyMode.ExecutionAndPublication);
        _embeddedFiles = new Lazy<IReadOnlyList<PdfEmbeddedFile>>(() => Attachments.EmbeddedFileReader.Read(this), LazyThreadSafetyMode.ExecutionAndPublication);
        _invoice = new Lazy<PdfElectronicInvoice?>(() => Attachments.InvoiceReader.Read(this), LazyThreadSafetyMode.ExecutionAndPublication);
        _formFields = new Lazy<IReadOnlyList<PdfFormField>>(() => Forms.FormReader.Read(this), LazyThreadSafetyMode.ExecutionAndPublication);
        _structure = new Lazy<Text.StructureTree?>(() => Text.StructureTree.Read(Catalog, _store), LazyThreadSafetyMode.ExecutionAndPublication);
        _info = new Lazy<PdfDocumentInfo>(() => new PdfDocumentInfo(_store.Trailer.GetDictionary(PdfName.Info)), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The version from the file header, such as "1.7"; empty if the header is missing.</summary>
    public string HeaderVersion { get; } = string.Empty;

    /// <summary>The PDF version: the catalog's /Version if it is newer than the header, else the header version.</summary>
    public string Version
    {
        get
        {
            var catalogVersion = Catalog.GetName(PdfName.Version);
            return catalogVersion is not null && string.CompareOrdinal(catalogVersion.Value, HeaderVersion) > 0 ? catalogVersion.Value : HeaderVersion;
        }
    }

    /// <summary>The trailer dictionary (merged over incremental updates).</summary>
    public PdfDictionary Trailer => _store.Trailer;

    /// <summary>The document catalog (/Root).</summary>
    public PdfDictionary Catalog { get; }

    /// <summary>True if the document is encrypted (it was decrypted with the empty or the given password).</summary>
    public bool IsEncrypted => _store.Security is not null;

    /// <summary>The user access permissions (/P) of an encrypted document; -1 (all) when it is not encrypted.</summary>
    public int Permissions => _store.Security?.Permissions ?? -1;

    /// <summary>
    /// True if the document is a tagged PDF: its catalog has a structure tree (/StructTreeRoot), which
    /// <see cref="PdfTextLayout.ReadingOrder"/> follows (see <see cref="PdfTextOptions.UseStructureTree"/>).
    /// </summary>
    public bool IsTagged => Catalog.GetDictionary("StructTreeRoot") is not null;

    /// <summary>True if the cross-reference table was damaged and rebuilt by scanning the file.</summary>
    public bool WasRepaired => _store.WasRepaired;

    /// <summary>The document information dictionary (title, author and so on).</summary>
    public PdfDocumentInfo Info => _info.Value;

    /// <summary>The number of pages.</summary>
    public int PageCount => _pages.Value.Length;

    /// <summary>
    /// The page count the document declares (/Count of the page tree root), read without walking the page tree; null
    /// if it is missing or implausible. Cheaper than <see cref="PageCount"/> for large documents, but a damaged file
    /// may declare a wrong count, so only <see cref="PageCount"/> is guaranteed to match <see cref="Pages"/>. Once the
    /// pages have been read, this is <see cref="PageCount"/>.
    /// </summary>
    public int? DeclaredPageCount
    {
        get
        {
            if (_pages.IsValueCreated)
            {
                return _pages.Value.Length;
            }

            var count = Catalog.GetDictionary(PdfName.Pages)?.GetInteger(PdfName.Count, -1) ?? -1;
            return count >= 0 && count < Math.Max(_store.Count, 1) ? (int)count : null;
        }
    }

    /// <summary>The pages in order.</summary>
    public IReadOnlyList<PdfPage> Pages => _pages.Value;

    /// <summary>
    /// The terminal fields of the interactive form (AcroForm) in field-tree order, with names, types, values, options
    /// and the pages they appear on; empty if the document has no form. XFA-only forms are not read.
    /// </summary>
    public IReadOnlyList<PdfFormField> FormFields => _formFields.Value;

    /// <summary>
    /// The top-level bookmarks (document outline), each with its children, title and target page or URL; empty if the
    /// document has none. Named destinations and GoTo, GoToR, Launch and URI actions are resolved.
    /// </summary>
    public IReadOnlyList<PdfOutlineItem> Outlines => _outlines.Value;

    /// <summary>
    /// The embedded files (attachments): the entries of the /EmbeddedFiles name tree in name order, then files that
    /// only the catalog's /AF array lists. Empty if the document has none. File attachment annotations on pages are
    /// not included.
    /// </summary>
    public IReadOnlyList<PdfEmbeddedFile> EmbeddedFiles => _embeddedFiles.Value;

    /// <summary>
    /// The embedded file whose <see cref="PdfEmbeddedFile.Name"/> or <see cref="PdfEmbeddedFile.FileName"/> is
    /// <paramref name="name"/>, compared exactly first and then ignoring case; null if there is none.
    /// </summary>
    /// <example>
    /// <code>
    /// var xml = pdf.GetEmbeddedFile("factur-x.xml")?.GetData();
    /// </code>
    /// </example>
    public PdfEmbeddedFile? GetEmbeddedFile(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var files = _embeddedFiles.Value;
        return Find(StringComparison.Ordinal) ?? Find(StringComparison.OrdinalIgnoreCase);

        PdfEmbeddedFile? Find(StringComparison comparison)
        {
            foreach (var file in files)
            {
                if (string.Equals(file.Name, name, comparison) || string.Equals(file.FileName, name, comparison))
                {
                    return file;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The structured invoice of a hybrid PDF invoice (ZUGFeRD, Factur-X, XRechnung): the standard, profile and file
    /// name the XMP metadata declares (<c>fx:DocumentFileName</c> and its siblings) and the embedded file with the
    /// invoice XML. Without a declaration, the first embedded file with a usual invoice name (factur-x.xml,
    /// zugferd-invoice.xml, ZUGFeRD-invoice.xml, xrechnung.xml) is used. Null if the document has neither. Damaged
    /// metadata is treated as missing.
    /// </summary>
    /// <example>
    /// <code>
    /// var xml = pdf.ElectronicInvoice?.File?.GetData();
    /// </code>
    /// </example>
    public PdfElectronicInvoice? ElectronicInvoice => _invoice.Value;

    internal Navigation.NavigationReader Navigation => _navigation.Value;

    /// <summary>The raw XMP metadata stream of the catalog, or null.</summary>
    public byte[]? XmpMetadata => Catalog.GetStream(PdfName.Metadata)?.GetData();

    internal ObjectStore Store => _store;

    internal Text.StructureTree? Structure => _structure.Value;

    internal FontCache Fonts => _fonts;

    /// <summary>Reads the PDF file at <paramref name="path"/> into memory asynchronously and opens it. The file is closed when it has been read.</summary>
    /// <exception cref="PdfFormatException">The file is not a readable PDF.</exception>
    /// <exception cref="PdfEncryptedException">The file is encrypted and cannot be decrypted.</exception>
    public static async Task<PdfDocument> OpenAsync(string path, PdfReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return new PdfDocument(bytes, options);
    }

    /// <summary>Opens a PDF held in memory. The bytes are used in place and must not change while the document is in use.</summary>
    /// <exception cref="PdfFormatException">The data is not a readable PDF.</exception>
    /// <exception cref="PdfEncryptedException">The data is encrypted and cannot be decrypted.</exception>
    public static PdfDocument Open(ReadOnlyMemory<byte> data, PdfReadOptions? options = null) => new(data, options);

    /// <summary>Opens a PDF held in memory. The array is used in place and must not change while the document is in use.</summary>
    /// <exception cref="PdfFormatException">The data is not a readable PDF.</exception>
    /// <exception cref="PdfEncryptedException">The data is encrypted and cannot be decrypted.</exception>
    public static PdfDocument Open(byte[] data, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        return new PdfDocument(data, options);
    }

    /// <summary>Reads <paramref name="stream"/> to its end and opens the PDF it contains. The stream is not closed.</summary>
    /// <exception cref="PdfFormatException">The data is not a readable PDF.</exception>
    /// <exception cref="PdfEncryptedException">The data is encrypted and cannot be decrypted.</exception>
    public static PdfDocument Open(Stream stream, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new PdfDocument(ReadAll(stream), options);
    }

    /// <summary>Reads <paramref name="stream"/> to its end asynchronously and opens the PDF it contains. The stream is not closed.</summary>
    /// <exception cref="PdfFormatException">The data is not a readable PDF.</exception>
    /// <exception cref="PdfEncryptedException">The data is encrypted and cannot be decrypted.</exception>
    public static async Task<PdfDocument> OpenAsync(Stream stream, PdfReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = stream.CanSeek ? new MemoryStream((int)Math.Min(int.MaxValue, Math.Max(0, stream.Length - stream.Position))) : new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return new PdfDocument(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), options);
    }

    /// <summary>The indirect object with this number, or null if the document has none.</summary>
    public PdfObject? GetObject(int objectNumber) => _store.GetObject(objectNumber) is { } o and not PdfNull ? o : null;

    /// <summary>Resolves a <see cref="PdfReference"/> (repeatedly); other objects are returned unchanged.</summary>
    public PdfObject Resolve(PdfObject obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        return _store.Resolve(obj);
    }

    /// <summary>
    /// The text of all pages, separated by form feeds (<c>\f</c>). Pages are extracted in parallel when
    /// <see cref="PdfTextOptions.MaxDegreeOfParallelism"/> allows it.
    /// </summary>
    public string ExtractText(PdfTextOptions? options = null)
    {
        options ??= PdfTextOptions.Default;
        var pages = _pages.Value;
        var texts = new string[pages.Length];
        var parallelism = options.MaxDegreeOfParallelism <= 0 ? Environment.ProcessorCount : options.MaxDegreeOfParallelism;
        if (parallelism <= 1 || pages.Length < 2)
        {
            for (var i = 0; i < pages.Length; i++)
            {
                texts[i] = pages[i].ExtractText(options);
            }
        }
        else
        {
            Parallel.For(0, pages.Length, new ParallelOptions { MaxDegreeOfParallelism = parallelism }, i => texts[i] = pages[i].ExtractText(options));
        }

        return string.Join('\f', texts);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private static ReadOnlyMemory<byte> ReadAll(Stream stream)
    {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out var segment))
        {
            var start = (int)ms.Position;
            return segment.AsMemory(start, segment.Count - start).ToArray();
        }

        using var buffer = stream.CanSeek ? new MemoryStream((int)Math.Min(int.MaxValue, Math.Max(0, stream.Length - stream.Position))) : new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
    }

    private PdfPage[] LoadPages()
    {
        var pages = new List<PdfPage>();
        var root = Catalog.GetDictionary(PdfName.Pages);
        if (root is null)
        {
            return [];
        }

        var visited = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<(PdfDictionary Node, Inherited Inherited, int Depth)>();
        stack.Push((root, default, 0));
        while (stack.Count > 0)
        {
            var (node, inherited, depth) = stack.Pop();
            if (!visited.Add(node) || depth > 256)
            {
                continue;
            }

            inherited = inherited.With(node);
            var kids = node.GetArray(PdfName.Kids);
            var type = node.GetName(PdfName.Type);
            if (kids is not null && type != PdfName.Page)
            {
                for (var i = kids.Count - 1; i >= 0; i--)
                {
                    if (kids.Get(i) is PdfDictionary kid)
                    {
                        stack.Push((kid, inherited, depth + 1));
                    }
                }

                continue;
            }

            if (type is null || type == PdfName.Page || node.ContainsKey("Contents") || node.ContainsKey("MediaBox"))
            {
                pages.Add(new PdfPage(this, node, pages.Count + 1, inherited.Resources, inherited.MediaBox, inherited.CropBox, inherited.Rotate));
            }
        }

        return [.. pages];
    }

    private readonly record struct Inherited(PdfDictionary? Resources, PdfArray? MediaBox, PdfArray? CropBox, PdfObject? Rotate)
    {
        public Inherited With(PdfDictionary node) => new(
            node.GetDictionary(PdfName.Resources) ?? Resources,
            node.GetArray(PdfName.MediaBox) ?? MediaBox,
            node.GetArray(PdfName.CropBox) ?? CropBox,
            node.Get(PdfName.Rotate) ?? Rotate);
    }
}
