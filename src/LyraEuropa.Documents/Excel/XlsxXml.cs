// SPDX-License-Identifier: EUPL-1.2
using System.Globalization;
using System.Text;
using System.Xml;
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Excel;

/// <summary>The SpreadsheetML value readers shared by the package, sheet and style readers.</summary>
internal static class XlsxXml
{
    /// <summary>Reads the text of an <c>si</c> or <c>is</c> element: its <c>t</c> and the <c>t</c> of its runs,
    /// skipping phonetic runs.</summary>
    public static string ReadRichText(XmlReader xml)
    {
        if (xml.IsEmptyElement)
        {
            return string.Empty;
        }

        var text = new StringBuilder();
        var depth = xml.Depth;
        xml.Read();
        while (!xml.EOF && xml.Depth > depth)
        {
            if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "rPh")
            {
                xml.Skip();
            }
            else if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "t")
            {
                text.Append(xml.ReadElementContentAsString());
            }
            else
            {
                xml.Read();
            }
        }

        return OpenXmlPackageWriter.UnescapeOfficeText(text.ToString());
    }

    public static bool IsTrue(string? value) => value is "1" or "true" or "on";

    public static double ParseDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0;
}
