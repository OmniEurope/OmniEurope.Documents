// SPDX-License-Identifier: EUPL-1.2
using LyraEuropa.Documents.Pdf.Objects;

namespace LyraEuropa.Documents.Pdf.Editing;

/// <summary>Where a page, a content or a Type 3 font finds what it names: its own resources, then, for the names they
/// lack, those of whatever draws it, up to the page.</summary>
internal sealed class ResourceScope(PdfDictionary? own)
{
    /// <summary>Its own resources.</summary>
    public PdfDictionary? Own => own;

    /// <summary>Whether nothing draws it: it is that of the resources of a page or of a field.</summary>
    public bool IsOutermost { get; init; }

    /// <summary>The contents without resources of their own read as if they were part of it.</summary>
    public HashSet<PdfStream> Contents { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The scope all the contents without resources of their own that it draws share, once there is one.</summary>
    public ResourceScope? Lent { get; set; }

    /// <summary>The scopes it is drawn from.</summary>
    public HashSet<ResourceScope> Callers { get; } = [];

    /// <summary>The open scopes of what it draws: they see the resources it sees.</summary>
    public HashSet<ResourceScope> OpenDrawn { get; } = [];

    /// <summary>Whether it, or something it draws, needs the resources of its callers: they are looked up only then.</summary>
    public bool IsOpen { get; set; }

    /// <summary>The resources of its callers, once it is open.</summary>
    public HashSet<PdfDictionary> Outer { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>What its contents use, each once.</summary>
    public HashSet<ContentUse> Uses { get; } = [];

    /// <summary>Whether one of its contents may use everything.</summary>
    public bool ReadsAll { get; set; }

    /// <summary>The names used, with the codes shown with each (a font, or a graphics state that may set one).</summary>
    public Dictionary<(string Category, string Name), CodeSet> Names { get; } = [];

    /// <summary>The names used that its own resources lack.</summary>
    public List<(string Category, string Name)> Missing { get; } = [];
}
