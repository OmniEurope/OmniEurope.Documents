// SPDX-License-Identifier: EUPL-1.2
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography;
using LyraEuropa.Documents.Pdf.Forms;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Signing;
using LyraEuropa.Documents.Pdf.Text;
using LyraEuropa.Documents.Pdf;

namespace LyraEuropa.Documents.Tests.Pdf;

public sealed class PdfFormFormatTests
{
    private static string Js(string script) => "<< /S /JavaScript /JS (" + script.Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal) + ") >>";

    private static string Text(string name, int top, string actions) =>
        $"<< /Type /Annot /Subtype /Widget /FT /Tx /T ({name}) /Rect [10 {top - 16} 190 {top}] /DA (/Helv 10 Tf 0 g) /F 4 /P 3 0 R {actions} >>";

    // Text fields whose format and keystroke actions are written the ways producers write them: text strings and a
    // stream, an indirect action dictionary, single quotes, extra spaces, scripts that are not a single standard call.
    private static byte[] Source() => RawPdf.Objects(
        "<< /Type /Catalog /Pages 2 0 R /AcroForm 5 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << >> /Contents 4 0 R /Annots [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 12 0 R 13 0 R] >>",
        RawPdf.Stream(string.Empty, RawPdf.Ascii("0 g")),
        "<< /Fields [6 0 R 7 0 R 8 0 R 9 0 R 10 0 R 11 0 R 12 0 R 13 0 R] /DA (/Helv 0 Tf 0 g) /DR << /Font << /Helv 14 0 R >> >> >>",
        Text("birth", 195, "/AA << /F " + Js("AFDate_FormatEx(\"dd/mm/yyyy\");") + " /K " + Js("AFDate_KeystrokeEx(\"dd/mm/yyyy\");") + " >>"),
        Text("amount", 175, "/AA 15 0 R"),
        Text("rate", 155, "/AA << /F << /S /JavaScript /JS 16 0 R >> >>"),
        Text("hour", 135, "/AA << /F " + Js("AFTime_Format(2)") + " >>"),
        Text("zip", 115, "/AA << /K " + Js("AFSpecial_Keystroke(1);") + " >>"),
        Text("day", 95, "/AA << /K " + Js("AFDate_KeystrokeEx( 'd mmmm yyyy' ) ;") + " >>"),
        Text("custom", 75, "/AA << /F " + Js("AFDate_FormatEx(\"dd/mm/yyyy\"); event.value = 1;") + " /K " + Js("myCheck()") + " >>"),
        Text("plain", 55, string.Empty),
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        "<< /F " + Js("AFNumber_Format(2, 2, 0, 0, \"EUR \", true);") + " /C " + Js("AFSimple_Calculate(\"SUM\", [\"plain\"]);") + " >>",
        RawPdf.Stream(string.Empty, RawPdf.Ascii("  AFPercent_Format( 1 , 0 ) ; ")));

    private static Dictionary<string, PdfFormField> Fields(byte[] pdf) => PdfForm.Read(PdfDocument.Open(pdf)).ToDictionary(f => f.Name);

    [Fact]
    public void Formats_are_read_from_the_standard_format_and_keystroke_scripts()
    {
        var fields = Fields(Source());

        Assert.Equal(PdfFieldFormat.Date("dd/mm/yyyy"), fields["birth"].Format);
        Assert.Equal(PdfFieldFormat.Number(2, PdfNumberSeparatorStyle.DotGroupsCommaDecimals, PdfNegativeStyle.MinusSign, "EUR ", true), fields["amount"].Format);
        Assert.Equal(PdfFieldFormat.Percent(1, PdfNumberSeparatorStyle.CommaGroupsDotDecimals), fields["rate"].Format);
        Assert.Equal(PdfFieldFormat.Time("HH:MM:ss"), fields["hour"].Format);
        Assert.Equal(PdfFieldFormat.Special(PdfSpecialFormat.ZipCodePlus4), fields["zip"].Format);
        Assert.Equal(PdfFieldFormat.Date("d mmmm yyyy"), fields["day"].Format);
        Assert.Equal(PdfFieldFormat.None, fields["custom"].Format);
        Assert.Equal(PdfFieldFormatKind.None, fields["plain"].Format.Kind);
    }

    [Theory]
    [InlineData("AFDate_Format(1)", PdfFieldFormatKind.Date, "m/d/yy")]
    [InlineData("AFDate_Keystroke( 13 );", PdfFieldFormatKind.Date, "m/d/yy HH:MM")]
    [InlineData("AFTime_FormatEx('h:MM tt')", PdfFieldFormatKind.Time, "h:MM tt")]
    [InlineData("AFTime_Keystroke(1)", PdfFieldFormatKind.Time, "h:MM tt")]
    [InlineData("AFNumber_Keystroke(0, 1, 2, 0, \"\", false)", PdfFieldFormatKind.Number, null)]
    [InlineData("AFPercent_Keystroke(2, 3)", PdfFieldFormatKind.Percent, null)]
    [InlineData("AFSpecial_Format(3);", PdfFieldFormatKind.Special, null)]
    public void Each_standard_function_is_understood(string script, PdfFieldFormatKind kind, string? pattern)
    {
        var format = FieldFormatScript.Parse(script);

        Assert.Equal((kind, pattern), (format!.Kind, format.Pattern));
    }

    [Theory]
    [InlineData("AFDate_Format(14)")]
    [InlineData("AFDate_FormatEx(dd)")]
    [InlineData("AFDate_FormatEx(\"dd\", 1)")]
    [InlineData("AFDate_FormatEx(\"unterminated)")]
    [InlineData("AFNumber_Format(2, 9, 0, 0, \"\", true)")]
    [InlineData("AFNumber_Format(2, 0, 0, 0, EUR, true)")]
    [InlineData("AFNumber_Format(2, 0, 0, 0, \"\", maybe)")]
    [InlineData("AFNumber_Format(11, 0)")]
    [InlineData("AFPercent_Format(-1, 0)")]
    [InlineData("AFSpecial_Format(4)")]
    [InlineData("AFSpecial_Format(1) x")]
    [InlineData("event.value = AFDate_FormatEx(\"dd\")")]
    [InlineData("")]
    public void Scripts_that_are_not_a_single_standard_call_have_no_format(string script) => Assert.Null(FieldFormatScript.Parse(script));

    [Fact]
    public void Actions_that_are_not_readable_javascript_have_no_format()
    {
        var pdf = RawPdf.Objects(
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R 5 0 R 6 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [4 0 R 5 0 R 6 0 R] >>",
            Text("link", 190, "/AA << /F << /S /URI /URI (https://example.invalid) >> >>"),
            Text("broken", 170, "/AA << /F << /S /JavaScript /JS 7 0 R >> >>"),
            Text("number", 150, "/AA << /F << /S /JavaScript /JS 12 >> /K " + Js("AFNumber_Keystroke(1, 0, 0, 0, \"\", true)") + " >>"),
            RawPdf.Stream("/Filter /FlateDecode", RawPdf.Ascii("not deflated")));

        var fields = Fields(pdf);

        Assert.Equal(PdfFieldFormat.None, fields["link"].Format);
        Assert.Equal(PdfFieldFormat.None, fields["broken"].Format);
        Assert.Equal(PdfFieldFormat.Number(1), fields["number"].Format);
    }

    [Fact]
    public void Set_format_round_trips_and_keeps_the_other_actions()
    {
        PdfFieldFormat[] formats =
        [
            PdfFieldFormat.Number(2, PdfNumberSeparatorStyle.ApostropheGroupsDotDecimals, PdfNegativeStyle.RedParentheses, "€ \"x\"", false),
            PdfFieldFormat.Number(0),
            PdfFieldFormat.Percent(3, PdfNumberSeparatorStyle.CommaDecimals),
            PdfFieldFormat.Date("dd/mm/yyyy"),
            PdfFieldFormat.Time("h:MM tt"),
            PdfFieldFormat.Special(PdfSpecialFormat.PhoneNumber),
        ];
        var source = Source();

        foreach (var format in formats)
        {
            var updated = PdfForm.SetFormat(source, "amount", format);
            Assert.Equal(source, updated[..source.Length]);
            Assert.Equal(format, Fields(updated)["amount"].Format);
        }

        var cleared = PdfForm.SetFormat(source, "amount", PdfFieldFormat.None);
        var document = PdfDocument.Open(cleared);
        var actions = document.Store.Get<PdfDictionary>(FormTree.Collect(document).Single(f => f.Name == "amount").Dictionary, "AA")!;
        Assert.Equal(["C"], actions.Entries.Select(e => e.Key));
        Assert.Equal(PdfFieldFormat.None, Fields(cleared)["amount"].Format);
        var noActions = PdfDocument.Open(PdfForm.SetFormat(source, "birth", PdfFieldFormat.None));
        Assert.Null(noActions.Store.Get(FormTree.Collect(noActions)[0].Dictionary, "AA"));
        Assert.Equal(PdfFieldFormat.Date("yyyy-mm-dd"), Fields(PdfForm.SetFormat(source, "plain", PdfFieldFormat.Date("yyyy-mm-dd")))["plain"].Format);
    }

    [Fact]
    public void Set_format_refuses_unknown_fields_and_fields_without_text()
    {
        Assert.Throws<ArgumentException>(() => PdfForm.SetFormat(Source(), "missing", PdfFieldFormat.Number(2)));
        var signed = PdfForm.AddSignatureField(Source(), "approver", 1, new PdfRectangle(10, 10, 100, 30));
        Assert.Throws<ArgumentException>(() => PdfForm.SetFormat(signed, "approver", PdfFieldFormat.Number(2)));
        Assert.Throws<ArgumentException>(() => PdfFieldFormat.Date(" "));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfFieldFormat.Number(11));
    }

    [Fact]
    public void Typed_values_are_written_with_the_field_format_and_survive_flattening()
    {
        PdfFieldValue[] values =
        [
            PdfFieldValue.Date("birth", new DateOnly(2026, 12, 11)),
            PdfFieldValue.Number("amount", -1234.5m),
            PdfFieldValue.Number("rate", 0.255m),
            PdfFieldValue.Date("hour", new DateTime(2026, 12, 11, 9, 5, 7, DateTimeKind.Unspecified)),
            PdfFieldValue.Date("plain", new DateOnly(2026, 1, 2)),
            new("custom", "as given"),
        ];
        var filled = PdfForm.Fill(Source(), values);

        var fields = Fields(filled);
        Assert.Equal("11/12/2026", fields["birth"].Value);
        Assert.Equal("11/12/2026", fields["birth"].Widgets[0].AppearanceText);
        Assert.Equal("-1234.5", fields["amount"].Value);
        Assert.Equal("-EUR 1.234,50", fields["amount"].Widgets[0].AppearanceText);
        Assert.Equal(("0.255", "25.5%"), (fields["rate"].Value, fields["rate"].Widgets[0].AppearanceText));
        Assert.Equal("09:05:07", fields["hour"].Value);
        Assert.Equal("2026-01-02", fields["plain"].Value);
        Assert.Equal("as given", fields["custom"].Value);

        var text = PdfDocument.Open(PdfForm.Flatten(filled)).GetPage(1).Text;
        Assert.Contains("11/12/2026", text, StringComparison.Ordinal);
        Assert.Contains("-EUR 1.234,50", text, StringComparison.Ordinal);
        Assert.Contains("25.5%", text, StringComparison.Ordinal);
        Assert.Contains("09:05:07", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_date_for_a_number_field_and_a_number_for_a_date_field_are_refused()
    {
        Assert.Throws<ArgumentException>(() => PdfForm.Fill(Source(), [PdfFieldValue.Date("amount", new DateOnly(2026, 1, 1))]));
        Assert.Throws<ArgumentException>(() => PdfForm.Fill(Source(), [PdfFieldValue.Number("birth", 1m)]));
    }

    [Theory]
    [InlineData("dd/mm/yyyy", "05/03/2026")]
    [InlineData("d/m/yy", "5/3/26")]
    [InlineData("ddd d mmm yyyy", "Thu 5 Mar 2026")]
    [InlineData("dddd d mmmm yyyy", "Thursday 5 March 2026")]
    [InlineData("h:MM tt", "2:07 pm")]
    [InlineData("hh:MM:ss t", "02:07:09 p")]
    [InlineData("HH:MM:ss", "14:07:09")]
    [InlineData("H.M.s y yyy", "14.7.9 y yyy")]
    public void Date_patterns_use_the_format_function_tokens(string pattern, string expected) =>
        Assert.Equal(expected, FieldValueFormatter.Date(new DateTime(2026, 3, 5, 14, 7, 9, DateTimeKind.Unspecified), pattern));

    [Fact]
    public void Midnight_and_noon_are_twelve_in_a_twelve_hour_pattern() =>
        Assert.Equal("12:00 am 12:00 pm", FieldValueFormatter.Date(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified), "h:MM tt") + " "
            + FieldValueFormatter.Date(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Unspecified), "h:MM tt"));

    [Theory]
    [InlineData(1234567.891, PdfNumberSeparatorStyle.CommaGroupsDotDecimals, PdfNegativeStyle.MinusSign, null, true, "1,234,567.89")]
    [InlineData(1234567.891, PdfNumberSeparatorStyle.DotDecimals, PdfNegativeStyle.MinusSign, null, true, "1234567.89")]
    [InlineData(-1234.5, PdfNumberSeparatorStyle.DotGroupsCommaDecimals, PdfNegativeStyle.Parentheses, " €", false, "(1.234,50 €)")]
    [InlineData(-1234.5, PdfNumberSeparatorStyle.CommaDecimals, PdfNegativeStyle.Red, "$", true, "-$1234,50")]
    [InlineData(1234.5, PdfNumberSeparatorStyle.ApostropheGroupsDotDecimals, PdfNegativeStyle.MinusSign, null, true, "1'234.50")]
    [InlineData(-0.001, PdfNumberSeparatorStyle.CommaGroupsDotDecimals, PdfNegativeStyle.MinusSign, null, true, "0.00")]
    [InlineData(0.125, PdfNumberSeparatorStyle.CommaGroupsDotDecimals, PdfNegativeStyle.MinusSign, null, true, "0.13")]
    public void Numbers_use_the_separator_currency_and_negative_styles(double value, PdfNumberSeparatorStyle separator, PdfNegativeStyle negative, string? currency,
        bool prepend, string expected) =>
        Assert.Equal(expected, FieldValueFormatter.Number((decimal)value, PdfFieldFormat.Number(2, separator, negative, currency, prepend)));

    [Fact]
    public void Numbers_without_decimals_have_no_decimal_mark() =>
        Assert.Equal("1,235", FieldValueFormatter.Number(1234.5m, PdfFieldFormat.Number(0)));
}

public sealed class PdfSignatureFieldTests
{
    private static readonly Lazy<X509Certificate2> Certificate = new(() =>
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Field Signer, O=LyraEuropa Tests, C=BE", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2036, 1, 1, 0, 0, 0, TimeSpan.Zero));
    });

    private static byte[] Source() => RawPdf.Page("BT /F1 12 Tf 20 100 Td (Please sign) Tj ET", "/Font << /F1 5 0 R >>", string.Empty,
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");

    private static readonly PdfRectangle Box = new(20, 20, 180, 60);

    [Fact]
    public void An_empty_signature_field_is_added_and_read_back_unsigned()
    {
        var source = Source();
        var withField = PdfForm.AddSignatureField(source, "Approver", 1, Box, "Sign here");

        Assert.Equal(source, withField[..source.Length]);
        var field = Assert.Single(PdfForm.Read(PdfDocument.Open(withField)));
        Assert.Equal(("Approver", PdfFieldKind.Signature, (string?)null), (field.Name, field.Kind, field.Value));
        var widget = Assert.Single(field.Widgets);
        Assert.Equal((1, Box), (widget.PageNumber, widget.Rectangle));
        var document = PdfDocument.Open(withField);
        var node = Assert.Single(FormTree.Collect(document));
        Assert.Equal("Sign here", ((PdfString)node.Dictionary["TU"]!).ToText());
        Assert.NotNull(document.Store.Get<PdfStream>(document.Store.Get<PdfDictionary>(node.Dictionary, "AP"), "N"));
        Assert.False(FormTree.AcroForm(document.Store)!.ContainsKey("SigFlags"));
        Assert.Empty(PdfSigner.Verify(withField));
    }

    [Fact]
    public void The_signer_signs_into_the_named_empty_field()
    {
        var withField = PdfForm.AddSignatureField(Source(), "Approver", 1, Box);
        var signed = PdfSigner.Sign(withField, Certificate.Value, new PdfSignatureOptions { FieldName = "Approver", Reason = "Approval" });

        Assert.Equal(withField, signed[..withField.Length]);
        var result = Assert.Single(PdfSigner.Verify(signed));
        Assert.True(result.IsValid, string.Join("; ", result.Problems));
        Assert.True(result.CoversWholeDocument);
        Assert.Equal(("Approver", "Approval"), (result.FieldName, result.Reason));
        var field = Assert.Single(PdfForm.Read(PdfDocument.Open(signed)));
        Assert.Equal(Box, Assert.Single(field.Widgets).Rectangle);
        Assert.Equal(3.0, PdfDocument.Open(signed).Store.Number(FormTree.AcroForm(PdfDocument.Open(signed).Store), "SigFlags"));
        Assert.Throws<ArgumentException>(() => PdfSigner.Sign(signed, Certificate.Value, new PdfSignatureOptions { FieldName = "Approver" }));
        Assert.Throws<ArgumentException>(() => PdfSigner.Sign(withField, Certificate.Value, new PdfSignatureOptions { FieldName = "Other" }));
    }

    [Fact]
    public void A_signature_field_joins_an_existing_form_and_bad_arguments_are_refused()
    {
        var form = RawPdf.Objects(
            "<< /Type /Catalog /Pages 2 0 R /AcroForm 5 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Contents 4 0 R /Annots [6 0 R] >>",
            RawPdf.Stream(string.Empty, []),
            "<< /Fields [7 0 R] >>",
            "<< /Type /Annot /Subtype /Widget /Parent 7 0 R /Rect [10 150 100 170] >>",
            "<< /FT /Tx /T (person) /Kids [6 0 R] >>");

        var withField = PdfForm.AddSignatureField(form, "witness", 1, Box);

        Assert.Equal(["person", "witness"], PdfForm.Read(PdfDocument.Open(withField)).Select(f => f.Name));
        Assert.Throws<ArgumentException>(() => PdfForm.AddSignatureField(withField, "witness", 1, Box));
        Assert.Throws<ArgumentException>(() => PdfForm.AddSignatureField(form, "person", 1, Box));
        Assert.Throws<ArgumentException>(() => PdfForm.AddSignatureField(form, "a.b", 1, Box));
        Assert.Throws<ArgumentException>(() => PdfForm.AddSignatureField(form, " ", 1, Box));
        Assert.Throws<ArgumentException>(() => PdfForm.AddSignatureField(form, "flat", 1, new PdfRectangle(10, 10, 10, 50)));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfForm.AddSignatureField(form, "late", 2, Box));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfForm.AddSignatureField(form, "early", 0, Box));
    }
}
