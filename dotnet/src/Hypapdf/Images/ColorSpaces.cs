namespace Hypapdf;

/// <summary>Describes colour spaces and converts samples to RGB or gray for PNG export.</summary>
internal static class ColorSpaces
{
    public static PdfObject? Resolve(PdfObject? space, PdfDictionary resources, int depth = 0)
    {
        if (depth < 8 && space is PdfName name && !IsDevice(name.Value) && resources.GetDictionary("ColorSpace")?.Get(name.Value) is { } named)
        {
            return Resolve(named, resources, depth + 1);
        }

        return space;
    }

    public static string Family(PdfObject? space, PdfDictionary resources) => Resolve(space, resources) switch
    {
        PdfName n => Expand(n.Value),
        PdfArray { Count: > 0 } a => (a.Get(0) as PdfName)?.Value is { } family ? Expand(family) : string.Empty,
        _ => string.Empty,
    };

    public static string Describe(PdfObject? space, PdfDictionary resources)
    {
        var resolved = Resolve(space, resources);
        var family = Family(resolved, resources);
        if (family == "Indexed" && resolved is PdfArray { Count: >= 2 } indexed)
        {
            return "Indexed " + Describe(indexed.Get(1), resources);
        }

        return family.Length == 0 ? "Unknown" : family;
    }

    public static int Components(PdfObject? space, PdfDictionary resources, int depth = 0)
    {
        var resolved = Resolve(space, resources);
        switch (Family(resolved, resources))
        {
            case "DeviceGray":
            case "CalGray":
            case "Indexed":
            case "Separation":
                return 1;
            case "DeviceRGB":
            case "CalRGB":
            case "Lab":
                return 3;
            case "DeviceCMYK":
                return 4;
            case "ICCBased":
                var n = ((resolved as PdfArray)?.Get(1) as PdfStream)?.Dictionary.GetInteger(PdfName.N, 0) ?? 0;
                if (n is 1 or 3 or 4)
                {
                    return (int)n;
                }

                var alternate = ((resolved as PdfArray)?.Get(1) as PdfStream)?.Dictionary.Get("Alternate");
                return alternate is not null && depth < 8 ? Components(alternate, resources, depth + 1) : 3;
            case "DeviceN":
                return (resolved as PdfArray)?.Get(1) is PdfArray names ? Math.Max(1, names.Count) : 1;
            default:
                return 1;
        }
    }

    /// <summary>The space PNG export works in after resolving ICC-based spaces: DeviceGray, DeviceRGB, DeviceCMYK or Indexed.</summary>
    public static string PngFamily(PdfObject? space, PdfDictionary resources)
    {
        var family = Family(space, resources);
        if (family == "ICCBased")
        {
            return Components(space, resources) switch
            {
                1 => "DeviceGray",
                4 => "DeviceCMYK",
                _ => "DeviceRGB",
            };
        }

        return family switch
        {
            "CalGray" => "DeviceGray",
            "CalRGB" => "DeviceRGB",
            _ => family,
        };
    }

    private static bool IsDevice(string name) => name is "DeviceGray" or "DeviceRGB" or "DeviceCMYK" or "G" or "RGB" or "CMYK" or "Pattern";

    private static string Expand(string name) => name switch
    {
        "G" => "DeviceGray",
        "RGB" => "DeviceRGB",
        "CMYK" => "DeviceCMYK",
        "I" => "Indexed",
        _ => name,
    };
}
