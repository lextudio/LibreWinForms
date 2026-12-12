// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class TextBox
{
    // What the desktop's input method is composing, shown at the caret until it commits the final text.
    private string _portableComposition = string.Empty;
    private int _portableCompositionCaret = -1;

    /// <summary>Where the input method's text goes, in client coordinates; false when this box takes no text now.</summary>
    internal bool TryGetPortableTextInputCaret(out RectangleF caret, out bool password)
    {
        caret = _portableCaretBounds;
        password = _useSystemPasswordChar || _passwordChar != '\0';
        return Focused && Enabled && !ReadOnly && IsHandleCreated && !IsDisposed && !caret.IsEmpty;
    }

    internal void SetPortableComposition(string text, int caret)
    {
        text ??= string.Empty;
        if (_portableComposition == text && _portableCompositionCaret == caret)
            return;
        _portableComposition = text;
        _portableCompositionCaret = text.Length == 0 ? -1 : Math.Clamp(caret, -1, text.Length);
        Invalidate();
    }

    // A bounded proposal: the portable text renderer measures nothing against an empty one.
    private static readonly Size s_portableCompositionMeasure = new(short.MaxValue, short.MaxValue);

    private bool HasPortableComposition => _portableComposition.Length > 0;

    /// <summary>Draws the composition over the text at the caret, underlined, with the input method's caret.</summary>
    private void PaintPortableComposition(Graphics graphics)
    {
        if (!HasPortableComposition || _portableCaretBounds.IsEmpty || !Focused)
            return;

        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        RectangleF anchor = _portableCaretBounds;
        Size size = TextRenderer.MeasureText(graphics, _portableComposition, Font, s_portableCompositionMeasure, flags);
        int height = Math.Max(size.Height, (int)Math.Ceiling(anchor.Height));
        var box = new Rectangle((int)Math.Floor(anchor.X), (int)Math.Floor(anchor.Y), size.Width, height);
        using (var background = new SolidBrush(BackColor))
            graphics.FillRectangle(background, box);
        TextRenderer.DrawText(graphics, _portableComposition, Font, box, ForeColor, flags);
        using var ink = new SolidBrush(ForeColor);
        graphics.FillRectangle(ink, box.X, box.Bottom - 1, box.Width, 1);
        if (_portableCompositionCaret >= 0)
        {
            int x = _portableCompositionCaret == 0 ? 0 : TextRenderer.MeasureText(graphics,
                _portableComposition[.._portableCompositionCaret], Font, s_portableCompositionMeasure, flags).Width;
            graphics.FillRectangle(ink, box.X + x, box.Y, Math.Max(1, SystemInformation.CaretWidth), box.Height);
        }
    }
}
#endif
