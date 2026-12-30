// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

/// <summary>A control that scrolls its text by fractions of a pixel.</summary>
internal interface IPortableScrollView
{
    /// <summary>The position, which is null while there is no text to scroll. The control limits what is set.</summary>
    PointF? PortableScrollPosition { get; set; }
}

/// <summary>What a trackpad gesture scrolls in a <see cref="TextBox"/> or a <see cref="RichTextBox"/>.</summary>
internal sealed class PortableViewScrollFrame(Control owner, PointF position, SizeF range, float lineHeight) : Control.PortableScrollFrame
{
    private readonly WeakReference<Control> _owner = new(owner);

    internal PointF Position { get; } = position;

    internal override bool Matches(Control.PortableScrollFrame previous)
        => previous is PortableViewScrollFrame frame && Position == frame.Position
            && frame._owner.TryGetTarget(out Control? other) && _owner.TryGetTarget(out Control? owner)
            && ReferenceEquals(owner, other);

    internal override Control.PortableScrollPlan Plan(in LibreNativeScrollMetadata scroll, double x, double y)
    {
        // The position is fractional, so no part of a movement has to be carried over.
        double unit = scroll.Unit == LibreNativeScrollUnit.Points ? scroll.PointScale : lineHeight;
        double left = Position.X - scroll.X * unit, top = Position.Y - scroll.Y * unit;
        if (!double.IsFinite(left) || !double.IsFinite(top))
        {
            throw new ArgumentException("The scroll distance is out of range.", nameof(scroll));
        }

        PointF next = new((float)Math.Clamp(left, 0, range.Width), (float)Math.Clamp(top, 0, range.Height));
        _ = _owner.TryGetTarget(out Control? owner);
        return new ViewPlan(Position, new PortableViewScrollFrame(owner!, next, range, lineHeight));
    }

    private sealed class ViewPlan(PointF before, PortableViewScrollFrame frame) : Control.PortableScrollPlan(frame, 0, 0)
    {
        internal override bool Apply(Control consumer, in Control.PortablePointerDispatchContext dispatch)
        {
            IPortableScrollView view = (IPortableScrollView)consumer;
            if (!dispatch.IsCurrent || view.PortableScrollPosition != before)
            {
                return false;
            }

            view.PortableScrollPosition = frame.Position;
            return dispatch.IsCurrent;
        }
    }
}
#endif
