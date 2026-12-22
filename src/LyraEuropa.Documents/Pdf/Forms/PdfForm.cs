// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;
using LyraEuropa.Documents.Pdf.Text;

namespace LyraEuropa.Documents.Pdf.Forms;

/// <summary>
/// The interactive form of a PDF (AcroForm, ISO 32000-1 §12.7): reads its fields, fills them and flattens them.
/// Filling and flattening append an incremental update, so the original bytes, and the signatures they hold,
/// stay intact. Filling writes each value and a new appearance for every widget it changes (drawn with embedded
/// font subsets), so the value shows in viewers that do not regenerate appearances. Encrypted and damaged files
/// are refused with <see cref="NotSupportedException"/>.
/// </summary>
public static class PdfForm
{
    /// <summary>The terminal fields of the document's form, in field tree order (none when it has no form).</summary>
    public static IReadOnlyList<PdfFormField> Read(PdfDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var store = document.Store;
        return FormTree.Collect(document).Select(node => ToField(store, node)).ToList();
    }

    /// <summary>Writes values into fields by their full names and appends the update.</summary>
    /// <exception cref="ArgumentException">An unknown field, a push button or signature, a state or choice the field
    /// does not have, several values for a single choice, or a text longer than the field's maximum length.</exception>
    /// <exception cref="NotSupportedException">An encrypted or damaged file, or a field or widget written as a direct object.</exception>
    public static byte[] Fill(byte[] original, IEnumerable<PdfFieldValue> values, PdfFormFillOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(values);
        options ??= new PdfFormFillOptions();
        var filled = FormFiller.Fill(original, values, options.Fonts);
        return options.Flatten ? FormFlattener.Flatten(filled) : filled;
    }

    /// <summary>
    /// Draws every widget that is not hidden on its page with its current appearance, then removes the widgets and
    /// the form: the values become page content. A file without widgets comes back unchanged.
    /// </summary>
    /// <exception cref="NotSupportedException">An encrypted or damaged file, or a page written as a direct object.</exception>
    public static byte[] Flatten(byte[] original)
    {
        ArgumentNullException.ThrowIfNull(original);
        return FormFlattener.Flatten(original);
    }

    /// <summary>
    /// Gives a text or combo box field a format and appends the update: its format (<c>/AA /F</c>) and keystroke
    /// (<c>/AA /K</c>) JavaScript actions call the standard format functions, so conforming viewers show the value
    /// formatted and check what is typed; <see cref="PdfFieldFormat.None"/> removes both actions. The field's other
    /// actions are kept; its current appearance is not redrawn.
    /// </summary>
    /// <exception cref="ArgumentException">An unknown field, or a field that is not a text or combo box.</exception>
    /// <exception cref="NotSupportedException">An encrypted or damaged file, or a field written as a direct object.</exception>
    public static byte[] SetFormat(byte[] original, string fieldName, PdfFieldFormat format)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(fieldName);
        ArgumentNullException.ThrowIfNull(format);
        return FormFieldWriter.SetFormat(original, fieldName, format);
    }

    /// <summary>
    /// Adds an empty, unsigned signature field to a page and appends the update: a signature box (a grey frame)
    /// that viewers offer to sign, and that <see cref="Signing.PdfSigner.Sign"/> signs when
    /// <see cref="Signing.PdfSignatureOptions.FieldName"/> names it.
    /// </summary>
    /// <param name="original">The PDF.</param>
    /// <param name="name">The field name: not empty, without a dot, unused by the form.</param>
    /// <param name="pageNumber">The 1-based page that shows the box.</param>
    /// <param name="rectangle">The box, in the page's user space.</param>
    /// <param name="tooltip">The text viewers show over the box (<c>TU</c>), optional.</param>
    /// <exception cref="ArgumentException">An empty, dotted or already used name, or an empty rectangle.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A page number outside the document.</exception>
    /// <exception cref="NotSupportedException">An encrypted or damaged file, or a page written as a direct object.</exception>
    public static byte[] AddSignatureField(byte[] original, string name, int pageNumber, PdfRectangle rectangle, string? tooltip = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Contains('.', StringComparison.Ordinal))
        {
            throw new ArgumentException("A field name holds no dot: dots join the names of nested fields.", nameof(name));
        }

        if (rectangle.Right <= rectangle.Left || rectangle.Top <= rectangle.Bottom)
        {
            throw new ArgumentException("The signature box has no area.", nameof(rectangle));
        }

        return FormFieldWriter.AddSignatureField(original, name, pageNumber, rectangle, tooltip);
    }

    private static PdfFormField ToField(PdfObjectStore store, FormFieldNode node)
    {
        var values = node.Value switch
        {
            PdfArray array => array.Items.Select(i => FormFieldValues.Text(store, i)).OfType<string>().ToList(),
            var single => FormFieldValues.Text(store, single) is { } text ? [text] : new List<string>(),
        };
        var kind = node.Kind;
        var value = kind switch
        {
            PdfFieldKind.CheckBox or PdfFieldKind.RadioButton => values.FirstOrDefault() ?? "Off",
            PdfFieldKind.PushButton or PdfFieldKind.Signature => null,
            _ => values.FirstOrDefault(),
        };
        var widgets = node.Widgets.Select(w => new PdfFormWidget(w.PageNumber, AnnotationAppearance.Rectangle(store, w.Dictionary),
            kind is PdfFieldKind.CheckBox or PdfFieldKind.RadioButton ? FormFieldValues.OnState(store, w.Dictionary) : null, AppearanceText(store, w.Dictionary))).ToList();
        int? maxLength = node.MaxLen > 0 ? node.MaxLen : null;
        return new PdfFormField(node.Name, kind, value, value is null ? [] : kind is PdfFieldKind.ListBox ? values : [value],
            kind is PdfFieldKind.ListBox or PdfFieldKind.ComboBox ? FormFieldValues.Options(store, node.Dictionary) : [],
            widgets.Select(w => w.OnState).OfType<string>().Distinct(StringComparer.Ordinal).ToList(), widgets)
        {
            Flags = node.Flags,
            MaxLength = maxLength,
            Format = FieldFormatScript.Read(store, node),
        };
    }

    private static string AppearanceText(PdfObjectStore store, PdfDictionary widget)
    {
        try
        {
            return AnnotationAppearance.Normal(store, widget) is { } form ? SimpleTextOrder.Build(TextExtractor.Extract(store, form).Letters) : string.Empty;
        }
        catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
        {
            return string.Empty;
        }
    }
}
