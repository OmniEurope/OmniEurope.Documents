// SPDX-License-Identifier: EUPL-1.2
using OmniEurope.Documents.Imaging.Jbig2;

namespace OmniEurope.Documents.Tests.Imaging.Jbig2;

/// <summary>
/// The value that closes the Huffman data of a text region (<see cref="Jbig2HuffmanTable.SkipLast"/>): it moves the
/// reader exactly as decoding it does, and data that ends first leaves the reader at the end without an error.
/// </summary>
public sealed class Jbig2HuffmanEndTests
{
    [Fact]
    public void Skipping_the_last_value_moves_the_reader_as_decoding_it_does_in_every_standard_table()
    {
        var random = new Random(20261202);
        var compared = 0;
        for (var table = 1; table <= 15; table++)
        {
            for (var sample = 0; sample < 200; sample++)
            {
                var data = new byte[8];
                random.NextBytes(data);
                var decoded = new Jbig2BitReader(data, 0, data.Length);
                if (Record.Exception(() => Jbig2HuffmanTable.Standard(table).Decode(decoded)) is not null)
                {
                    continue;
                }

                var skipped = new Jbig2BitReader(data, 0, data.Length);
                Jbig2HuffmanTable.Standard(table).SkipLast(skipped);
                Assert.Equal(Rest(decoded), Rest(skipped));
                compared++;
            }
        }

        Assert.True(compared > 2000, $"only {compared} values decoded");
    }

    [Fact]
    public void A_value_with_a_32_bit_range_is_skipped_whole()
    {
        // B.1: prefix 111 is the upper range line, followed by 32 bits; the bit after them is 1.
        byte[] data = [0xE0, 0x00, 0x00, 0x00, 0x10];
        var reader = new Jbig2BitReader(data, 0, data.Length);

        Jbig2HuffmanTable.Standard(1).SkipLast(reader);

        Assert.Equal(1, reader.ReadBit());
    }

    [Fact]
    public void Data_that_ends_inside_the_last_value_leaves_the_reader_at_the_end()
    {
        // B.1: prefix 10 asks for 8 range bits, only 6 follow.
        byte[] data = [0b1000_0000];
        var cut = new Jbig2BitReader(data, 0, data.Length);
        Jbig2HuffmanTable.Standard(1).SkipLast(cut);
        Assert.False(cut.TryReadBit(out _));

        var empty = new Jbig2BitReader(data, 1, 1);
        Jbig2HuffmanTable.Standard(1).SkipLast(empty);
        Assert.False(empty.TryReadBit(out _));
    }

    [Fact]
    public void Bits_that_match_no_line_are_left_where_they_stop()
    {
        // A table of one line, code 00: the bits 11 match nothing, the reader stops after the longest prefix (2 bits).
        var table = new Jbig2HuffmanTable([new Jbig2HuffmanLine(0, 2, 0)]);
        byte[] data = [0xFF];
        var reader = new Jbig2BitReader(data, 0, data.Length);

        table.SkipLast(reader);

        Assert.Equal("111111", Rest(reader));
    }

    private static string Rest(Jbig2BitReader reader)
    {
        var rest = new System.Text.StringBuilder();
        while (reader.TryReadBit(out var bit))
        {
            rest.Append(bit);
        }

        return rest.ToString();
    }
}
