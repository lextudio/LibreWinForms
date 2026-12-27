// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

// Explicitly selected by plain and masked EDIT controls, not all TextBoxBase
// derivatives. Rich-edit/native top-level frames retain their own contracts.
internal static class PortableEditFrame
{
    internal static Padding GetWindowAdornments(BorderStyle style)
    {
        Size border = style switch
        {
            BorderStyle.FixedSingle => SystemInformation.BorderSize,
            BorderStyle.Fixed3D => SystemInformation.Border3DSize,
            _ => Size.Empty
        };
        return new Padding(border.Width, border.Height, border.Width, border.Height);
    }

    internal static Rectangle GetTextViewport(Rectangle client, BorderStyle style)
    {
        int factor = style switch { BorderStyle.FixedSingle => 2, BorderStyle.Fixed3D => 1, _ => 0 };
        Size border = SystemInformation.BorderSize;
        int x = factor * border.Width;
        int y = factor * border.Height;
        return new Rectangle(x, y, Math.Max(0, client.Width - 2 * x), Math.Max(0, client.Height - 2 * y));
    }

    internal static void PaintNonClient(Graphics graphics, Size size, BorderStyle style)
    {
        if (style == BorderStyle.Fixed3D)
        {
            ControlPaint.DrawBorder3D(graphics, new Rectangle(Point.Empty, size), Border3DStyle.Sunken);
        }
    }

    /// <summary>Paints the border of a window that has no text viewport of its own.</summary>
    internal static void PaintWindowBorder(Graphics graphics, Size size, BorderStyle style)
    {
        if (style == BorderStyle.FixedSingle)
        {
            ControlPaint.DrawBorder(graphics, new Rectangle(Point.Empty, size), SystemColors.WindowFrame, ButtonBorderStyle.Solid);
        }
        else
        {
            PaintNonClient(graphics, size, style);
        }
    }

    internal static void PaintClientBorder(Graphics graphics, Rectangle client, BorderStyle style)
    {
        if (style != BorderStyle.FixedSingle)
        {
            return;
        }

        Size border = SystemInformation.BorderSize;
        Rectangle interior = new(border.Width, border.Height,
            Math.Max(0, client.Width - 2 * border.Width), Math.Max(0, client.Height - 2 * border.Height));
        foreach (Rectangle side in GetSides(client, interior))
        {
            graphics.FillRectangle(SystemBrushes.WindowFrame, side);
        }
    }

    /// <summary>The parts of a frame above, below, left and right of what is inside; they do not overlap.</summary>
    internal static Rectangle[] GetSides(Rectangle outside, Rectangle inside)
    {
        inside.Intersect(outside);
        if (inside.Width <= 0 || inside.Height <= 0)
        {
            return [outside];
        }

        return
        [
            Rectangle.FromLTRB(outside.Left, outside.Top, outside.Right, inside.Top),
            Rectangle.FromLTRB(outside.Left, inside.Bottom, outside.Right, outside.Bottom),
            Rectangle.FromLTRB(outside.Left, inside.Top, inside.Left, inside.Bottom),
            Rectangle.FromLTRB(inside.Right, inside.Top, outside.Right, inside.Bottom),
        ];
    }
}
#endif
