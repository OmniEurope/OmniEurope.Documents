// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// The work one call that copies pages may do, all its new files together: a few kilobytes can ask for hours of it, from
/// thousands of pages or parts. Everything the call goes through is counted, the first time too, by <see cref="CountedObjects"/>,
/// through which it reads the document. The unit is the step: an item of an array or an entry of a dictionary gone through,
/// copied or not; eight bytes given by any filter of a stream, or by none; eight words of a content; eight references followed;
/// 64 bytes of a string or of the data of a stream copied; a name of a content looked up in the resources of another one. An object
/// of a new file takes <see cref="StepsPerObject"/>.
/// The size of the new files is limited beside the work (<see cref="MaxOutput"/>), as they are all held in memory until the call
/// returns: an image that thousands of pages share takes little work to copy, but is whole in the file of each of them.
/// A page asked for again in one file is copied again, and all its copies are held until that file is written: they allow no more work nor bytes.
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

    /// <summary>How many steps a page asked for again in the same file takes before what it holds: it has tables of its own.</summary>
    public const int StepsPerRepeat = 32;

    /// <summary>How many bytes the new files of a call may hold together, besides <see cref="OutputPerByte"/>.</summary>
    public const long MaxOutput = 512L << 20;

    /// <summary>How many bytes more of new files each byte of the document allows, each time its pages are asked for.</summary>
    public const int OutputPerByte = 4;

    // The parts of a step.
    private const int Step = 64;
    private const int Eighth = Step / 8;

    private readonly long _limit = (MaxPerCall + (StepsPerByte * fileLength)) * passes * Step;
    private readonly long _maxOutput = MaxOutput + (OutputPerByte * fileLength * passes);
    private long _spent;

    // The bytes of the files written, and those of the strings and streams copied for the next one.
    private long _written;
    private long _copied;

    // What was counted for pages asked for again, of the work and of the bytes copied.
    private long _spentAgain;
    private long _copiedAgain;

    /// <summary>Whether what is counted is for a page its file holds already.</summary>
    public bool IsRepeating { get; set; }

    /// <summary>The steps counted so far.</summary>
    public long Spent => _spent / Step;

    /// <summary>The bytes of the new files written so far.</summary>
    public long Written => _written;

    /// <summary>The bytes of strings and streams copied for the next file.</summary>
    public long Copied => _copied;

    /// <summary>Whether the call did more than it may: it must then end, whatever was being read.</summary>
    public bool IsExceeded => _spent > _limit;

    /// <summary>How many bytes may still be decoded.</summary>
    public long BytesLeft => Math.Max(0, (_limit - _spent) / Eighth);

    /// <summary>The budget of a call that copies <paramref name="asked"/> pages, repeated ones included, out of the
    /// <paramref name="pages"/> of a document of <paramref name="fileLength"/> bytes; <paramref name="repeated"/> of them are in
    /// their file already.</summary>
    public static CopyBudget For(int asked, int pages, long fileLength = 0, int repeated = 0) =>
        new(Math.Max(1, (int)Math.Ceiling((asked - repeated) / (double)Math.Max(1, pages))), fileLength);

    /// <summary>Counts the pages asked for again in the same file, before any is copied.</summary>
    /// <exception cref="InvalidDataException">There are too many of them.</exception>
    public void Repeat(int pages)
    {
        IsRepeating = true;
        Count((long)pages * StepsPerRepeat);
        IsRepeating = false;
    }

    /// <summary>Counts whole steps: items, entries, names.</summary>
    /// <exception cref="InvalidDataException">The call does more than it may.</exception>
    public void Count(long steps) => Add(steps * Step);

    /// <summary>Counts eighths of a step: bytes decoded, words read, references followed.</summary>
    public void Read(long eighths) => Add(eighths * Eighth);

    /// <summary>Counts the bytes of a string or of the data of a stream written again, in the work and in the file they are for.</summary>
    /// <exception cref="InvalidDataException">The call does more than it may, or its files are too large together.</exception>
    public void Write(long bytes)
    {
        _copied += bytes;
        _copiedAgain += IsRepeating ? bytes : 0;
        CheckOutput();
        Add(bytes);
    }

    /// <summary>Counts a new file, once written, by its size: what was copied for it is part of it.</summary>
    /// <exception cref="InvalidDataException">The files of the call are too large together.</exception>
    public void Finish(long length)
    {
        _written += length;
        _copied = 0;
        CheckOutput();
    }

    // Most of what was done or copied was for pages asked for again, not for what pages share.
    private bool IsMostlyRepeated => _spentAgain > _spent / 2 || _copiedAgain > (_written + _copied) / 2;

    /// <summary>The refusal of a call that does more than it may.</summary>
    public InvalidDataException Exceeded() => new(IsMostlyRepeated
        ? "Pages are asked for too many times in one file: each time, a page is copied again with all it shows. Fewer times can work."
        : "The pages share contents, fonts, notes or other objects that lead to too much work to copy them. Fewer pages at a time can work.");

    private void CheckOutput()
    {
        if (_written + _copied > _maxOutput)
        {
            throw new InvalidDataException(FormattableString.Invariant($"The new files would take more than {_maxOutput >> 20} MiB together: ")
                + (IsMostlyRepeated ? "a page asked for several times in one file is copied each time, with its images, fonts and other data. Ask for it fewer times."
                    : "each holds again the images, fonts or other data that its pages share with others. Copy fewer pages at a time, or put more pages in each file."));
        }
    }

    private void Add(long parts)
    {
        _spent += parts;
        _spentAgain += IsRepeating ? parts : 0;
        if (IsExceeded)
        {
            throw Exceeded();
        }
    }
}
