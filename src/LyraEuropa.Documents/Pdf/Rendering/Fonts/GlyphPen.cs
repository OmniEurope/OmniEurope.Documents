// SPDX-License-Identifier: EUPL-1.2
namespace LyraEuropa.Documents.Pdf.Rendering.Fonts;

/// <summary>
/// Draws the outline of a glyph from the relative moves, lines and curves of a charstring, of Type 1 or Type 2: each starts
/// where the one before ended, and a contour is closed where the next one starts.
/// </summary>
/// <param name="offsetX">How far the outline is drawn from where the charstring puts it.</param>
/// <param name="offsetY">The same, upwards.</param>
internal sealed class GlyphPen(double offsetX = 0, double offsetY = 0)
{
    private double _x;
    private double _y;
    private bool _open;

    /// <summary>What was drawn so far.</summary>
    public List<GlyphCommand> Commands { get; } = [];

    /// <summary>The current point as the charstring counts it.</summary>
    public (double X, double Y) Position
    {
        get => (_x, _y);
        set => (_x, _y) = value;
    }

    /// <summary>The current point where it is drawn.</summary>
    public (double X, double Y) Drawn => (_x + offsetX, _y + offsetY);

    /// <summary>Moves the current point without starting a contour.</summary>
    public void Skip(double dx, double dy) => (_x, _y) = (_x + dx, _y + dy);

    /// <summary>Closes the contour and starts another one.</summary>
    public void Move(double dx, double dy)
    {
        Close();
        Skip(dx, dy);
        Commands.Add(new GlyphCommand('M', _x + offsetX, _y + offsetY));
        _open = true;
    }

    public void Line(double dx, double dy)
    {
        Skip(dx, dy);
        Commands.Add(new GlyphCommand('L', _x + offsetX, _y + offsetY));
    }

    public void Curve(double dx1, double dy1, double dx2, double dy2, double dx3, double dy3)
    {
        var (x1, y1) = (_x + dx1, _y + dy1);
        var (x2, y2) = (x1 + dx2, y1 + dy2);
        (_x, _y) = (x2 + dx3, y2 + dy3);
        Commands.Add(new GlyphCommand('C', x1 + offsetX, y1 + offsetY, x2 + offsetX, y2 + offsetY, _x + offsetX, _y + offsetY));
    }

    public void Close()
    {
        if (_open)
        {
            Commands.Add(new GlyphCommand('Z'));
            _open = false;
        }
    }
}
