// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>
/// How much one call that copies pages may do besides reading the document once and writing the new files: looking up again,
/// for another page or another part, what a content names, following again the notes of a page, decoding again a content
/// pages share. A few kilobytes can ask for it from thousands of pages or parts. The first time is free, as the size of the
/// document bounds it, and so is what is copied, as it is written.
/// </summary>
/// <param name="passes">How many times the pages asked for go through the document: the caller, not the document, asks for more
/// than one.</param>
internal sealed class CopyBudget(int passes = 1)
{
    /// <summary>How many lookups one new file may take.</summary>
    public const int MaxPerFile = 2_000_000;

    /// <summary>How many lookups all the new files of one call may take, each time their pages go through the document: a
    /// thousand names shared by fifteen thousand pages.</summary>
    public const int MaxPerCall = 20_000_000;

    // Decoding and reading as many bytes of a content takes about as long as one lookup: a call may read 160 MB again.
    private const int BytesPerLookup = 8;

    private readonly HashSet<ContentUse> _applied = [];

    /// <summary>The lookups counted so far.</summary>
    public long Spent { get; private set; }

    /// <summary>The budget of a call that copies <paramref name="asked"/> pages, repeated ones included, out of <paramref name="pages"/>.</summary>
    public static CopyBudget For(int asked, int pages) => new(Math.Max(1, (int)Math.Ceiling(asked / (double)Math.Max(1, pages))));

    /// <summary>Whether a content is looked up for the first time in this call.</summary>
    public bool IsFirst(ContentUse use) => _applied.Add(use);

    /// <exception cref="InvalidDataException">The call does more than it may.</exception>
    public void Count(long lookups)
    {
        Spent += lookups;
        if (Spent > (long)MaxPerCall * passes)
        {
            throw Exceeded();
        }
    }

    /// <summary>Counts bytes read once more.</summary>
    public void Read(long bytes) => Count(1 + (bytes / BytesPerLookup));

    public static InvalidDataException Exceeded() => new("The contents of the pages share their resources too many times to be followed.");
}
