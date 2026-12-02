using System.Globalization;

namespace Hypapdf.Forms;

/// <summary>Walks the AcroForm field tree and resolves the inheritable attributes (/FT, /Ff, /V, /DV) of each terminal field.</summary>
internal static class FormReader
{
    private const int MaxDepth = 64;
    private const int RadioFlag = 1 << 15;
    private const int PushButtonFlag = 1 << 16;
    private const int ComboFlag = 1 << 17;

    public static IReadOnlyList<PdfFormField> Read(PdfDocument document)
    {
        var fields = document.Catalog.GetDictionary("AcroForm")?.GetArray("Fields");
        if (fields is null)
        {
            return [];
        }

        var context = new Context(document);
        var result = new List<PdfFormField>();
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields.Get(i) is PdfDictionary field)
            {
                Walk(field, string.Empty, default, context, result, 0);
            }
        }

        return result;
    }

    private static void Walk(PdfDictionary node, string parentName, Inherited inherited, Context context, List<PdfFormField> result, int depth)
    {
        if (depth > MaxDepth || !context.Visited.Add(node))
        {
            return;
        }

        var partial = node.GetText("T");
        var name = partial is null ? parentName : parentName.Length == 0 ? partial : parentName + "." + partial;
        inherited = new Inherited(
            node.Get("FT") as PdfName ?? inherited.Type,
            node.Get("Ff") is { IsNumber: true } ff ? (int)(long)ff.NumberValue : inherited.Flags,
            node.Get("V") ?? inherited.Value,
            node.Get("DV") ?? inherited.DefaultValue);

        var kids = node.GetArray("Kids");
        var widgets = new List<PdfDictionary>();
        var hasFieldKids = false;
        if (kids is not null)
        {
            for (var i = 0; i < kids.Count; i++)
            {
                if (kids.Get(i) is not PdfDictionary kid)
                {
                    continue;
                }

                var widgetRepeatingName = kid.GetName("Subtype") == "Widget" && partial is not null && kid.GetText("T") == partial;
                if (!widgetRepeatingName && (kid.ContainsKey("T") || (kid.ContainsKey("Kids") && !kid.ContainsKey("Rect"))))
                {
                    hasFieldKids = true;
                    Walk(kid, name, inherited, context, result, depth + 1);
                }
                else
                {
                    widgets.Add(kid);
                }
            }
        }

        if (hasFieldKids && widgets.Count == 0)
        {
            return;
        }

        if (widgets.Count == 0 && node.ContainsKey("Rect"))
        {
            widgets.Add(node);
        }

        result.Add(CreateField(node, name, inherited, widgets, context));
    }

    private static PdfFormField CreateField(PdfDictionary node, string name, Inherited inherited, List<PdfDictionary> widgetDicts, Context context)
    {
        var flags = inherited.Flags;
        var type = inherited.Type?.Value switch
        {
            "Tx" => PdfFormFieldType.Text,
            "Btn" => (flags & PushButtonFlag) != 0 ? PdfFormFieldType.PushButton
                : (flags & RadioFlag) != 0 ? PdfFormFieldType.RadioButton
                : PdfFormFieldType.CheckBox,
            "Ch" => (flags & ComboFlag) != 0 ? PdfFormFieldType.ComboBox : PdfFormFieldType.ListBox,
            "Sig" => PdfFormFieldType.Signature,
            _ => PdfFormFieldType.Unknown,
        };

        var isButton = type is PdfFormFieldType.CheckBox or PdfFormFieldType.RadioButton;
        var widgets = widgetDicts.Select(w => new PdfFormWidget(
            context.PageOf(w),
            PdfRectangle.FromArray(w.GetArray("Rect")) ?? default,
            isButton ? OnState(w) : null)).ToList();

        var options = ReadOptions(node.GetArray("Opt"));
        var values = Values(inherited.Value, options, type);
        if (isButton && values.Count == 0)
        {
            var state = widgetDicts.Select(w => w.GetName("AS")).FirstOrDefault(s => s is not null && s != "Off");
            values = state is null ? (widgetDicts.Count > 0 ? ["Off"] : []) : [state];
        }

        if (type == PdfFormFieldType.RadioButton && options.Count == 0)
        {
            options = widgets.Where(w => w.ExportValue is not null).Select(w => w.ExportValue!).Distinct().Select(v => new PdfFormOption(v, v)).ToList();
        }

        if (type == PdfFormFieldType.PushButton)
        {
            values = [];
        }

        var maxLength = node.Get("MaxLen") is { IsNumber: true } max ? (int?)(int)max.NumberValue : null;
        return new PdfFormField(node, name, type, flags, values, Values(inherited.DefaultValue, options, type), options, widgets, node.GetText("TU"), maxLength);
    }

    private static string? OnState(PdfDictionary widget)
    {
        if (widget.GetDictionary("AP")?.GetDictionary("N") is not { } normal)
        {
            return null;
        }

        foreach (var (key, _) in normal)
        {
            if (key.Value != "Off")
            {
                return key.Value;
            }
        }

        return null;
    }

    private static List<PdfFormOption> ReadOptions(PdfArray? opt)
    {
        var options = new List<PdfFormOption>();
        if (opt is null)
        {
            return options;
        }

        for (var i = 0; i < opt.Count; i++)
        {
            switch (opt.Get(i))
            {
                case PdfString s:
                    options.Add(new PdfFormOption(s.Text, s.Text));
                    break;
                case PdfArray { Count: >= 2 } pair:
                    var export = Text(pair.Get(0)) ?? string.Empty;
                    options.Add(new PdfFormOption(export, Text(pair.Get(1)) ?? export));
                    break;
            }
        }

        return options;
    }

    private static List<string> Values(PdfObject? value, List<PdfFormOption> options, PdfFormFieldType type)
    {
        var values = new List<string>();
        switch (value)
        {
            case null:
                break;
            case PdfArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (Text(array.Get(i)) is { } item)
                    {
                        values.Add(item);
                    }
                }

                break;
            default:
                if (Text(value) is { } text)
                {
                    values.Add(text);
                }

                break;
        }

        if (type == PdfFormFieldType.RadioButton || type == PdfFormFieldType.CheckBox)
        {
            for (var i = 0; i < values.Count; i++)
            {
                if (values[i].Length > 1 && values[i][0] == '/')
                {
                    values[i] = values[i][1..];
                }

                if (int.TryParse(values[i], NumberStyles.None, CultureInfo.InvariantCulture, out var index) && (uint)index < (uint)options.Count)
                {
                    values[i] = options[index].ExportValue;
                }
            }
        }

        return values;
    }

    private static string? Text(PdfObject? value) => value switch
    {
        PdfString s => s.Text,
        PdfName n => n.Value,
        { IsNumber: true } n => n.NumberValue.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    private readonly record struct Inherited(PdfName? Type, int Flags, PdfObject? Value, PdfObject? DefaultValue);

    private sealed class Context(PdfDocument document)
    {
        private Dictionary<PdfDictionary, int>? _pages;

        public HashSet<PdfDictionary> Visited { get; } = new(ReferenceEqualityComparer.Instance);

        public int PageOf(PdfDictionary widget)
        {
            _pages ??= BuildPageMap();
            if (_pages.TryGetValue(widget, out var number))
            {
                return number;
            }

            if (widget.GetDictionary("P") is { } pageDict)
            {
                foreach (var page in document.Pages)
                {
                    if (ReferenceEquals(page.Dictionary, pageDict))
                    {
                        return page.Number;
                    }
                }
            }

            return 0;
        }

        private Dictionary<PdfDictionary, int> BuildPageMap()
        {
            var map = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
            foreach (var page in document.Pages)
            {
                if (page.Dictionary.GetArray("Annots") is not { } annots)
                {
                    continue;
                }

                for (var i = 0; i < annots.Count; i++)
                {
                    if (annots.Get(i) is PdfDictionary annot)
                    {
                        map.TryAdd(annot, page.Number);
                    }
                }
            }

            return map;
        }
    }
}
