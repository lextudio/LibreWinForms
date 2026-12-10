using System.Drawing;
using System.Numerics;
using ProGPU.Text;

namespace ProGPU.SystemDrawing;

/// <summary>
/// Draws glyphs that a separate text engine has already placed, such as a rich-text layout. Use
/// <see cref="DrawingTextLayout"/> for text that System.Drawing lays out itself.
/// </summary>
public static class DrawingGlyphs
{
    /// <summary>The face that <paramref name="font"/> draws with.</summary>
    public static TtfFont GetTypeface(Font font)
    {
        ArgumentNullException.ThrowIfNull(font);
        return font.TtfFont;
    }

    /// <param name="fontSize">Em size in the units of the current transform.</param>
    /// <param name="positions">Glyph origins on the baseline, relative to <paramref name="origin"/>.</param>
    /// <param name="syntheticBold">Emboldens a face that has no bold design of its own.</param>
    /// <param name="syntheticItalic">Slants a face that has no italic design of its own.</param>
    public static void Draw(Graphics graphics, TtfFont typeface, float fontSize, ushort[] glyphs, Vector2[] positions,
        Brush brush, PointF origin, bool syntheticBold = false, bool syntheticItalic = false)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        ArgumentNullException.ThrowIfNull(typeface);
        ArgumentNullException.ThrowIfNull(glyphs);
        ArgumentNullException.ThrowIfNull(positions);
        ArgumentNullException.ThrowIfNull(brush);
        if (glyphs.Length != positions.Length)
            throw new ArgumentException("Every glyph needs one position.", nameof(positions));
        if (!float.IsFinite(fontSize) || fontSize <= 0) throw new ArgumentOutOfRangeException(nameof(fontSize));
        if (glyphs.Length != 0)
            graphics.DrawPlacedGlyphs(typeface, fontSize, glyphs, positions, brush, origin, syntheticBold, syntheticItalic);
    }
}
