using System.Drawing.Text;
using System.Numerics;
using ProGPU.Scene;
using ProGPU.SystemDrawing;

namespace System.Drawing;

public partial class Graphics
{
    internal DrawingTextLayout CreateRetainedTextLayout(string text, Font font,
        SizeF layoutSize, StringFormat? format, ProGPU.Text.SourceDeviceLineMetrics? sourceMetrics = null,
        bool sourceGdiText = false, DrawingGdiFontQuality? requestedGdiQuality = null, bool splitLines = true)
    {
        EnsureNotDisposed();
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(font);
        if (sourceMetrics is not null) ValidateSourceLineFrame(font);
        if (!float.IsFinite(layoutSize.Width) || !float.IsFinite(layoutSize.Height) ||
            layoutSize.Width < 0 || layoutSize.Height < 0)
            throw new ArgumentOutOfRangeException(nameof(layoutSize));
        using StringFormat selected = format is null ? new StringFormat() : new StringFormat(format);
        if (format is null)
        {
            selected.Trimming = StringTrimming.None;
            selected.SetDigitSubstitution(0, StringDigitSubstitute.None);
        }
        if (selected.HotkeyPrefix != HotkeyPrefix.None ||
            selected.DigitSubstitutionMethod != StringDigitSubstitute.None ||
            selected.Trimming != StringTrimming.None ||
            (selected.FormatFlags & (StringFormatFlags.DirectionVertical | StringFormatFlags.LineLimit)) != 0)
            throw new NotSupportedException(
                "Retained interaction requires complete horizontal source text without mnemonic, digit or trimming rewrites.");
        const StringFormatFlags supported = StringFormatFlags.DirectionRightToLeft | StringFormatFlags.FitBlackBox |
            StringFormatFlags.DisplayFormatControl | StringFormatFlags.NoFontFallback | StringFormatFlags.MeasureTrailingSpaces |
            StringFormatFlags.NoWrap | StringFormatFlags.NoClip;
        if ((selected.FormatFlags & ~supported) != 0)
            throw new NotSupportedException("Unknown retained text-format flags.");
        _ = font.GetHeight(this); // Reject disposed caller fonts before borrowing their immutable face.
        // Lines at the left and top do not depend on each other. Any other alignment, right-to-left text and tab stops
        // keep the one layout.
        if (splitLines && selected.Alignment == StringAlignment.Near && selected.LineAlignment == StringAlignment.Near &&
            (selected.FormatFlags & StringFormatFlags.DirectionRightToLeft) == 0 &&
            selected.GetTabStops(out _).Length == 0 && DrawingTextParagraphs.IsSplit(text))
            return CreateParagraphTextLayout(text, font, layoutSize, selected, sourceMetrics, sourceGdiText, requestedGdiQuality);
        FormattedTextLayout formatted = CreateFormattedTextLayout(text, font, layoutSize, selected,
            retainCompleteParagraph: true, sourceMetrics: sourceMetrics);
        var offset = new Vector2(
            GetNoWrapAlignmentOffset(formatted.Layout.ContentSize.X, layoutSize.Width,
                selected.Alignment, selected.FormatFlags),
            GetRectangleAlignmentOffset(formatted.Layout.ContentSize.Y, layoutSize.Height, selected.LineAlignment));
        var decorations = new List<PreparedDrawingTextDecoration>();
        DrawFontDecorations(formatted.Layout, font, null!, Vector2.Zero, Matrix4x4.Identity, decorations);
        return new DrawingTextLayout(formatted.Layout, layoutSize, offset,
            GetLineHeight(font, formatted.Layout.FontSize, sourceMetrics), DpiX, DpiY, font.Style,
            (selected.FormatFlags & StringFormatFlags.NoClip) == 0,
            PrepareDrawingGlyphRuns(formatted.Layout), decorations.ToArray(), sourceGdiText, requestedGdiQuality);
    }

    private DrawingTextLayout CreateParagraphTextLayout(string text, Font font, SizeF layoutSize, StringFormat format,
        ProGPU.Text.SourceDeviceLineMetrics? sourceMetrics, bool sourceGdiText, DrawingGdiFontQuality? requestedGdiQuality)
    {
        bool clip = (format.FormatFlags & StringFormatFlags.NoClip) == 0;
        // The whole text is clipped once, not each line.
        format.FormatFlags |= StringFormatFlags.NoClip;
        float fontSize = GetFontPixelSize(font);
        float lineHeight = GetLineHeight(font, fontSize, sourceMetrics);
        var key = new DrawingTextParagraphs.Key(font.TtfFont, fontSize, font.Style, DpiX, DpiY,
            (format.FormatFlags & StringFormatFlags.NoWrap) != 0 ? 0 : layoutSize.Width, format.FormatFlags,
            sourceMetrics?.Height, sourceMetrics?.Ascent, sourceGdiText, requestedGdiQuality);
        DrawingTextParagraphs paragraphs = DrawingTextParagraphs.Create(key, text, lineHeight, line =>
            CreateRetainedTextLayout(line, font, layoutSize, format, sourceMetrics, sourceGdiText, requestedGdiQuality));
        return new DrawingTextLayout(paragraphs, text, layoutSize, lineHeight, DpiX, DpiY, fontSize, font.Style, clip,
            sourceGdiText, requestedGdiQuality);
    }

    private void DrawParagraphTextLayout(DrawingTextLayout layout, DrawingTextParagraphs paragraphs, Brush brush, PointF location,
        DrawingGdiSystemSettings? systemSettings, DrawingGdiTextPolicy? capturedPolicy)
    {
        if (layout.Clip)
            _context.PushClip(new Rect(location.X, location.Y, layout.LayoutSize.Width, layout.LayoutSize.Height), CurrentTransform4x4());
        try
        {
            // What lies outside the window or bitmap is not drawn. Ink can reach out of its line, so the band is two font sizes larger.
            RectangleF visible = GetFiniteDrawingUniverse();
            float margin = 2 * layout.FontSize;
            foreach ((DrawingTextLayout line, float top) in paragraphs.GetLines(
                visible.Top - location.Y - margin, visible.Bottom - location.Y + margin))
                DrawRetainedTextLayout(line, brush, location with { Y = location.Y + top }, systemSettings, capturedPolicy);
        }
        finally
        {
            if (layout.Clip) _context.PopClip();
        }
    }

    internal void DrawRetainedTextLayout(DrawingTextLayout layout, Brush brush, PointF location,
        DrawingGdiSystemSettings? systemSettings = null, DrawingGdiTextPolicy? capturedPolicy = null)
    {
        EnsureNotDisposed();
        if (DpiX != layout.DpiX || DpiY != layout.DpiY)
            throw new InvalidOperationException("Recreate the retained text layout for the current target DPI.");
        if (!float.IsFinite(location.X) || !float.IsFinite(location.Y))
            throw new ArgumentOutOfRangeException(nameof(location));
        if (layout.Paragraphs is { } paragraphs)
        {
            DrawParagraphTextLayout(layout, paragraphs, brush, location, systemSettings, capturedPolicy);
            return;
        }
        DrawingGdiPlusTextPolicy? sourcePolicy = layout.SourceGdiText ? null : CaptureGdiPlusTextPolicy();
        Vector2 origin = new Vector2(location.X, location.Y) + layout.Offset;
        Matrix4x4 transform = CurrentTransform4x4();
        DrawingGdiTextPolicy? policy = capturedPolicy ?? (layout.RequestedGdiQuality is { } quality
            ? new DrawingGdiTextPolicy(quality, systemSettings) : null);
        PreparedDrawingGlyphPaint prepared = PrepareDrawingGlyphPaint(layout.Runs, layout.Style,
            layout.FontSize, brush, origin, transform, sourcePolicy, layout.SourceGdiText, policy);
        bool clipPushed = false;
        Exception? primary = null;
        try
        {
            if (layout.Clip)
            {
                _context.PushClip(new Rect(location.X, location.Y, layout.LayoutSize.Width, layout.LayoutSize.Height), transform);
                clipPushed = true;
            }
            DrawPreparedGlyphRuns(layout.Runs, layout.Style, layout.FontSize, origin, transform, layout.SourceGdiText, prepared);
            if (layout.Decorations.Length != 0)
            {
                var nativeBrush = TransformBrush(brush);
                foreach (PreparedDrawingTextDecoration decoration in layout.Decorations)
                    _context.DrawRectangle(nativeBrush, null, decoration.Place(origin), transform);
            }
        }
        catch (Exception failure) { primary = failure; throw; }
        finally
        {
            try { ReleaseNativeGlyphPaint(prepared.Native, primary); }
            finally { if (clipPushed) _context.PopClip(); }
        }
    }

    internal void DrawPlacedGlyphs(ProGPU.Text.TtfFont typeface, float fontSize, ushort[] glyphs, Vector2[] positions,
        Brush brush, PointF origin, bool syntheticBold, bool syntheticItalic)
    {
        EnsureNotDisposed();
        _context.DrawGlyphRun(glyphs, positions, typeface, fontSize, TransformBrush(brush),
            new Vector2(origin.X, origin.Y), CurrentTransform4x4(), syntheticBold, syntheticItalic);
    }
}
