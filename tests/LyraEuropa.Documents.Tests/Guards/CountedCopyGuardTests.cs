// SPDX-License-Identifier: EUPL-1.2
using System.Text.RegularExpressions;

namespace LyraEuropa.Documents.Tests.Guards;

/// <summary>
/// All that copies pages goes through the objects of a document by <c>CountedObjects</c>, which counts them: these sources reach
/// the items of an array, the entries of a dictionary, the data of a stream or the object store by themselves only in the lines
/// below. When this fails, read through <c>CountedObjects</c>; add a line here only for what is counted next to it, or comes
/// from no document.
/// </summary>
public sealed class CountedCopyGuardTests
{
    private static readonly string[] Sources = ["ContentPart.cs", "ContentUse.cs", "ContentUses.cs", "PageSurvey.cs", "PdfObjectCopier.cs", "Type3Names.cs", "UsedResources.cs"];

    private static readonly string[] Allowed =
    [
        // The operands of a content, counted while they are read.
        "foreach (var item in array.Items)",
        // What the copy without a selection reads, and the two methods that count.
        "return new PdfArray((_selection?.ItemsOf(array) ?? array.Items).Where(item => !Purged(store, item)).Select(item => Copy(store, item, pages, depth + 1)));",
        "private IReadOnlyList<KeyValuePair<string, PdfObject>> Entries(PdfDictionary dictionary) => _objects?.Entries(dictionary) ?? dictionary.Entries;",
        "private PdfObject? Resolve(PdfObjectStore store, PdfObject? value) => _objects is null ? store.Resolve(value) : _objects.Resolve(value);",
        // Data counted on the line before.
        "var streamCopy = new PdfStream(source.Data);",
        "_objects?.Budget.Write(source.Data.LongLength);",
        // Copies, not objects of the document.
        "var kept = objects.Get<PdfArray>(source, \"Fields\") is { } fields ? ((PdfArray)Copy(store, fields, NoPages, 0)).Items.Where(f => f is not PdfNull).ToList() : [];",
        "var written = (PdfDictionary)target.Get(font.Copy)!;",
        "form.Set(\"DR\", used.Entries.Count > 0 ? new PdfDictionary().Set(\"Font\", used) : null);",
        // Only how many there are, and the store given to a decoder whose reading is counted first.
        "_names = new(() => Read(objects, font, _drawings?.Entries.Count ?? 0));",
        "var decoder = new PdfFontDecoder(objects.Store, named);",
        "if (objects.Get<PdfDictionary>(content, \"Resources\") is { Entries.Count: > 0 })",
        // The catalog and the pages, read when the document was opened; the store as the name of the document.
        "Objects = new CountedObjects(document.Store, budget ?? new CopyBudget());",
        "var catalog = document.Store.Catalog;",
        "_used = new UsedResources(selection.Objects, selection.Uses, target, value => Copy(selection.Objects.Store, value, NoPages, 0));",
        "var (store, objects) = (selection.Objects.Store, selection.Objects);",
        "var store = page.Store;",
        "public PdfReference? Reserve(PdfPage page) => page.Reference is { } reference ? Map(page.Store, reference) : null;",
        "_copied[(page.Store, reference.Number)] = copy;",
        "_copied.Select(c => (c.Key.Item1.Resolve(new PdfReference(c.Key.Item2, 0)) ?? PdfNull.Instance, c.Value.Number)).Concat(_replaced.Select(r => (_replacements[r.Key], r.Value.Number)));",
        "target.Set(item.Target, Copy(item.Store, item.Source, item.Pages, 0));",
    ];

    // The members of the objects and of the store, but those of CountedObjects, always named so.
    private static readonly Regex Direct = new(@"(?<!\b(_objects\?|_objects|objects|Objects))\.(Items|Entries|Data|Resolve|Get|ReadBytes|DecodeBytes|Decode)\b|\.Store\b|\{ Entries\b", RegexOptions.CultureInvariant);

    [Fact]
    public void Copying_pages_reads_the_document_only_where_it_is_counted()
    {
        var folder = Path.Combine(FileSizeGuardTests.RepositoryRoot(), "src", "LyraEuropa.Documents", "Pdf", "Editing");

        var direct = Sources.SelectMany(source => File.ReadAllLines(Path.Combine(folder, source)))
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith("//", StringComparison.Ordinal) && Direct.IsMatch(line))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal([], direct.Except(Allowed));
        Assert.Equal([], Allowed.Except(direct));
    }
}
