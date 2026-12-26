// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

public partial class ListBox
{
    // This identity has no reference back to the list, its collection or items.
    private sealed class PortableListScrollIdentity { }
    private PortableListScrollIdentity? _portableListScrollIdentity;

    private void InvalidatePortableListScrollFrame() => _portableListScrollIdentity = null;

    internal override PortableScrollFrame? CapturePortableScrollFrame(in LibreNativeScrollMetadata scroll,
        in PortablePointerDispatchContext dispatch)
    {
        if (!dispatch.IsCurrent)
            return null;

        // The rows are aligned to the top and scroll vertically, or by columns. Only the horizontal scroll bar
        // moves them by pixels. Reject the entire vector before consuming either axis or any fraction.
        PortableListLayout layout = GetPortableListLayout();
        if (scroll.X != 0 && layout.MaximumHorizontal == 0)
            return null;

        Rectangle viewport = layout.Viewport;
        int rowHeight = PortableRowHeight;
        if (viewport.Width <= 0 || viewport.Height <= 0 || rowHeight <= 0)
            return null;

        ItemArray items = Items.InnerArray;
        return new PortableListScrollFrame(_portableListScrollIdentity ??= new(), new(items), items.Version,
            items.Count, viewport, rowHeight, DeviceDpi, GetPortableTopIndex(layout), layout.MaximumTop,
            Math.Max(1, layout.RowsPerColumn), GetPortableLeft(layout), layout.MaximumHorizontal);
    }

    private bool IsCurrentPortableListScrollFrame(PortableListScrollFrame frame)
        => ReferenceEquals(_portableListScrollIdentity, frame.Identity)
            && frame.Items.TryGetTarget(out ItemArray? items) && ReferenceEquals(_itemsCollection?.InnerArray, items)
            && items.Version == frame.Version && items.Count == frame.Count
            && GetPortableListLayout() is var layout && layout.Viewport == frame.Viewport && PortableRowHeight == frame.RowHeight
            && DeviceDpi == frame.Dpi && GetPortableTopIndex(layout) == frame.Top && GetPortableLeft(layout) == frame.Left;

    private sealed class PortableListScrollFrame(PortableListScrollIdentity identity, WeakReference<ItemArray> items,
        int version, int count, Rectangle viewport, int rowHeight, int dpi, int top, int maximum,
        int rowsPerStep, int left, int maximumLeft) : PortableScrollFrame
    {
        internal PortableListScrollIdentity Identity { get; } = identity;
        internal WeakReference<ItemArray> Items { get; } = items;
        internal int Version { get; } = version;
        internal int Count { get; } = count;
        internal Rectangle Viewport { get; } = viewport;
        internal int RowHeight { get; } = rowHeight;
        internal int Dpi { get; } = dpi;
        internal int Top { get; } = top;
        internal int Left { get; } = left;

        internal override bool Matches(PortableScrollFrame previous)
            => previous is PortableListScrollFrame frame && ReferenceEquals(Identity, frame.Identity)
                && Items.TryGetTarget(out ItemArray? current) && frame.Items.TryGetTarget(out ItemArray? old)
                && ReferenceEquals(current, old) && Version == frame.Version && Count == frame.Count
                && Viewport == frame.Viewport && RowHeight == frame.RowHeight && Dpi == frame.Dpi && Top == frame.Top
                && Left == frame.Left;

        internal override PortableScrollPlan Plan(in LibreNativeScrollMetadata scroll, double x, double y)
        {
            bool points = scroll.Unit == LibreNativeScrollUnit.Points;
            double delta = points ? scroll.Y * scroll.PointScale : scroll.Y;
            if (!double.IsFinite(delta))
                throw new ArgumentException("Native list scroll exceeds its source metric range.", nameof(scroll));
            if (delta != 0 && Math.Sign(delta) != Math.Sign(y))
                y = 0;
            double total = delta + y;
            if (!double.IsFinite(total))
                throw new ArgumentException("Native list scroll exceeds its source accumulation range.", nameof(scroll));

            // Point carry stays in source pixels; line carry stays in rows.
            // Only a complete actual source row changes TopIndex. Painting and
            // hit testing remain on their original integer row boundaries.
            int step = points ? RowHeight : 1;
            double rows = Math.Truncate(total / step);
            int next = (int)Math.Clamp(Top - rows * rowsPerStep, 0, maximum);
            double tail = (next == 0 && total > 0) || (next == maximum && total < 0)
                ? 0 : total - rows * step;
            // A line is as wide as with the arrow keys.
            (int offset, double horizontalTail) = AccumulatePortableScroll(-Left, -maximumLeft,
                points ? scroll.X * scroll.PointScale : scroll.X * Math.Max(1, RowHeight / 2), x);
            PortableListScrollFrame expected = new(next == Top && -offset == Left ? Identity : new(), Items, Version, Count,
                Viewport, RowHeight, Dpi, next, maximum, rowsPerStep, -offset, maximumLeft);
            return new PortableListScrollPlan(this, expected, horizontalTail, tail);
        }
    }

    private sealed class PortableListScrollPlan(PortableListScrollFrame before, PortableListScrollFrame expected,
        double horizontalTail, double tail) : PortableScrollPlan(expected, horizontalTail, tail)
    {
        internal override bool Apply(Control consumer, in PortablePointerDispatchContext dispatch)
        {
            ListBox owner = (ListBox)consumer;
            if (!dispatch.IsCurrent || !owner.IsCurrentPortableListScrollFrame(before))
                return false;
            owner.SetPortableTopIndex(expected.Top, expected.Identity);
            if (!dispatch.IsCurrent)
                return false;
            if (expected.Left != before.Left)
                owner.SetPortableLeft(expected.Left, expected.Identity);
            return dispatch.IsCurrent && owner.IsCurrentPortableListScrollFrame(expected);
        }
    }
}
#endif
