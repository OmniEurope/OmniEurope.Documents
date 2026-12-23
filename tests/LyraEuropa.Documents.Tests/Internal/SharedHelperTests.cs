// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Internal;

namespace LyraEuropa.Documents.Tests.Internal;

/// <summary>The small helpers shared by several readers and writers.</summary>
public sealed class SharedHelperTests
{
    [Fact]
    public void A_cubic_curve_starts_and_ends_on_its_end_points_and_passes_the_middle_of_a_symmetric_arc()
    {
        var (p0, p1, p2, p3) = ((0.0, 0.0), (0.0, 4.0), (8.0, 4.0), (8.0, 0.0));

        Assert.Equal(p0, CubicBezier.At(p0, p1, p2, p3, 0));
        Assert.Equal(p3, CubicBezier.At(p0, p1, p2, p3, 1));
        var (x, y) = CubicBezier.At(p0, p1, p2, p3, 0.5);
        Assert.Equal(4.0, x, 12);
        Assert.Equal(3.0, y, 12);
    }

    [Fact]
    public void Style_declarations_are_read_by_case_insensitive_name_without_important()
    {
        var declarations = CssDeclarations.Parse(" Width : 120pt ; height:3cm !important;;novalue;:orphan;color:red;COLOR:blue");

        Assert.Equal("120pt", declarations["width"]);
        Assert.Equal("3cm", declarations["HEIGHT"]);
        Assert.Equal("blue", declarations["color"]);
        Assert.Equal(3, declarations.Count);
        Assert.Empty(CssDeclarations.Parse(null));
    }

    [Fact]
    public void Codes_are_read_most_significant_bit_first_and_move_the_position()
    {
        byte[] data = [0b1010_0101, 0b1100_0011];
        long bit = 0;

        Assert.Equal(0b101, MsbBits.ReadCode(data, ref bit, 3));
        Assert.Equal(3, bit);
        Assert.Equal(0b00101_1100, MsbBits.ReadCode(data, ref bit, 9));
        Assert.Equal(12, bit);
        Assert.Equal(0b0011, MsbBits.ReadCode(data, ref bit, 4));
        Assert.Equal(16, bit);
    }

    [Fact]
    public void A_gap_log_keeps_the_texts_a_caller_adds_as_gaps_without_a_code_beside_the_recorded_ones()
    {
        var log = new GapLog();
        log.Add(DocumentGap.Of(new GapCode("RedactVectorsPaintedOver"), "1"));
        log.Messages.Add("a text of the caller");

        var details = log.Details;

        Assert.Equal(log.Messages, details.Select(g => g.Message));
        Assert.Equal("RedactVectorsPaintedOver", details[0].Code);
        Assert.Equal(string.Empty, details[1].Code);
    }
}
