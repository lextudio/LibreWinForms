// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms.VisualStyles;

namespace System.Windows.Forms;

public abstract partial class ScrollBar
{
    protected override void OnPaint(PaintEventArgs e)
    {
        bool vertical = _scrollOrientation == ScrollOrientation.VerticalScroll;
        Rectangle client = ClientRectangle;
        int length = vertical ? client.Height : client.Width;
        int breadth = vertical ? client.Width : client.Height;
        if (length > 0 && breadth > 0)
        {
            PortableScrollBarGeometry geometry = ReadPortableScrollBarGeometry();
            int arrow = geometry.Arrow;
            Rectangle thumbBounds = geometry.Part(geometry.Start, geometry.Thumb);
            Rectangle trackBounds = geometry.Part(arrow, geometry.Track);
            bool enabled = Enabled;
            bool themed = ScrollBarRenderer.IsSupported;
            ScrollBarState state = enabled ? ScrollBarState.Normal : ScrollBarState.Disabled;
            ScrollBarState thumbState = PortableScrollBarVisualState(PortableScrollBarPart.Thumb, geometry, enabled);
            GraphicsState saved = e.Graphics.Save();
            try
            {
                e.Graphics.SetClip(client, CombineMode.Intersect);
                e.Graphics.SetClip(e.ClipRectangle, CombineMode.Intersect);
                if (themed)
                {
                    if (vertical)
                        ScrollBarRenderer.DrawUpperVerticalTrack(e.Graphics, trackBounds, state);
                    else
                        ScrollBarRenderer.DrawLeftHorizontalTrack(e.Graphics, trackBounds, state);
                }
                else
                {
                    using SolidBrush background = new(SystemColors.ScrollBar);
                    e.Graphics.FillRectangle(background, trackBounds);
                }

                DrawTrackState(PortableScrollBarPart.PageDecrement,
                    geometry.Part(arrow, Math.Max(0, geometry.Start - arrow)), upper: true);
                int afterThumb = Math.Clamp(geometry.Start + geometry.Thumb, arrow, arrow + geometry.Track);
                DrawTrackState(PortableScrollBarPart.PageIncrement,
                    geometry.Part(afterThumb, arrow + geometry.Track - afterThumb), upper: false);

                // Native thumb metadata can extend beyond a tiny track. Keep its
                // measured frame, but never paint over the independent arrows.
                GraphicsState thumbClip = e.Graphics.Save();
                try
                {
                    e.Graphics.SetClip(trackBounds, CombineMode.Intersect);
                    if (themed)
                    {
                        if (vertical)
                            ScrollBarRenderer.DrawVerticalThumb(e.Graphics, thumbBounds, thumbState);
                        else
                            ScrollBarRenderer.DrawHorizontalThumb(e.Graphics, thumbBounds, thumbState);
                    }
                    else
                    {
                        ControlPaint.DrawButton(e.Graphics, thumbBounds, ButtonPaintState(thumbState));
                    }
                }
                finally { e.Graphics.Restore(thumbClip); }

                PaintPortableArrow(e.Graphics, Part(0, arrow), vertical ? ScrollButton.Up : ScrollButton.Left,
                    PortableScrollBarVisualState(PortableScrollBarPart.Decrement, geometry, enabled));
                PaintPortableArrow(e.Graphics, Part(length - arrow, arrow), vertical ? ScrollButton.Down : ScrollButton.Right,
                    PortableScrollBarVisualState(PortableScrollBarPart.Increment, geometry, enabled));
            }
            finally { e.Graphics.Restore(saved); }

            Rectangle Part(int offset, int extent) => vertical
                ? new(client.X, client.Y + offset, breadth, extent)
                : new(client.X + offset, client.Y, extent, breadth);

            void DrawTrackState(PortableScrollBarPart part, Rectangle bounds, bool upper)
            {
                bounds.Intersect(trackBounds);
                ScrollBarState trackState = PortableScrollBarVisualState(part, geometry, enabled);
                if (bounds.Width <= 0 || bounds.Height <= 0 || trackState is ScrollBarState.Normal or ScrollBarState.Disabled)
                    return;
                if (themed)
                {
                    if (vertical)
                    {
                        if (upper) ScrollBarRenderer.DrawUpperVerticalTrack(e.Graphics, bounds, trackState);
                        else ScrollBarRenderer.DrawLowerVerticalTrack(e.Graphics, bounds, trackState);
                    }
                    else
                    {
                        if (upper) ScrollBarRenderer.DrawLeftHorizontalTrack(e.Graphics, bounds, trackState);
                        else ScrollBarRenderer.DrawRightHorizontalTrack(e.Graphics, bounds, trackState);
                    }
                }
                else if (trackState == ScrollBarState.Pressed)
                {
                    using SolidBrush pressed = new(SystemColors.ControlDark);
                    e.Graphics.FillRectangle(pressed, bounds);
                }
            }
        }

        base.OnPaint(e);
    }

    /// <summary>Draws an arrow of a scroll bar, also of one inside a list or a text box.</summary>
    internal static void PaintPortableArrow(Graphics graphics, Rectangle bounds, ScrollButton direction, ScrollBarState state)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        if (!ScrollBarRenderer.IsSupported)
        {
            ControlPaint.DrawScrollButton(graphics, bounds, direction, ButtonPaintState(state));
            return;
        }

        ScrollBarArrowButtonState normal = direction switch
        {
            ScrollButton.Up => ScrollBarArrowButtonState.UpNormal,
            ScrollButton.Down => ScrollBarArrowButtonState.DownNormal,
            ScrollButton.Left => ScrollBarArrowButtonState.LeftNormal,
            _ => ScrollBarArrowButtonState.RightNormal,
        };
        ScrollBarRenderer.DrawArrowButton(graphics, bounds, (ScrollBarArrowButtonState)((int)normal + (int)state - 1));
        // The theme part of an idle arrow is only its background in Windows 11; the bar shows the arrow all the same.
        if (state == ScrollBarState.Normal)
            DrawIdleArrow(graphics, bounds, direction);
    }

    private static void DrawIdleArrow(Graphics graphics, Rectangle bounds, ScrollButton direction)
    {
        int radius = Math.Min(3, (Math.Min(bounds.Width, bounds.Height) - 1) / 2);
        if (radius < 2)
            return;
        int x = bounds.X + (bounds.Width / 2), y = bounds.Y + (bounds.Height / 2);
        Point[] triangle = direction switch
        {
            ScrollButton.Up => [new(x, y - radius), new(x + radius, y + radius), new(x - radius, y + radius)],
            ScrollButton.Down => [new(x, y + radius), new(x - radius, y - radius), new(x + radius, y - radius)],
            ScrollButton.Left => [new(x - radius, y), new(x + radius, y - radius), new(x + radius, y + radius)],
            _ => [new(x + radius, y), new(x - radius, y + radius), new(x - radius, y - radius)],
        };
        graphics.FillPolygon(SystemBrushes.ControlText, triangle);
    }

    private static ButtonState ButtonPaintState(ScrollBarState state) => state switch
    {
        ScrollBarState.Disabled => ButtonState.Inactive,
        ScrollBarState.Pressed => ButtonState.Pushed,
        _ => ButtonState.Normal,
    };

    // Input and paint consume the same original source metrics, including tiny
    // tracks. Input never turns the native metadata outside the track into a hit.
    private PortableScrollBarGeometry ReadPortableScrollBarGeometry()
    {
        bool vertical = _scrollOrientation == ScrollOrientation.VerticalScroll;
        Rectangle client = ClientRectangle;
        int length = vertical ? client.Height : client.Width;
        int arrowMetric = vertical ? SystemInformation.VerticalScrollBarArrowHeightForDpi(DeviceDpi)
            : SystemInformation.GetHorizontalScrollBarArrowWidthForDpi(DeviceDpi);
        int thumbMetric = ScaleHelper.ScaleToDpi(vertical ? SystemInformation.VerticalScrollBarThumbHeight
            : SystemInformation.HorizontalScrollBarThumbWidth, DeviceDpi);
        int arrow = Math.Min(length / 2, arrowMetric);
        int track = length - (2 * arrow);
        int page = LargeChange;
        if (page < 0 || arrow < 0 || thumbMetric <= 0)
            throw new PlatformNotSupportedException("The source ScrollBar paint metrics exceed their valid numeric range.");

        long range = (long)_maximum - _minimum + 1;
        long last = (long)_maximum - Math.Max(0, page - 1);
        long position = !vertical && RightToLeft == RightToLeft.Yes
            ? (long)_minimum + _maximum - page + 1 - _value : _value;
        position = Math.Clamp(position, _minimum, last);
        int thumb = page == 0 ? thumbMetric
            : Math.Max(thumbMetric, RoundedScrollProduct(track, page, range));
        int start = arrow + RoundedScrollProduct(track - thumb, position - _minimum, last - _minimum);
        return new(vertical, client, arrow, track, thumb, start, _minimum, last);
    }

    private readonly record struct PortableScrollBarGeometry(bool Vertical, Rectangle Client,
        int Arrow, int Track, int Thumb, int Start, int Minimum, long Last)
    {
        internal Rectangle Part(int offset, int extent) => Vertical
            ? new(Client.X, Client.Y + offset, Client.Width, extent)
            : new(Client.X + offset, Client.Y, extent, Client.Height);
        internal int Axis(Point point) => Vertical ? point.Y - Client.Y : point.X - Client.X;
        internal int Length => Vertical ? Client.Height : Client.Width;
        internal PortableScrollBarPart Hit(Point point)
        {
            if (!Client.Contains(point)) return PortableScrollBarPart.None;
            int axis = Axis(point);
            if (axis < Arrow) return PortableScrollBarPart.Decrement;
            if (axis >= Length - Arrow) return PortableScrollBarPart.Increment;
            if (axis < Start) return PortableScrollBarPart.PageDecrement;
            if (axis >= Start + Thumb) return PortableScrollBarPart.PageIncrement;
            return PortableScrollBarPart.Thumb;
        }
    }

    // Integer MulDiv-style nearest rounding, including signed short-track
    // displacement and the native zero-span result. Source values stay intact.
    private static int RoundedScrollProduct(long first, long second, long divisor)
    {
        if (divisor == 0)
            return -1;
        long product = checked(first * second);
        long rounded = (Math.Abs(product) + divisor / 2) / divisor;
        return checked((int)(product < 0 ? -rounded : rounded));
    }
}
#endif
