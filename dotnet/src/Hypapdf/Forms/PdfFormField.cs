namespace Hypapdf;

/// <summary>The kind of an interactive form field.</summary>
public enum PdfFormFieldType
{
    /// <summary>A field type Hypapdf does not know.</summary>
    Unknown,

    /// <summary>A text field (/Tx).</summary>
    Text,

    /// <summary>A check box (/Btn).</summary>
    CheckBox,

    /// <summary>A group of radio buttons (/Btn with the radio flag); the value is the export value of the selected one.</summary>
    RadioButton,

    /// <summary>A push button (/Btn with the push-button flag); it has no value.</summary>
    PushButton,

    /// <summary>A combo box (/Ch with the combo flag).</summary>
    ComboBox,

    /// <summary>A list box (/Ch), possibly with several selected values.</summary>
    ListBox,

    /// <summary>A signature field (/Sig).</summary>
    Signature,
}

/// <summary>Where a field appears: a widget annotation on a page.</summary>
/// <param name="PageNumber">The 1-based number of the page that shows the widget, or 0 if it is on no page.</param>
/// <param name="Bounds">The widget rectangle in the page's user space.</param>
/// <param name="ExportValue">For check boxes and radio buttons, the state that means "on" for this widget; otherwise null.</param>
public sealed record PdfFormWidget(int PageNumber, PdfRectangle Bounds, string? ExportValue);

/// <summary>A terminal field of the document's interactive form (AcroForm), with inherited attributes resolved.</summary>
public sealed class PdfFormField
{
    private const int ReadOnlyFlag = 1;
    private const int RequiredFlag = 1 << 1;
    private const int MultilineFlag = 1 << 12;
    private const int PasswordFlag = 1 << 13;
    private const int MultiSelectFlag = 1 << 21;

    internal PdfFormField(
        PdfDictionary dictionary,
        string fullName,
        PdfFormFieldType type,
        int flags,
        IReadOnlyList<string> values,
        IReadOnlyList<string> defaultValues,
        IReadOnlyList<PdfFormOption> options,
        IReadOnlyList<PdfFormWidget> widgets,
        string? alternateName,
        int? maxLength)
    {
        Dictionary = dictionary;
        FullName = fullName;
        Type = type;
        Flags = flags;
        Values = values;
        DefaultValues = defaultValues;
        Options = options;
        Widgets = widgets;
        AlternateName = alternateName;
        MaxLength = maxLength;
    }

    /// <summary>The fully qualified name: the partial names of the field and its ancestors joined by dots.</summary>
    public string FullName { get; }

    /// <summary>The field's own partial name (the last part of <see cref="FullName"/>).</summary>
    public string Name => FullName[(FullName.LastIndexOf('.') + 1)..];

    /// <summary>The field type.</summary>
    public PdfFormFieldType Type { get; }

    /// <summary>
    /// The value as text: the text of a text field, the selected option of a choice field (several are joined by
    /// line feeds), the state name of a check box or radio group ("Off" when unchecked); null if the field has none.
    /// </summary>
    public string? Value => Values.Count == 0 ? null : string.Join('\n', Values);

    /// <summary>The values; several only for multi-select list boxes.</summary>
    public IReadOnlyList<string> Values { get; }

    /// <summary>The default values (/DV), used when the form is reset.</summary>
    public IReadOnlyList<string> DefaultValues { get; }

    /// <summary>For check boxes and radio groups: whether a box is on. Null for other field types.</summary>
    public bool? IsChecked => Type is PdfFormFieldType.CheckBox or PdfFormFieldType.RadioButton
        ? Value is { } v && v != "Off" && v.Length > 0
        : null;

    /// <summary>The options of a choice field (export value and display text), or the export values of a radio group.</summary>
    public IReadOnlyList<PdfFormOption> Options { get; }

    /// <summary>The widgets that show the field, with their page and rectangle.</summary>
    public IReadOnlyList<PdfFormWidget> Widgets { get; }

    /// <summary>The 1-based page of the first widget, or 0 if the field is on no page.</summary>
    public int PageNumber => Widgets.Count > 0 ? Widgets[0].PageNumber : 0;

    /// <summary>The user-facing name (/TU, often shown as a tooltip), or null.</summary>
    public string? AlternateName { get; }

    /// <summary>The maximum length of a text field (/MaxLen), or null.</summary>
    public int? MaxLength { get; }

    /// <summary>The field flags (/Ff), inherited if the field does not set them.</summary>
    public int Flags { get; }

    /// <summary>True if the user may not change the value.</summary>
    public bool IsReadOnly => (Flags & ReadOnlyFlag) != 0;

    /// <summary>True if the field must have a value when the form is submitted.</summary>
    public bool IsRequired => (Flags & RequiredFlag) != 0;

    /// <summary>True for a text field that may hold several lines.</summary>
    public bool IsMultiline => Type == PdfFormFieldType.Text && (Flags & MultilineFlag) != 0;

    /// <summary>True for a password text field (its value is usually empty in the file).</summary>
    public bool IsPassword => Type == PdfFormFieldType.Text && (Flags & PasswordFlag) != 0;

    /// <summary>True for a list box that allows several selected values.</summary>
    public bool IsMultiSelect => Type == PdfFormFieldType.ListBox && (Flags & MultiSelectFlag) != 0;

    /// <summary>The field dictionary.</summary>
    public PdfDictionary Dictionary { get; }

    /// <inheritdoc/>
    public override string ToString() => $"{FullName} ({Type}) = {Value}";
}

/// <summary>An option of a choice field or radio group.</summary>
/// <param name="ExportValue">The value stored in the field when the option is chosen.</param>
/// <param name="DisplayText">The text shown to the user (the export value if the file gives no separate text).</param>
public sealed record PdfFormOption(string ExportValue, string DisplayText);
