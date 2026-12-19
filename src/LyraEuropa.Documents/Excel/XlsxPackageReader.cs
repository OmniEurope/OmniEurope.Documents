// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using System.Xml;
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Excel;

/// <summary>Reads a .xlsx package into an empty workbook.</summary>
internal static class XlsxPackageReader
{
    private const string OfficeDocument = "/officeDocument";

    public static void Read(Stream stream, PackageLimits? limits, IXlsxBook workbook)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var zip = SafeZip.Open(stream, limits, leaveOpen: true);
        try
        {
            ReadPackage(zip, workbook);
        }
        catch (XmlException exception)
        {
            throw new DocumentFormatException("The workbook contains malformed XML.", exception);
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException)
        {
            // What the file declares and the model refuses: a cell outside the sheet, a range that is none, a sheet
            // name that is not valid or used twice, a negative frozen pane.
            throw new DocumentFormatException("The workbook is not valid: " + exception.Message, exception);
        }
    }

    private static void ReadPackage(SafeZip zip, IXlsxBook workbook)
    {
        var root = OpcRelationships.Read(zip, string.Empty);
        var workbookPath = root.Find(r => r.Type.EndsWith(OfficeDocument, StringComparison.Ordinal))?.Target ?? "xl/workbook.xml";
        if (!zip.Contains(workbookPath))
        {
            throw new DocumentFormatException("The package has no workbook part.");
        }

        ReadCoreProperties(zip, root, workbook);
        var relationships = OpcRelationships.Read(zip, workbookPath);
        var shared = ReadSharedStrings(zip, relationships.Find(r => r.Type.EndsWith("/sharedStrings", StringComparison.Ordinal))?.Target);
        var styles = XlsxStyleReader.Read(zip, relationships.Find(r => r.Type.EndsWith("/styles", StringComparison.Ordinal))?.Target);
        // Read only if a chart needs it: a damaged theme costs the charts their theme colours, nothing else.
        var palette = new Lazy<Charts.ChartPalette>(() => ReadPalette(zip, relationships, workbook));
        foreach (var (name, relationshipId) in ReadWorkbook(zip, workbookPath, workbook))
        {
            var target = relationships.Find(r => r.Id == relationshipId);
            if (target is null || !target.Type.EndsWith("/worksheet", StringComparison.Ordinal))
            {
                continue;
            }

            var sheet = workbook.AddWorksheet(name);
            new XlsxSheetReader(sheet, shared, styles).Read(zip, target.Target);
            XlsxChartReader.Read(zip, target.Target, sheet, palette);
        }

        XlsxChartReader.Fill(workbook);

        if (workbook.Worksheets.Count == 0)
        {
            throw new DocumentFormatException("The workbook has no worksheet.");
        }
    }

    // The colours of the workbook theme; the Office ones when there is none or it cannot be read (reported as a gap).
    private static Charts.ChartPalette ReadPalette(SafeZip zip, List<OpcRelationship> relationships, IXlsxBook workbook)
    {
        var theme = relationships.Find(r => r.Type.EndsWith("/theme", StringComparison.Ordinal) && !r.External)?.Target;
        try
        {
            return Charts.ChartPalette.FromTheme(theme is not null && zip.ReadBytes(theme) is { } bytes ? OpcPackage.ParseXml(theme, bytes, System.Xml.Linq.LoadOptions.None) : null);
        }
        catch (Exception exception) when (Charts.ChartReader.IsUnreadable(exception))
        {
            workbook.Context.Gaps.Add(DocumentGap.Of(Charts.ChartGapCodes.ReadThemeUnreadable));
            return Charts.ChartPalette.Default;
        }
    }

    private static List<(string Name, string RelationshipId)> ReadWorkbook(SafeZip zip, string path, IXlsxBook workbook)
    {
        var sheets = new List<(string, string)>();
        using var xml = zip.ReadXml(path)!;
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (xml.LocalName == "workbook" && xml.NamespaceURI == XlsxStrictProfile.MainNamespace)
            {
                throw XlsxStrictProfile.Unsupported();
            }

            if (xml.LocalName == "workbookPr")
            {
                workbook.Context.Date1904 = XlsxXml.IsTrue(xml.GetAttribute("date1904"));
            }
            else if (xml.LocalName == "sheet")
            {
                var id = xml.GetAttribute("id", "http://schemas.openxmlformats.org/officeDocument/2006/relationships");
                sheets.Add((xml.GetAttribute("name") ?? $"Sheet{sheets.Count + 1}", id ?? string.Empty));
            }
        }

        return sheets;
    }

    private static void ReadCoreProperties(SafeZip zip, List<OpcRelationship> root, IXlsxBook workbook)
    {
        var path = root.Find(r => r.Type.EndsWith("/core-properties", StringComparison.Ordinal))?.Target;
        using var xml = path is null ? null : zip.ReadXml(path);
        if (xml is null)
        {
            return;
        }

        xml.Read();
        while (!xml.EOF)
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName is "title" or "creator")
            {
                // ReadElementContentAsString already moves to the next node.
                var isTitle = xml.LocalName == "title";
                var value = xml.ReadElementContentAsString();
                if (isTitle)
                {
                    workbook.Title = value;
                }
                else
                {
                    workbook.Author = value;
                }

                continue;
            }

            xml.Read();
        }
    }

    private static List<string> ReadSharedStrings(SafeZip zip, string? path)
    {
        var strings = new List<string>();
        using var xml = path is null ? null : zip.ReadXml(path);
        if (xml is null)
        {
            return strings;
        }

        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "si")
            {
                strings.Add(XlsxXml.ReadRichText(xml));
            }
        }

        return strings;
    }
}
