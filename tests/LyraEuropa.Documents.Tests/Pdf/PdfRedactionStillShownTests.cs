// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf;
using LyraEuropa.Documents.Pdf.Editing;
using LyraEuropa.Documents.Pdf.Text;
using static LyraEuropa.Documents.Tests.Pdf.RedactionPdf;

namespace LyraEuropa.Documents.Tests.Pdf;

/// <summary>What a page still shows, or keeps where nobody sees it, after a redaction: it is said in the gaps, or it is
/// not in the new file.</summary>
public sealed class PdfRedactionStillShownTests
{
    private const string Unreadable = "RedactTextUnreadable";
    private const string HiddenRemoved = "RedactHiddenTextRemoved";
    private const string UnreadableKept = "RedactUnreadableContentKept";
    private const string Image = "/Type /XObject /Subtype /Image /Width 8 /Height 8 /BitsPerComponent 8 ";
    private const string WithFont = "<< /Font << /F1 7 0 R /F3 8 0 R >> >>";

    private static readonly PdfRedactionOptions Displaying = new();

    private static string Shown(string text, int y = 20) => $"BT /F1 12 Tf 10 {y} Td ({text}) Tj ET\n";

    private static PdfRedactionResult ByArea(byte[] source, bool compares) => PdfRedactor.Redact(PdfDocument.Open(source), [new PdfRedaction(1, Area)], compares ? Comparing : Displaying);

    // Text a viewer may draw with a font of its own, since the document does not give one: on the page, in a form, in a note.
    public static TheoryData<string, string, object[]> WithoutFont() => new()
    {
        { "BT /Nope 12 Tf 10 100 Td (TOPSECRET) Tj ET", "", [] },
        { "BT 10 100 Td [(TOP) 10 (SECRET)] TJ ET", "", [] },
        { "BT 12 TL 10 100 Td (TOPSECRET) ' ET", "", [] },
        { "/X1 Do", "", [Raw(FormHead + OwnFont, "BT /Nope 12 Tf 10 100 Td (TOPSECRET) Tj ET")] },
        { "", "/Annots [9 0 R]", [Raw(FormHead + OwnFont, "BT /Nope 12 Tf 10 100 Td (TOPSECRET) Tj ET"), Annotation("Stamp", Outside, "/AP << /N 8 0 R >>")] },
    };

    [Theory]
    [MemberData(nameof(WithoutFont))]
    public void A_text_shown_with_a_font_the_document_does_not_give_is_reported(string content, string page, object[] extra)
    {
        var source = TwoPages(SecretText, content + "\n" + Public, WithForm, extra, page2: page);
        foreach (var compares in new[] { false, true })
        {
            var byText = PdfRedactor.RedactText(PdfDocument.Open(source), Secret, options: compares ? Comparing : Displaying);

            Assert.Contains(ByArea(source, compares).GapDetails, g => g.Code == Unreadable && g.Arguments.SequenceEqual(["2"]));
            Assert.Contains(byText.GapDetails, g => g.Code == Unreadable && g.Arguments.SequenceEqual(["2"]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_form_that_uses_the_font_of_the_page_is_read_with_it(bool compares)
    {
        // The second form shows text through the first one, which sets no font either.
        var source = TwoPages(SecretText, Public + "/X1 Do", WithForm,
            [Raw(FormHead + "/Resources << /XObject << /X2 9 0 R >> >>", "/X2 Do"), Raw(FormHead + "/Resources << >>", "BT 10 100 Td (TOPSECRET) Tj ET")]);

        var result = ByArea(source, compares);

        Assert.DoesNotContain(result.GapDetails, g => g.Code == Unreadable);
        Assert.Contains(result.GapDetails, g => g.Code == TextRemains && g.Arguments.SequenceEqual(["2"]));
        Assert.EndsWith(Secret, PdfDocument.Open(result.Pdf).GetPage(2).Text.Trim(), StringComparison.Ordinal);
        Assert.Equal(PdfDocument.Open(source).GetPage(2).Letters.Select(l => Math.Round(l.X, 2)), PdfDocument.Open(result.Pdf).GetPage(2).Letters.Select(l => Math.Round(l.X, 2)));
    }

    [Theory]
    [InlineData("NISS 85073112345", "(dossier 85073112345 clos)")]
    [InlineData("NISS 85.07.31-123.45", "(dossier 85073112345 clos)")]
    [InlineData("NISS 85073112345", "(dossier 85.07.31-123.45 clos)")]
    [InlineData("Dossier 482931", "(ref 482931)")]
    [InlineData("4829317", "(ref 4829317)")]
    [InlineData("Client 77421", "(ref 77421)")]
    [InlineData("Code 4829", "(ref 4829)")]
    [InlineData("Tel 0475 12 34 56", "(GSM 0475 12 34 56)")]
    [InlineData("Tel 0475123456 M Kahn", "(GSM 0475/12.34.56)")]
    [InlineData("Tel +32 475 12 34 56", "(GSM 0475123456)")]
    [InlineData("compte 68539007547034 de Paul", "(68539007547034)")]
    [InlineData("BE68 5390 0754 7034", "(BE68539007547034)")]
    [InlineData("Salaire 4250,00", "(Total 4250,00)")]
    [InlineData("Salaire 4250,00", "(Total 4.250,00)")]
    [InlineData("ne le 31/07/1985", "(31/07/1985)")]
    [InlineData("Dossier 48293178", "(48) Tj 14 0 Td (2931) Tj 28 0 Td (78)")]
    [InlineData("NISS 85073112345", "(85073112345) Tj 100 0 Td (125,50)")]
    [InlineData("NISS 85073112345", "(85073112345) Tj 100 0 Td (250)")]
    [InlineData("Tel 0475123456", "(0475123456) Tj 100 0 Td (250)")]
    [InlineData("Client 48293178", "(48293178) Tj 100 0 Td (125)")]
    [InlineData("Client 77421", "(77421) Tj 0 -15 Td (350 kg)")]
    [InlineData("Client 77421", "(77421) Tj 100 0 Td (300,00) Tj -100 -15 Td (88532) Tj 100 0 Td (410,00)")]
    [InlineData("Client 88532", "(77421) Tj 100 0 Td (300,00) Tj -100 -15 Td (88532) Tj 100 0 Td (410,00)")]
    [InlineData("Dossier 482931", "(482931) Tj 100 0 Td (125,00)")]
    [InlineData("85073112345 125", "(ref 85073112345)")]
    [InlineData("482931 125", "(ref 482931)")]
    [InlineData("2 142 500", "(ref 142 500)")]
    [InlineData("Loyer 142 500", "(2) Tj 100 0 Td (142 500)")]
    [InlineData("Loyer 142 500,00", "(2) Tj 40 0 Td (142 500,00) Tj 80 0 Td (285 000,00)")]
    [InlineData("Loyer 125 000", "(2026) Tj 100 0 Td (125 000)")]
    [InlineData("Prix 250,00", "(1) Tj 40 0 Td (250,00) Tj 80 0 Td (250,00)")]
    [InlineData("Code 4829", "(4829) Tj 100 0 Td (125)")]
    [InlineData("Dossier 77421", "(ref 2026/77421)")]
    [InlineData("Dossier 77421/2026", "(ref 77421)")]
    [InlineData("Dossier 4829 317", "(ref 4829317)")]
    [InlineData("Salaire 84'250", "(brut 84250)")]
    [InlineData("Salaire 84250", @"(brut 84\222250)")]
    [InlineData("14/03/2026 +1 250,00 3 480,00", "(Virement recu de 1 250,00 EUR)")]
    [InlineData("+1 250,00) Tj 58 0 Td (3 480,00", "(recu 1 250,00)")]
    [InlineData("+12 500,00 14/03/2026", "(12 500,00)")]
    [InlineData("+12 500,00 14/03/2026", "(12 500)")]
    [InlineData("14/03 +1 250,00 3 480,00) Tj 0 12 Td (15/03 +2 340,50 5 820,50", "(solde 2 340,50)")]
    [InlineData("+1 250,00 3 480,00", "(+1 250,00 9 999,00)")]
    [InlineData(@"+1\240250,00 3\240480,00", "(recu 1 250,00)")]
    [InlineData("-1 250,00 3 480,00", "(paye 1 250,00)")]
    [InlineData(@"14/03/2026 \(1 250,00\) 3 480,00", "(paye 1 250,00)")]
    [InlineData(@"14/03/2026 +\2001 250,00 3 480,00", "(recu 1 250,00)")]
    [InlineData(@"+1 250,00 \200 3 480,00 \200", "(recu 1 250,00)")]
    [InlineData("0 125,50 3 480,00", "(0 125,50)")]
    [InlineData("0 125,50 3 480,00", "(prix 125,50)")]
    [InlineData("012 345,50 12", "(ref 012 345,50)")]
    [InlineData("12 -848,53", "(paye 848,53)")]
    [InlineData("12 - 848,53", "(paye 848,53)")]
    [InlineData("12, 848,53", "(paye 848,53)")]
    [InlineData("12 +848,53 3 480,00", "(recu 848,53)")]
    [InlineData(@"12 \(848,53\)", "(paye 848,53)")]
    [InlineData("15/04/2026  +11 400,91", "(le 15/04/2026)")]
    [InlineData("15/04/2026  +11 400,91", "(recu 11 400,91)")]
    [InlineData("15/04/2026  +11 400,91", "(16/04/2026  11 400,91)")]
    [InlineData("15/04/2026 11 400,91", "(ref 04202611)")]
    [InlineData("15/04/2026 11 400,91", "(ref 04/2026 11)")]
    [InlineData("ref 04202611", "(16/04/2026 11 999,00)")]
    [InlineData("ref 04/2026 11", "(16/04/2026 11 999,00)")]
    [InlineData("99/04/2026 11 400,91", "(98/04/2026 11 999,00)")]
    public void A_number_an_area_removed_that_a_page_still_shows_is_reported(string removed, string still)
    {
        var onAnother = TwoPages(Shown(removed), Public + $"BT /F1 12 Tf 10 100 Td {still} Tj ET", FontOnly, []);
        var onTheSame = TwoPages(Shown(removed) + $"BT /F1 12 Tf 10 100 Td {still} Tj ET", Public, FontOnly, []);
        foreach (var compares in new[] { false, true })
        {
            Assert.Contains(ByArea(onAnother, compares).GapDetails, g => g.Code == TextRemains && g.Arguments.SequenceEqual(["2"]));
            Assert.Contains(ByArea(onTheSame, compares).GapDetails, g => g.Code == TextRemains && g.Arguments.SequenceEqual(["1"]));
        }
    }

    // How a number of at least five digits is written, and the short numbers of the cells around it.
    private static string Written(Random random, string digits) => random.Next(digits.Length < 8 ? 5 : 6) switch
    {
        0 => digits,
        1 => digits + ",50",
        5 => string.Join(' ', digits.Chunk(2).Select(c => new string(c))),
        var sign => string.Join(" .'"[sign - 2], digits[..(((digits.Length - 1) % 3) + 1)], string.Join(" .'"[sign - 2], digits[(((digits.Length - 1) % 3) + 1)..].Chunk(3).Select(c => new string(c)))),
    };

    private static string Cells(Random random)
    {
        string[] cells = ["2", "12", "250", "125", "000", "2026", "4829", "125,50", "3,5", "1 250", "31/12"];
        return string.Join(' ', Enumerable.Range(0, random.Next(4)).Select(_ => cells[random.Next(cells.Length)]));
    }

    [Fact]
    public void A_number_of_five_digits_or_more_shown_whole_is_found_whatever_short_numbers_are_around_it()
    {
        string[] between = [" ", "\n", "  ", ", ", " - ", "\u00A0"];
        var random = new Random(20261222);
        for (var i = 0; i < 20_000; i++)
        {
            var digits = random.Next(1, 10) + string.Concat(Enumerable.Range(0, random.Next(4, 12)).Select(_ => random.Next(10)));
            var beside = between[random.Next(between.Length)];
            var page = "page two\n" + Cells(random) + beside + Written(random, digits) + beside + Cells(random) + "\nend";
            string[] lines = ["n " + digits, "n " + Written(random, digits), Cells(random) + " " + digits + " " + Cells(random)];
            foreach (var line in lines)
            {
                Assert.True(Finds(line, page), $"removed '{line}', page '{page}'");
            }
        }
    }

    // Statements and lists: an amount with its sign, or a number that starts with 0, and other cells on both sides.
    [Fact]
    public void A_signed_amount_or_a_number_that_starts_with_0_is_found_whatever_short_numbers_are_around_it()
    {
        string[] signs = ["+", "-", "\u2013", "+ ", "- ", "(", "+\u20AC", "\u20AC ", "EUR -"];
        string[] spaces = [" ", "\u00A0", "\u202F"];
        var random = new Random(20261223);
        for (var i = 0; i < 20_000; i++)
        {
            var whole = random.Next(1, 10) + string.Concat(Enumerable.Range(0, random.Next(2, 9)).Select(_ => random.Next(10)));
            var (space, cents) = (spaces[random.Next(spaces.Length)], "," + random.Next(100).ToString("00", System.Globalization.CultureInfo.InvariantCulture));
            var amount = Thousands(whole, space) + cents;
            var sign = signs[random.Next(signs.Length)];
            var signed = sign + amount + (sign == "(" ? ")" : "");

            // Cut by spaces and without decimals, it could be the start of a telephone.
            var zero = "0" + whole + random.Next(10);
            var number = random.Next(4) switch { 0 => zero, 1 => Thousands(zero, "."), 2 => Thousands(zero, "'"), _ => Thousands(zero, space) + cents };
            (string Removed, string Still)[] cases =
            [
                (signed, amount), (signed, whole + cents), (signed, Thousands(whole, ".") + cents), (signed, signed),
                ("0 " + amount, amount), (number, number), (number, zero),
            ];
            foreach (var (removed, still) in cases)
            {
                var (line, page) = (Cells(random) + " " + removed + " " + Cells(random), "page two\n" + Cells(random) + " " + still + " " + Cells(random) + "\nend");
                Assert.True(Finds(line, page), $"removed '{line}', page '{page}'");
            }
        }
    }

    private static string Thousands(string digits, string sign)
    {
        var first = ((digits.Length - 1) % 3) + 1;
        return string.Join(sign, digits[first..].Chunk(3).Select(c => new string(c)).Prepend(digits[..first]));
    }

    private static bool Finds(string removed, string page)
    {
        var text = new RemovedText(null);
        text.Add(removed);
        return text.IsShownIn(page);
    }

    [Theory]
    [InlineData('-')]
    [InlineData('\u2010')]
    [InlineData('\u2011')]
    [InlineData('\u2013')]
    [InlineData('\'')]
    [InlineData('\u2019')]
    [InlineData('/')]
    [InlineData('.')]
    [InlineData('\u202F')]
    public void Every_sign_between_the_digits_of_a_number_is_passed_over(char sign)
    {
        Assert.True(Finds("tel 0475123456", $"gsm 0475{sign}12{sign}34{sign}56"));
        Assert.True(Finds($"tel 0475{sign}12{sign}34{sign}56", "gsm 0475123456"));
    }

    [Fact]
    public void A_page_full_of_digits_is_read_once()
    {
        var page = string.Join(' ', Enumerable.Range(0, 500_000).Select(i => i % 10));
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.False(Finds("n 85073112345", page));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"{clock.Elapsed}");
    }

    // Small numbers and years are on most pages; a part of a number, or digits of two of them, is another number.
    [Theory]
    [InlineData("page 12 de 482", "les 482 du 12")]
    [InlineData("fin 2026", "en 2026")]
    [InlineData("le 31/07/1985", "le 30/07/1985")]
    [InlineData("n 77421", "ref 774215")]
    [InlineData("n 77421", "ref 9774 215")]
    [InlineData("ref 4829", "48 29")]
    [InlineData("n 4829 12", "ref 4829")]
    [InlineData("n 482931", "ref 48 29 31")]
    [InlineData("le 31/07/1985", "le 31/07/85")]
    [InlineData("le 31/07/1985", "le 1985-07-31")]
    [InlineData("le 31/07/1985", "depuis 07/1985")]
    [InlineData("prix 250,00", "prix 1.250,00")]
    [InlineData("prix 1 500,00", "prix 2 500,00")]
    [InlineData("tel 02 555 12 34", "tel 02 555 99 88")]
    [InlineData("tel +32 475 12 34 56", "tel +32 475 99 88 77")]
    [InlineData("n 2026/482.931", "ref 482931")]
    [InlineData("tel 02 555 12 34 le 14/03", "tel 02 555 99 88")]
    [InlineData("n 012 345 12", "ref 012 345")]
    [InlineData("n +12 500 3", "ref 12 500")]
    [InlineData("n 2 848,53", "prix 848,53")]
    [InlineData("n 1 012 848,53", "prix 848,53")]
    [InlineData("n 4829:3178", "ref 48293178")]
    [InlineData("15/04/2026  +11 400,91", "16/04/2026  11 999,00")]
    [InlineData("15/04/2026 11 400,91", "16/04/2026 11 999,00")]
    [InlineData("15.04.2026 11 400,91", "16-04-2026 11 999,00")]
    [InlineData("2026-04-15 11 400,91", "2026-04-16 11 999,00")]
    public void A_number_that_says_nothing_or_another_one_is_not_reported(string removed, string still)
    {
        var source = TwoPages(Shown(removed), Public + Shown(still, 100), FontOnly, []);

        Assert.DoesNotContain(ByArea(source, false).GapDetails, g => g.Code == TextRemains);
        Assert.DoesNotContain(ByArea(source, true).GapDetails, g => g.Code == TextRemains);
    }

    // Text that no viewer draws: the content of page 2, the resources beside the font, the catalog, the objects from 8 on.
    public static TheoryData<string, string, string, object[]> Unseen() => new()
    {
        { "BT 3 Tr ET /X1 Do", "/XObject << /X1 8 0 R >>", "", [SecretForm()] },
        { "BT 3 Tr ET /X1 Do", "/XObject << /X1 8 0 R >>", "", [Raw(FormHead + "/Resources << /XObject << /X2 9 0 R >> >>", "/X2 Do"), SecretForm()] },
        { "/G1 gs " + SecretText, "/ExtGState << /G1 << /ca 0 >> >>", "", [] },
        { "/G1 gs /X1 Do", "/ExtGState << /G1 << /ca 0 >> >> /XObject << /X1 8 0 R >>", "", [SecretForm()] },
        { "/G1 gs BT 2 Tr ET " + SecretText, "/ExtGState << /G1 << /ca 0 /CA 0 >> >>", "", [] },
        { "BT /F1 0 Tf 10 20 Td (TOPSECRET) Tj ET", "", "", [] },
        { "BT 0 Tz /F1 12 Tf 10 20 Td (TOPSECRET) Tj ET", "", "", [] },
    };

    [Theory]
    [MemberData(nameof(Unseen))]
    public void A_text_nobody_sees_is_left_out_and_said(string content, string resources, string catalog, object[] extra)
    {
        var source = TwoPages(Shown("Other"), Public + "q " + content + " Q " + Shown("after", 100), $"<< /Font << /F1 7 0 R >> {resources} >>", extra, catalog: catalog);

        var result = ByArea(source, false);

        AssertGone(source, result);
        Assert.Contains(result.GapDetails, g => g.Code == HiddenRemoved && g.Arguments.SequenceEqual(["2"]));
        Assert.EndsWith("after", string.Concat(PdfDocument.Open(result.Pdf).GetPage(2).Letters.Select(l => l.Value)), StringComparison.Ordinal);
    }

    // A small file that draws one form under many states of the text.
    [Theory]
    [InlineData("3 Tr {0} Tz")]
    [InlineData("0 Tr {0} Tz /F1 {0} Tf 3 Tr")]
    public void A_form_drawn_under_many_text_states_is_written_a_few_times(string state)
    {
        var content = string.Concat(Enumerable.Range(1, 500).Select(i => "BT " + string.Format(System.Globalization.CultureInfo.InvariantCulture, state, i) + " ET /X1 Do "));
        var source = TwoPages(Shown("Other"), Public + content, WithForm, [Raw(FormHead + OwnFont, "BT 10 100 Td (TOPSECRET) Tj ET " + SecretText)]);

        var result = ByArea(source, false);

        AssertGone(source, result);
        Assert.True(result.Pdf.Length < 100_000, $"{result.Pdf.Length} bytes");
        Assert.Contains(result.GapDetails, g => g.Code == "RedactGlyphsMayMove");
    }

    // The same form drawn once unseen and once seen; letters filled or outlined, whichever is not transparent.
    [Theory]
    [InlineData("q BT 3 Tr ET /X1 Do Q /X1 Do", "")]
    [InlineData("/G1 gs /X1 Do", "/ExtGState << /G1 << /CA 0 >> >>")]
    [InlineData("/G1 gs BT 1 Tr ET /X1 Do", "/ExtGState << /G1 << /ca 0 >> >>")]
    public void A_text_that_is_seen_somewhere_stays(string content, string resources)
    {
        var source = TwoPages(Shown("Other"), Public + content, $"<< /Font << /F1 7 0 R >> /XObject << /X1 8 0 R >> {resources} >>", [SecretForm()]);

        Assert.NotEmpty(PdfLeakScan.Find(ByArea(source, false).Pdf, Secret));
    }

    [Fact]
    public void A_letter_of_size_0_that_moves_the_text_after_it_leaves_and_that_is_said()
    {
        var source = TwoPages(Shown("Other"), Public + "BT 5 Tc /F1 0 Tf 10 20 Td (TOPSECRET) Tj ET", FontOnly, []);

        var result = ByArea(source, false);

        AssertGone(source, result);
        Assert.Contains(result.GapDetails, g => g.Code == "RedactGlyphsMayMove" && g.Arguments.SequenceEqual(["2"]));
    }

    [Theory]
    [InlineData("/AS [<< /Event /View /Category [/View] /OCGs [9 0 R] >>]", "/View << /ViewState /OFF >>", false)]
    [InlineData("/OFF [9 0 R] /AS [<< /Event /View /Category [/View] /OCGs [9 0 R] >>]", "/View << /ViewState /ON >>", true)]
    [InlineData("/AS [<< /Event /Print /Category [/Print] /OCGs [9 0 R] >>]", "/Print << /PrintState /OFF >>", true)]
    [InlineData("/AS [<< /Event /View /Category [/Zoom] /OCGs [9 0 R] >>]", "/View << /ViewState /OFF >>", true)]
    [InlineData("/AS [<< /Event /View /Category [/View] /OCGs [] >>]", "/View << /ViewState /OFF >>", true)]
    public void A_layer_follows_what_it_says_of_reading_on_screen(string configuration, string usage, bool isShown)
    {
        var source = TwoPages(Shown("Other"), Public + "/X1 Do", WithForm, [SecretForm("/OC 9 0 R"), "<< /Type /OCG /Name (a) /Usage << " + usage + " >> >>"],
            catalog: "/OCProperties << /OCGs [9 0 R] /D << " + configuration + " >> >>");

        Assert.Equal(isShown, PdfLeakScan.Find(ByArea(source, false).Pdf, Secret).Count > 0);
    }

    private static byte[] Bytes(params object[] parts) => [.. parts.SelectMany(p => p is byte[] bytes ? bytes : p is int value ? [(byte)value] : Encoding.Latin1.GetBytes((string)p))];

    private static byte[] Segment(int marker, string data) => Bytes(0xFF, marker, 0, data.Length + 2, data);

    private static readonly byte[] Pixels = Bytes(Segment(0xC0, "\b\0\b\0\b\u0001\u0001\u0011\0"), Segment(0xDA, "\u0001\u0001\0\0?\0"), 0x12, 0xFF, 0x00, 0x34);

    private static string Ink(string function) => "<< /Font << /F1 7 0 R >> /ColorSpace << /C1 [/Separation /Black /DeviceGray " + function + "] >> >>";

    // Data that is drawn, with more in it than its format says it has.
    public static TheoryData<string, string, object[]> LongData() => new()
    {
        { WithForm, DrawImage, [RawPdf.Stream(Image + "/ColorSpace /DeviceGray /Filter /DCTDecode", Bytes(0xFF, 0xD8, Segment(0xC4, "\0\0\u0001" + new string('\0', 14) + "\u0005TOPSECRET"), Pixels, 0xFF, 0xD9))] },
        { WithForm, DrawImage, [RawPdf.Stream(Image + "/ColorSpace /DeviceGray /Filter /DCTDecode", Bytes(0xFF, 0xD8, Segment(0xDB, "\0" + new string('\u0001', 64) + "TOPSECRET"), Pixels, 0xFF, 0xD9))] },
        { WithForm, DrawImage, [RawPdf.Stream(Image + "/ColorSpace /DeviceGray /Filter /DCTDecode", Bytes(0xFF, 0xD8, Segment(0xDD, "\0\0TOPSECRET"), Pixels, 0xFF, 0xD9))] },
        { Ink("8 0 R"), "/C1 cs 0.5 sc 20 100 30 30 re f", [Raw("/FunctionType 0 /Domain [0 1] /Range [0 1] /Size [2] /BitsPerSample 8", "\0\u00FFTOPSECRET")] },
        { WithFont, "BT /F3 12 Tf 10 100 Td (a) Tj ET", [EmbeddedType1, Program("Foo", "/FontName /TOPSECRET def", "")] },
        { WithFont, "BT /F3 12 Tf 10 100 Td (a) Tj ET", [EmbeddedType1, Program("Foo", "/FontName /Foo def", "% TOPSECRET\n")] },
        { WithFont, "BT /F3 12 Tf 10 100 Td (a) Tj ET", [EmbeddedType1, Program("TOPSECRET 1.0", "/FontName /Foo def", "")] },
    };

    private const string EmbeddedType1 = "<< /Type /Font /Subtype /Type1 /BaseFont /ABCDEF+Foo /Encoding /WinAnsiEncoding /FirstChar 97 /LastChar 97 /Widths [500] "
        + "/FontDescriptor << /Type /FontDescriptor /FontName /ABCDEF+Foo /Flags 32 /FontFile 9 0 R >> >>";

    // The encrypted part is a real one: its glyphs are named.
    private static byte[] Program(string heading, string name, string trailer)
    {
        var (program, clear, encrypted) = FontPrograms.Type1();
        var start = RawPdf.Ascii($"%!PS-AdobeFont-1.0: {heading}\n{name}\ncurrentfile eexec\n");
        return RawPdf.Stream($"/Length1 {start.Length} /Length2 {encrypted} /Length3 90", [.. start, .. program[clear..], .. RawPdf.Ascii($"\n{new string('0', 64)}\ncleartomark\n{trailer}")]);
    }

    [Theory]
    [MemberData(nameof(LongData))]
    public void Drawn_data_loses_what_its_format_has_no_room_for(string resources, string content, object[] extra)
    {
        var source = TwoPages(Shown("Other"), Public + content, resources, extra);

        var result = ByArea(source, false);

        AssertGone(source, result);
        Assert.DoesNotContain(result.GapDetails, g => g.Code == UnreadableKept);
    }

    // Data that is drawn, and whose end or meaning nobody can tell.
    public static TheoryData<string, string, object[]> DoubtfulData() => new()
    {
        { WithForm, DrawImage, [Raw(Image, new string('a', 64) + "TOPSECRET")] },
        { FontOnly, "q 40 0 0 40 20 100 cm BI /W 8 /H 1 /BPC 8 /CS /Nope ID abcdefghTOPSECRET EI Q", [] },
        { WithForm, DrawImage, [RawPdf.Stream(Image + "/ColorSpace /DeviceGray /Filter /DCTDecode", Bytes(0xFF, 0xD8, Pixels, "TOPSECRET"))] },
        { Ink("8 0 R"), "/C1 cs 0.5 sc 20 100 30 30 re f", [Raw("/FunctionType 4 /Domain [0 1] /Range [0 1]", "{ /TOPSECRET pop }")] },
        { Ink("8 0 R"), "/C1 cs 0.5 sc 20 100 30 30 re f", [Raw("/FunctionType 4 /Domain [0 1] /Range [0 1]", "{ TOPSECRET }")] },
        { Ink("8 0 R"), "/C1 cs 0.5 sc 20 100 30 30 re f", [Raw("/FunctionType 0 /Domain [0 1] /Range [0 1] /BitsPerSample 8", "\0\u00FFTOPSECRET")] },
    };

    [Theory]
    [MemberData(nameof(DoubtfulData))]
    public void Drawn_data_that_cannot_be_measured_is_reported(string resources, string content, object[] extra)
    {
        var result = ByArea(TwoPages(Shown("Other"), Public + content, resources, extra), false);

        Assert.Contains(result.GapDetails, g => g.Code == UnreadableKept && g.Arguments.SequenceEqual(["2"]));
    }

    [Fact]
    public void A_calculation_with_the_operators_of_the_format_is_not_doubtful()
    {
        var source = TwoPages(Shown("Other"), Public + "/C1 cs 0.5 sc 20 100 30 30 re f", Ink("8 0 R"),
            [Raw("/FunctionType 4 /Domain [0 1] /Range [0 1]", "{ dup 0.5 gt {1 exch sub} {2 mul .5e0 -1 add abs} ifelse }")]);

        Assert.DoesNotContain(ByArea(source, false).GapDetails, g => g.Code == UnreadableKept);
    }
}
