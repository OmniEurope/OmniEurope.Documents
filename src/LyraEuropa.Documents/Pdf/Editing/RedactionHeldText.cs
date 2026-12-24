// SPDX-License-Identifier: EUPL-1.2
using System.Text;
using LyraEuropa.Documents.Pdf.Objects;
using LyraEuropa.Documents.Pdf.Reading;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The text a content stream holds without showing it: the replacement texts and other strings of marked content, the
/// strings given to an operator that shows none or left after the last one, those of inline images, and the comments.
/// The content is only skimmed: a page with none of them costs little more than reading its bytes.
/// </summary>
internal sealed class RedactionHeldText
{
    private readonly byte[] _content;
    private readonly List<int> _strings = [];
    private int _lastOperand;
    private int _depth;

    private RedactionHeldText(byte[] content) => _content = content;

    /// <summary>The strings and comments.</summary>
    public List<PdfString> Texts { get; } = [];

    /// <summary>The strings of inline images: most are colours.</summary>
    public List<PdfString> Palettes { get; } = [];

    public static RedactionHeldText Read(byte[] content)
    {
        var held = new RedactionHeldText(content);
        held.Read();
        return held;
    }

    private void Read()
    {
        var i = 0;
        while (i < _content.Length)
        {
            var b = _content[i];
            if (PdfLexer.IsWhiteSpace(b))
            {
                i++;
            }
            else if (PdfLexer.IsDelimiter(b))
            {
                i = Delimited(b, i);
            }
            else
            {
                i = Regular(i);
            }
        }

        Hold(_strings, Texts);
    }

    private int Delimited(byte b, int i)
    {
        if (_depth == 0 && b is not ((byte)'%' or (byte)']' or (byte)'>'))
        {
            _lastOperand = _strings.Count;
        }

        switch (b)
        {
            case (byte)'%':
                return Comment(i);
            case (byte)'(':
                _strings.Add(i);
                return StringEnd(i);
            case (byte)'<' when Next(i) != '<':
                _strings.Add(i);
                return EndAfter(i, (byte)'>');
            case (byte)'/':
                return RegularEnd(i + 1);
            default:
                return Bracket(b, i);
        }
    }

    private int Comment(int i)
    {
        var length = _content.AsSpan(i).IndexOfAny((byte)'\r', (byte)'\n');
        var end = length < 0 ? _content.Length : i + length;
        Texts.Add(new PdfString(_content[(i + 1)..end]));
        return end;
    }

    private int EndAfter(int i, byte last)
    {
        var length = _content.AsSpan(i).IndexOf(last);
        return length < 0 ? _content.Length : i + length + 1;
    }

    // The start or end of an array or a dictionary: << and >> are two bytes.
    private int Bracket(byte b, int i)
    {
        _depth += b is (byte)'[' or (byte)'<' ? 1 : b is (byte)']' or (byte)'>' ? -1 : 0;
        _depth = Math.Max(0, _depth);
        return b is (byte)'<' or (byte)'>' && Next(i) == b ? i + 2 : i + 1;
    }

    private int Next(int i) => i + 1 < _content.Length ? _content[i + 1] : -1;

    private int StringEnd(int start)
    {
        var depth = 0;
        for (var i = start; i < _content.Length; i++)
        {
            switch (_content[i])
            {
                case (byte)'\\':
                    i++;
                    break;
                case (byte)'(':
                    depth++;
                    break;
                case (byte)')' when --depth == 0:
                    return i + 1;
            }
        }

        return _content.Length;
    }

    private int RegularEnd(int i)
    {
        while (i < _content.Length && !PdfLexer.IsWhiteSpace(_content[i]) && !PdfLexer.IsDelimiter(_content[i]))
        {
            i++;
        }

        return i;
    }

    // A number, a constant or an operator.
    private int Regular(int start)
    {
        var end = RegularEnd(start);
        var word = _content.AsSpan(start, end - start);
        if (word[0] is (byte)'+' or (byte)'-' or (byte)'.' or (>= (byte)'0' and <= (byte)'9') || word.SequenceEqual("true"u8) || word.SequenceEqual("false"u8) || word.SequenceEqual("null"u8))
        {
            if (_depth == 0)
            {
                _lastOperand = _strings.Count;
            }

            return end;
        }

        if (word.SequenceEqual("ID"u8))
        {
            Hold(_strings, Palettes);
            return ImageEnd(end);
        }

        if (!word.SequenceEqual("BI"u8))
        {
            // The last operand of a showing operator is shown: any other string is not.
            var shows = word.SequenceEqual("Tj"u8) || word.SequenceEqual("TJ"u8) || word.SequenceEqual("'"u8) || word.SequenceEqual("\""u8);
            Hold(shows ? _strings.GetRange(0, Math.Min(_lastOperand, _strings.Count)) : _strings, Texts);
        }

        _strings.Clear();
        (_lastOperand, _depth) = (0, 0);
        return end;
    }

    // The data of an inline image ends at its first EI between white space. The reader of the content takes a longer one by its
    // size: what follows that EI is then looked at here too.
    private int ImageEnd(int start)
    {
        _strings.Clear();
        (_lastOperand, _depth) = (0, 0);
        for (var i = start + 1; i + 2 <= _content.Length; i++)
        {
            if (_content[i] == 'E' && _content[i + 1] == 'I' && i > start + 1 && PdfLexer.IsWhiteSpace(_content[i - 1])
                && (i + 2 == _content.Length || PdfLexer.IsWhiteSpace(_content[i + 2]) || PdfLexer.IsDelimiter(_content[i + 2])))
            {
                return i + 2;
            }
        }

        return _content.Length;
    }

    private void Hold(List<int> starts, List<PdfString> texts)
    {
        foreach (var start in starts)
        {
            if (new PdfLexer(_content, start).Next().Value is PdfString { Bytes.Length: > 0 } text)
            {
                texts.Add(text);
            }
        }
    }
}
