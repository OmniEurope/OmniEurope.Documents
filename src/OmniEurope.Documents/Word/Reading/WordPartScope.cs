// SPDX-License-Identifier: EUPL-1.2
using System.Xml.Linq;
using OmniEurope.Documents.Internal;

namespace OmniEurope.Documents.Word.Reading;

/// <summary>
/// What the drawing and ink readers need from the content part they read: the read context, the part's name, its
/// relationships by id, and a way to read the blocks of a text box with the same part. The content reader builds it,
/// so these readers depend on this scope and never on the content reader itself.
/// </summary>
internal sealed record WordPartScope(
    WordReadContext Context,
    string Part,
    Func<string?, OpcRelationship?> Relationship,
    Func<XElement, List<WordBlock>> Blocks);
