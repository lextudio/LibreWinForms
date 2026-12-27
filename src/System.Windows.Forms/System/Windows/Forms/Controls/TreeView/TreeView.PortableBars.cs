// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class TreeView
{
    private int _portableHorizontalScrollOffset;

    // How wide the open nodes are, as they were painted last.
    private int _portableContentWidth;

    /// <summary>Where the nodes and the bars are, and how far the bars go.</summary>
    private readonly record struct PortableTreeBars(
        Rectangle Viewport, Rectangle Vertical, Rectangle Horizontal, int MaximumVertical, int MaximumHorizontal);

    private PortableTreeBars GetPortableBars()
    {
        Rectangle area = ClientRectangle;
        area.Inflate(-PortableBorderInset, -PortableBorderInset);
        area = new Rectangle(area.Location, new Size(Math.Max(0, area.Width), Math.Max(0, area.Height)));
        int height = CountPortableOpenNodes(Nodes) * GetPortableRowHeight();
        if (!Scrollable)
        {
            return new(area, default, default, Math.Max(0, height - area.Height), 0);
        }

        int barWidth = SystemInformation.VerticalScrollBarWidth, barHeight = SystemInformation.HorizontalScrollBarHeight;
        bool vertical = height > area.Height;
        bool horizontal = _portableContentWidth > area.Width - (vertical ? barWidth : 0) && area.Height > barHeight * 2;
        vertical |= horizontal && height > area.Height - barHeight;
        Rectangle viewport = new(area.X, area.Y, Math.Max(0, area.Width - (vertical ? barWidth : 0)), area.Height - (horizontal ? barHeight : 0));
        return new(
            viewport,
            vertical ? new Rectangle(viewport.Right, area.Y, barWidth, viewport.Height) : default,
            horizontal ? new Rectangle(area.X, viewport.Bottom, viewport.Width, barHeight) : default,
            Math.Max(0, height - viewport.Height),
            horizontal ? Math.Max(0, _portableContentWidth - viewport.Width) : 0);
    }

    private static int CountPortableOpenNodes(TreeNodeCollection nodes)
    {
        int count = nodes.Count;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].IsExpanded)
            {
                count += CountPortableOpenNodes(nodes[i].Nodes);
            }
        }

        return count;
    }

    private (float Start, float Length) GetPortableThumb(PortableBar bar, in PortableTreeBars bars)
        => bar == PortableBar.Vertical
            ? PortableInnerScrollBar.GetThumb(bars.Vertical, vertical: true, bars.Viewport.Height, bars.MaximumVertical, _portableVerticalScrollOffset)
            : PortableInnerScrollBar.GetThumb(bars.Horizontal, vertical: false, bars.Viewport.Width, bars.MaximumHorizontal, _portableHorizontalScrollOffset);

    private void SetPortableHorizontalScrollOffset(int value)
    {
        int next = Math.Clamp(value, 0, GetPortableBars().MaximumHorizontal);
        if (_portableHorizontalScrollOffset != next)
        {
            _portableHorizontalScrollOffset = next;
            Invalidate();
        }
    }

    private void PaintPortableBars(Graphics graphics, in PortableTreeBars bars)
    {
        // Texts go on under the bars and the border.
        using (SolidBrush back = new(BackColor))
        {
            graphics.FillRectangle(back, bars.Viewport.Right, 0, Math.Max(0, ClientSize.Width - bars.Viewport.Right), ClientSize.Height);
        }

        if (bars.Vertical.Width > 0)
        {
            PortableInnerScrollBar.Paint(graphics, bars.Vertical, vertical: true, GetPortableThumb(PortableBar.Vertical, bars), Enabled);
        }

        if (bars.Horizontal.Height > 0)
        {
            PortableInnerScrollBar.Paint(graphics, bars.Horizontal, vertical: false, GetPortableThumb(PortableBar.Horizontal, bars), Enabled);
        }

        if (bars.Vertical.Width > 0 && bars.Horizontal.Height > 0)
        {
            graphics.FillRectangle(SystemBrushes.Control, bars.Vertical.X, bars.Horizontal.Y, bars.Vertical.Width, bars.Horizontal.Height);
        }
    }
}
#endif
