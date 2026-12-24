// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The work one call that copies pages may do, all its new files together: a few kilobytes can ask for hours of it, from
/// thousands of pages or parts. Everything the call goes through is counted, the first time too, by <see cref="CountedObjects"/>,
/// through which it reads the document. The unit is the step: an item of an array or an entry of a dictionary gone through,
/// copied or not; eight bytes given by any filter of a stream, or by none; eight words of a content; eight references followed;
/// 64 bytes of a string or of the data of a stream copied; a name of a content looked up in the resources of another one. An object
/// of a new file takes <see cref="StepsPerObject"/>.
/// </summary>
/// <param name="passes">How many times the pages asked for go through the document: the caller, not the document, asks for more
/// than one.</param>
/// <param name="fileLength">The size of the document in bytes: a large one has more to go through.</param>
internal sealed class CopyBudget(int passes = 1, long fileLength = 0)
{
    /// <summary>How many names one new file may look up in the resources of other contents than theirs.</summary>
    public const int MaxPerFile = 2_000_000;

    /// <summary>How many steps a call may take, besides <see cref="StepsPerByte"/>, each time its pages go through the document.</summary>
    public const int MaxPerCall = 20_000_000;

    /// <summary>How many steps more each byte of the document allows.</summary>
    public const int StepsPerByte = 16;

    /// <summary>How many steps each object of a new file takes: it is kept with what it needs until the file is written.</summary>
    public const int StepsPerObject = 8;

    // The parts of a step.
    private const int Step = 64;
    private const int Eighth = Step / 8;

    private readonly long _limit = (MaxPerCall + (StepsPerByte * fileLength)) * passes * Step;
    private long _spent;

    /// <summary>The steps counted so far.</summary>
    public long Spent => _spent / Step;

    /// <summary>Whether the call did more than it may: it must then end, whatever was being read.</summary>
    public bool IsExceeded => _spent > _limit;

    /// <summary>How many bytes may still be decoded.</summary>
    public long BytesLeft => Math.Max(0, (_limit - _spent) / Eighth);

    /// <summary>The budget of a call that copies <paramref name="asked"/> pages, repeated ones included, out of the
    /// <paramref name="pages"/> of a document of <paramref name="fileLength"/> bytes.</summary>
    public static CopyBudget For(int asked, int pages, long fileLength = 0) => new(Math.Max(1, (int)Math.Ceiling(asked / (double)Math.Max(1, pages))), fileLength);

    /// <summary>Counts whole steps: items, entries, names.</summary>
    /// <exception cref="InvalidDataException">The call does more than it may.</exception>
    public void Count(long steps) => Add(steps * Step);

    /// <summary>Counts eighths of a step: bytes decoded, words read, references followed.</summary>
    public void Read(long eighths) => Add(eighths * Eighth);

    /// <summary>Counts the bytes of a string or of the data of a stream written again.</summary>
    public void Write(long bytes) => Add(bytes);

    public static InvalidDataException Exceeded() =>
        new("The pages share contents, fonts, notes or other objects that lead to too much work to copy them. Fewer pages at a time can work.");

    private void Add(long parts)
    {
        _spent += parts;
        if (IsExceeded)
        {
            throw Exceeded();
        }
    }
}
