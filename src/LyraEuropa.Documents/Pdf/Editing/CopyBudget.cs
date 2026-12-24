// SPDX-License-Identifier: EUPL-1.2
using System.Numerics;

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
/// A page asked for again in one file is copied again, and all its copies are held until that file is written: they allow no more work nor bytes,
/// and the memory their objects take has a limit of its own, whatever the size of the document (<see cref="MaxHeld"/>). The files of a
/// call are made one after the other, and nothing of these copies is kept once theirs is written: this limit is for each file.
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

    /// <summary>How many bytes of memory the objects copied for pages asked for again in one file may take together. It does not grow with the
    /// document: a small one may hold an array of hundreds of thousands of empty dictionaries, each written with five bytes and held
    /// with eighty.</summary>
    public const long MaxHeld = 384L << 20;

    /// <summary>How many bytes a page asked for again takes besides the objects it leads to: its boxes, its rotation and its resources.</summary>
    public const int HeldPerRepeat = 768;

    /// <summary>How many bytes the number of an object of a new file takes, with its place in the table.</summary>
    public const int HeldPerObject = 48;

    /// <summary>How many bytes an entry takes at most in a dictionary, with its place there.</summary>
    public const int HeldPerEntry = 88;

    // A list that grows starts with four places, then doubles.
    private const int FirstPlaces = 4;

    // Above this many entries, a dictionary keeps their positions too.
    private const int MaxScanned = 16;

    // The parts of a step.
    private const int Step = 64;
    private const int Eighth = Step / 8;

    private readonly long _limit = (MaxPerCall + (StepsPerByte * fileLength)) * passes * Step;
    private readonly long _maxOutput = MaxOutput + (OutputPerByte * fileLength * passes);
    private long _spent;

    // The bytes of the files written, and those of the strings and streams copied for the next one.
    private long _written;
    private long _copied;

    // What was counted for pages asked for again, of the work and of the bytes copied, and the memory their objects take in the file
    // being made.
    private long _spentAgain;
    private long _copiedAgain;
    private long _held;

    /// <summary>Whether what is counted is for a page its file holds already.</summary>
    public bool IsRepeating { get; set; }

    /// <summary>The steps counted so far.</summary>
    public long Spent => _spent / Step;

    /// <summary>The bytes of the new files written so far.</summary>
    public long Written => _written;

    /// <summary>The bytes of strings and streams copied for the next file.</summary>
    public long Copied => _copied;

    /// <summary>The bytes of memory taken by the objects copied for pages asked for again in the file being made.</summary>
    public long Held => _held;

    /// <summary>Whether the call did more than it may: it must then end, whatever was being read.</summary>
    public bool IsExceeded => _spent > _limit;

    /// <summary>How many bytes may still be decoded.</summary>
    public long BytesLeft => Math.Max(0, (_limit - _spent) / Eighth);

    /// <summary>The budget of a call that copies <paramref name="asked"/> pages, repeated ones included, out of the
    /// <paramref name="pages"/> of a document of <paramref name="fileLength"/> bytes; <paramref name="repeated"/> of them are in
    /// their file already.</summary>
    public static CopyBudget For(int asked, int pages, long fileLength = 0, int repeated = 0) =>
        new(Math.Max(1, (int)Math.Ceiling((asked - repeated) / (double)Math.Max(1, pages))), fileLength);

    /// <summary>Counts the pages asked for again in the file about to be made, before any is copied.</summary>
    /// <exception cref="InvalidDataException">There are too many of them.</exception>
    public void Repeat(int pages)
    {
        IsRepeating = true;
        Count((long)pages * StepsPerRepeat);
        Hold((long)pages * HeldPerRepeat);
        IsRepeating = false;
    }

    /// <summary>Counts whole steps: items, entries, names.</summary>
    /// <exception cref="InvalidDataException">The call does more than it may.</exception>
    public void Count(long steps) => Add(steps * Step);

    /// <summary>Counts an object of a new file: its place in the table and, unless <paramref name="isFree"/>, the work.</summary>
    /// <exception cref="InvalidDataException">The call does more than it may.</exception>
    public void AddObject(bool isFree)
    {
        Count(isFree && !IsRepeating ? 0 : StepsPerObject);
        Hold(HeldPerObject);
    }

    /// <summary>Counts the memory something copied takes until its file is written, when it is for a page asked for again.</summary>
    /// <exception cref="InvalidDataException">What is copied again takes more than <see cref="MaxHeld"/>.</exception>
    public void Hold(long bytes)
    {
        if (!IsRepeating)
        {
            return;
        }

        _held += bytes;
        if (_held > MaxHeld)
        {
            throw new InvalidDataException(TooManyTimes);
        }
    }

    /// <summary>Counts the memory a dictionary, or that of a stream, takes, but for what its entries lead to.</summary>
    public void HoldDictionary(int entries) => Hold(72 + Places(entries, 16) + (entries > MaxScanned ? 80 + (56L * entries) : 0));

    /// <summary>Counts the memory an array takes, but for what its items lead to.</summary>
    public void HoldArray(int items) => Hold(56 + Places(items, 8));

    private static long Places(int count, int size) => count == 0 ? 0 : 24 + (size * (long)BitOperations.RoundUpToPowerOf2((uint)Math.Max(FirstPlaces, count)));

    /// <summary>Counts eighths of a step: bytes decoded, words read, references followed.</summary>
    public void Read(long eighths) => Add(eighths * Eighth);

    /// <summary>Counts the bytes of a string or of the data of a stream written again, in the work and in the file they are for.</summary>
    /// <exception cref="InvalidDataException">The call does more than it may, or its files are too large together.</exception>
    public void Write(long bytes)
    {
        _copied += bytes;
        _copiedAgain += IsRepeating ? bytes : 0;
        CheckOutput(_copied);
        Add(bytes);
    }

    /// <summary>Checks the size of the file being written, <paramref name="length"/> bytes so far: numbers, references and signs take
    /// more there than what was counted when they were copied.</summary>
    /// <exception cref="InvalidDataException">The files of the call are too large together.</exception>
    public void Check(long length) => CheckOutput(length);

    /// <summary>Counts a new file, once written, by its size: what was copied for it is part of it, and no longer held.</summary>
    /// <exception cref="InvalidDataException">The files of the call are too large together.</exception>
    public void Finish(long length)
    {
        _written += length;
        _copied = 0;
        _held = 0;
        CheckOutput(0);
    }

    // Most of what was done or copied was for pages asked for again, not for what pages share.
    private bool IsMostlyRepeated => _spentAgain > _spent / 2 || _copiedAgain > (_written + _copied) / 2;

    /// <summary>The refusal of a call that does more than it may.</summary>
    public InvalidDataException Exceeded() => new(IsMostlyRepeated
        ? TooManyTimes
        : "The pages share contents, fonts, notes or other objects that lead to too much work to copy them. Fewer pages at a time can work.");

    private const string OpenedAgain = "PdfEditor.Merge given the document, or a file of the pages wanted, opened again for each copy (PdfDocument.Open) has no such limit, and writes only once for each what several pages show.";

    private const string TooManyTimes = "Pages are asked for too many times in one file: each time, a page is copied again with all it shows. Fewer times can work. " + OpenedAgain;

    private void CheckOutput(long current)
    {
        if (_written + current > _maxOutput)
        {
            throw new InvalidDataException(FormattableString.Invariant($"The new files would take more than {_maxOutput >> 20} MiB together: ")
                + (IsMostlyRepeated ? "a page asked for several times in one file is copied each time, with its images, fonts and other data. Ask for it fewer times. " + OpenedAgain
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
