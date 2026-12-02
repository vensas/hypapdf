using System.Xml;

namespace Hypapdf.Attachments;

/// <summary>Finds the invoice XML of a ZUGFeRD, Factur-X or XRechnung PDF from the XMP declaration or the usual file names.</summary>
internal static class InvoiceReader
{
    private const int MaxXmpCharacters = 16 * 1024 * 1024;

    private static readonly string[] UsualFileNames = ["factur-x.xml", "zugferd-invoice.xml", "ZUGFeRD-invoice.xml", "xrechnung.xml"];

    public static PdfElectronicInvoice? Read(PdfDocument document)
    {
        var declaration = ReadDeclaration(document);
        var file = declaration.FileName is { } declared ? document.GetEmbeddedFile(declared) : null;
        if (file is null)
        {
            foreach (var name in UsualFileNames)
            {
                file = document.GetEmbeddedFile(name);
                if (file is not null)
                {
                    break;
                }
            }
        }

        if (declaration.Standard == PdfInvoiceStandard.Unknown && file is null)
        {
            return null;
        }

        return new PdfElectronicInvoice(declaration.Standard, declaration.FileName, declaration.DocumentType, declaration.Version, declaration.ConformanceLevel, file);
    }

    internal static Declaration ReadDeclaration(PdfDocument document)
    {
        byte[]? xmp;
        try
        {
            xmp = document.XmpMetadata;
        }
        catch (PdfException)
        {
            return default;
        }

        return xmp is null ? default : Parse(xmp);
    }

    internal static Declaration Parse(byte[] xmp)
    {
        var result = default(Declaration);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = MaxXmpCharacters,
            MaxCharactersFromEntities = 1024,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            CloseInput = true,
        };

        try
        {
            using var reader = XmlReader.Create(new MemoryStream(xmp, writable: false), settings);
            var more = reader.Read();
            while (more)
            {
                if (reader.NodeType != XmlNodeType.Element)
                {
                    more = reader.Read();
                    continue;
                }

                if (reader.HasAttributes)
                {
                    while (reader.MoveToNextAttribute())
                    {
                        result = Apply(result, reader.NamespaceURI, reader.LocalName, reader.Value);
                    }

                    reader.MoveToElement();
                }

                if (!reader.IsEmptyElement && Standard(reader.NamespaceURI) != PdfInvoiceStandard.Unknown && IsProperty(reader.LocalName))
                {
                    var ns = reader.NamespaceURI;
                    var name = reader.LocalName;
                    result = Apply(result, ns, name, reader.ReadElementContentAsString());
                    more = !reader.EOF;
                    continue;
                }

                more = reader.Read();
            }
        }
        catch (XmlException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        return result;
    }

    private static Declaration Apply(Declaration result, string ns, string name, string value)
    {
        var standard = Standard(ns);
        if (standard == PdfInvoiceStandard.Unknown || (result.Standard != PdfInvoiceStandard.Unknown && result.Standard != standard))
        {
            return result;
        }

        value = value.Trim();
        if (value.Length == 0)
        {
            return result;
        }

        return name switch
        {
            "DocumentFileName" => result with { Standard = standard, FileName = result.FileName ?? value },
            "DocumentType" => result with { Standard = standard, DocumentType = result.DocumentType ?? value },
            "Version" => result with { Standard = standard, Version = result.Version ?? value },
            "ConformanceLevel" => result with { Standard = standard, ConformanceLevel = result.ConformanceLevel ?? value },
            _ => result,
        };
    }

    private static bool IsProperty(string name) => name is "DocumentFileName" or "DocumentType" or "Version" or "ConformanceLevel";

    private static PdfInvoiceStandard Standard(string ns) => ns switch
    {
        _ when ns.StartsWith("urn:factur-x:pdfa:CrossIndustryDocument:", StringComparison.OrdinalIgnoreCase) => PdfInvoiceStandard.FacturX,
        _ when ns.StartsWith("urn:zugferd:pdfa:CrossIndustryDocument:", StringComparison.OrdinalIgnoreCase) => PdfInvoiceStandard.Zugferd20,
        _ when ns.StartsWith("urn:ferd:pdfa:CrossIndustryDocument:", StringComparison.OrdinalIgnoreCase) => PdfInvoiceStandard.Zugferd1,
        _ => PdfInvoiceStandard.Unknown,
    };

    internal readonly record struct Declaration(PdfInvoiceStandard Standard, string? FileName, string? DocumentType, string? Version, string? ConformanceLevel);
}
