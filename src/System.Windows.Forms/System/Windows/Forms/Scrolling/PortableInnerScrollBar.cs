// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Windows.Forms.VisualStyles;

namespace System.Windows.Forms;

/// <summary>
///  The scroll bar inside a list, a tree or a rich text box. Windows draws it as it draws a <see cref="ScrollBar"/>;
///  here the control that scrolls draws it with the same parts.
/// </summary>
internal static class PortableInnerScrollBar
{
    /// <summary>The length of an arrow: a square, or half the bar when the bar is short.</summary>
    internal static int GetArrow(Rectangle bar, bool vertical)
        => vertical ? Math.Min(bar.Width, bar.Height / 2) : Math.Min(bar.Height, bar.Width / 2);

    /// <summary>The length between the arrows, in which the thumb moves.</summary>
    internal static int GetTrack(Rectangle bar, bool vertical)
        => (vertical ? bar.Height : bar.Width) - (2 * GetArrow(bar, vertical));

    /// <summary>The thumb as a distance from the bar's start and a length; both are 0 when there is nothing to scroll.</summary>
    internal static (float Start, float Length) GetThumb(Rectangle bar, bool vertical, float visible, float range, float position)
    {
        int track = GetTrack(bar, vertical);
        if (range <= 0 || track <= 0)
        {
            return (0, 0);
        }

        float length = Math.Min(track, Math.Max(16, track * visible / (visible + range)));
        return (GetArrow(bar, vertical) + ((track - length) * position / range), length);
    }

    /// <summary>-1 or 1 when the position along the bar is on the first or the last arrow, otherwise 0.</summary>
    internal static int HitArrow(Rectangle bar, bool vertical, float position)
    {
        int arrow = GetArrow(bar, vertical);
        return position < arrow ? -1 : position >= (vertical ? bar.Height : bar.Width) - arrow ? 1 : 0;
    }

    internal static void Paint(Graphics graphics, Rectangle bar, bool vertical, (float Start, float Length) thumb, bool enabled, bool pressed = false)
    {
        if (bar.Width <= 0 || bar.Height <= 0)
        {
            return;
        }

        // A bar with nothing to scroll is disabled.
        enabled &= thumb.Length > 0;
        ScrollBarState state = enabled ? ScrollBarState.Normal : ScrollBarState.Disabled;
        int arrow = GetArrow(bar, vertical);
        int start = (int)Math.Round(thumb.Start), length = (int)Math.Round(thumb.Length);
        Rectangle track = Part(arrow, GetTrack(bar, vertical));
        Rectangle thumbBounds = Part(start, length);
        // Between the arrows of a very short bar is no room for a thumb.
        bool showThumb = enabled && length >= 6;
        if (ScrollBarRenderer.IsSupported)
        {
            if (track is { Width: > 0, Height: > 0 })
            {
                if (vertical)
                    ScrollBarRenderer.DrawUpperVerticalTrack(graphics, track, state);
                else
                    ScrollBarRenderer.DrawLeftHorizontalTrack(graphics, track, state);
            }

            if (showThumb)
            {
                ScrollBarState thumbState = pressed ? ScrollBarState.Pressed : ScrollBarState.Normal;
                if (vertical)
                    ScrollBarRenderer.DrawVerticalThumb(graphics, thumbBounds, thumbState);
                else
                    ScrollBarRenderer.DrawHorizontalThumb(graphics, thumbBounds, thumbState);
            }
        }
        else
        {
            graphics.FillRectangle(SystemBrushes.ScrollBar, track);
            if (showThumb)
            {
                ControlPaint.DrawButton(graphics, thumbBounds, ButtonState.Normal);
            }
        }

        ScrollBar.PaintPortableArrow(graphics, Part(0, arrow), vertical ? ScrollButton.Up : ScrollButton.Left, state);
        ScrollBar.PaintPortableArrow(graphics, Part((vertical ? bar.Height : bar.Width) - arrow, arrow),
            vertical ? ScrollButton.Down : ScrollButton.Right, state);

        Rectangle Part(int offset, int extent) => vertical
            ? new(bar.X, bar.Y + offset, bar.Width, extent)
            : new(bar.X + offset, bar.Y, extent, bar.Height);
    }
}
#endif
