namespace Hypapdf.Tests;

public class FormTests
{
    [Fact]
    public async Task ReadsFormMadeByReportLabAndFilledByPypdf()
    {
        using var pdf = await PdfDocument.OpenAsync(Path.Combine(AppContext.BaseDirectory, "testdata", "acroform.pdf"));
        var fields = pdf.FormFields.ToDictionary(f => f.FullName);
        Assert.Equal(8, fields.Count);

        var name = fields["name"];
        Assert.Equal(PdfFormFieldType.Text, name.Type);
        Assert.Equal("Erika Mustermann", name.Value);
        Assert.Equal("Full name", name.AlternateName);
        Assert.Equal(1, name.PageNumber);
        Assert.Equal(72, name.Widgets[0].Bounds.Left, 1);
        Assert.Null(name.IsChecked);

        Assert.True(fields["comments"].IsMultiline);
        Assert.Equal("Line one\nLine two", fields["comments"].Value);

        Assert.Equal(PdfFormFieldType.CheckBox, fields["subscribe"].Type);
        Assert.False(fields["subscribe"].IsChecked);
        Assert.True(fields["terms"].IsChecked);

        var size = fields["size"];
        Assert.Equal(PdfFormFieldType.RadioButton, size.Type);
        Assert.Equal("large", size.Value);
        Assert.True(size.IsChecked);
        Assert.Equal(2, size.Widgets.Count);
        Assert.Equal(["small", "large"], size.Options.Select(o => o.ExportValue));

        var country = fields["country"];
        Assert.Equal(PdfFormFieldType.ComboBox, country.Type);
        Assert.Equal("DE", country.Value);
        Assert.Contains(country.Options, o => o.ExportValue == "DE" && o.DisplayText == "Germany");

        var colors = fields["colors"];
        Assert.Equal(PdfFormFieldType.ListBox, colors.Type);
        Assert.True(colors.IsMultiSelect);
        Assert.Equal(["green"], colors.Values);

        var date = fields["signature_date"];
        Assert.True(date.IsReadOnly);
        Assert.Equal(2, date.PageNumber);
        Assert.Equal("2026-12-02", date.Value);
    }

    [Fact]
    public void NestedNamesInheritanceAndRadioIndexes()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [30 0 R 40 0 R 50 0 R 60 0 R] >> >>");
        pdf.Add(10, "<< /Type /Page /Parent 2 0 R /Contents 11 0 R /Annots [32 0 R 33 0 R 41 0 R 42 0 R] >>");
        pdf.Add(30, "<< /T (person) /FT /Tx /Ff 2 /Kids [31 0 R] >>");
        pdf.Add(31, "<< /T (address) /V (Main St 1) /MaxLen 40 /Kids [32 0 R 33 0 R] >>");
        pdf.Add(32, "<< /Type /Annot /Subtype /Widget /Rect [10 10 110 30] /P 10 0 R >>");
        pdf.Add(33, "<< /Type /Annot /Subtype /Widget /Rect [10 40 110 60] >>");
        pdf.Add(40, "<< /T (choice) /FT /Btn /Ff 49152 /V /1 /DV /0 /Opt [(Yes please) (No thanks)] /Kids [41 0 R 42 0 R] >>");
        pdf.Add(41, "<< /Type /Annot /Subtype /Widget /Rect [10 70 20 80] /AS /Off /AP << /N << /0 43 0 R /Off 43 0 R >> >> >>");
        pdf.Add(42, "<< /Type /Annot /Subtype /Widget /Rect [30 70 40 80] /AS /1 /AP << /N << /1 43 0 R /Off 43 0 R >> >> >>");
        pdf.AddStream(43, "/Type /XObject /Subtype /Form /BBox [0 0 10 10]", TestPdf.Ascii(""));
        pdf.Add(50, "<< /T (box) /FT /Btn /Rect [0 0 10 10] /AS /On /AP << /N << /On 43 0 R /Off 43 0 R >> >> >>");
        pdf.Add(60, "<< /T (loop) /Kids [60 0 R] >>");
        using var doc = PdfDocument.Open(pdf.Build());
        var fields = doc.FormFields;
        Assert.Equal(["person.address", "choice", "box"], fields.Select(f => f.FullName));

        var address = fields[0];
        Assert.Equal("address", address.Name);
        Assert.Equal(PdfFormFieldType.Text, address.Type);
        Assert.True(address.IsRequired);
        Assert.Equal("Main St 1", address.Value);
        Assert.Equal(40, address.MaxLength);
        Assert.Equal([1, 1], address.Widgets.Select(w => w.PageNumber));

        var choice = fields[1];
        Assert.Equal(PdfFormFieldType.RadioButton, choice.Type);
        Assert.Equal("No thanks", choice.Value);
        Assert.Equal(["Yes please"], choice.DefaultValues);
        Assert.Equal(["0", "1"], choice.Widgets.Select(w => w.ExportValue));

        var box = fields[2];
        Assert.Equal(PdfFormFieldType.CheckBox, box.Type);
        Assert.Equal("On", box.Value);
        Assert.True(box.IsChecked);
        Assert.Equal(0, box.PageNumber);

        Assert.Contains("person.address (Text) = Main St 1", address.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void PushButtonsSignaturesAndNoForm()
    {
        var pdf = TestPdf.WithPages("x");
        pdf.Add(1, "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [30 0 R 31 0 R 32 0 R 33 0 R 34 0 R] >> >>");
        pdf.Add(30, "<< /T (submit) /FT /Btn /Ff 65536 /Rect [0 0 1 1] /V /Yes >>");
        pdf.Add(31, "<< /T (sig) /FT /Sig /Rect [0 0 1 1] >>");
        pdf.Add(33, "<< /T (other) /FT /Foo /V 5 >>");
        pdf.Add(34, "<< /T (group) /FT /Btn /Ff 49152 /V /B /Kids [35 0 R 36 0 R] >>");
        pdf.Add(35, "<< /T (group) /Subtype /Widget /Rect [0 0 1 1] /AS /Off /AP << /N << /A 37 0 R /Off 37 0 R >> >> >>");
        pdf.Add(36, "<< /T (group) /Subtype /Widget /Rect [2 0 3 1] /AS /B /AP << /N << /B 37 0 R /Off 37 0 R >> >> >>");
        pdf.AddStream(37, "/Subtype /Form /BBox [0 0 1 1]", TestPdf.Ascii(""));
        pdf.Add(32, "<< /T (pick) /FT /Ch /Ff 131072 /Opt [[(a) (Apple)] (b)] /V (a) /DV [(b)] >>");
        using var doc = PdfDocument.Open(pdf.Build());
        Assert.Equal(PdfFormFieldType.PushButton, doc.FormFields[0].Type);
        Assert.Null(doc.FormFields[0].Value);
        Assert.Equal(PdfFormFieldType.Signature, doc.FormFields[1].Type);
        Assert.Equal([new PdfFormOption("a", "Apple"), new PdfFormOption("b", "b")], doc.FormFields[2].Options);
        Assert.Equal(["b"], doc.FormFields[2].DefaultValues);
        Assert.Empty(doc.FormFields[2].Widgets);
        Assert.Equal(PdfFormFieldType.Unknown, doc.FormFields[3].Type);
        Assert.Equal("5", doc.FormFields[3].Value);
        var group = doc.FormFields[4];
        Assert.Equal("group", group.FullName);
        Assert.Equal("B", group.Value);
        Assert.Equal(["A", "B"], group.Options.Select(o => o.ExportValue));

        using var plain = PdfDocument.Open(TestPdf.WithPages("x").Build());
        Assert.Empty(plain.FormFields);
    }
}
