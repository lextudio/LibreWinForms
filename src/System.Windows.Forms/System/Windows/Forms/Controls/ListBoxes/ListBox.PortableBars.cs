// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class ListBox
{
    private enum PortableBar { None, Vertical, Horizontal }

    // The bar that was pressed, whether its thumb is dragged, and where the pointer holds the thumb.
    private PortableBar _portablePressedBar;
    private bool _portableThumbDragged;
    private float _portableThumbOffset;

    // Moving the pressed pointer extends the selection.
    private bool _portableDragSelects;

    private (float Start, float Length) GetPortableThumb(PortableBar bar, in PortableListLayout layout)
    {
        int top = GetPortableTopIndex(layout);
        return bar == PortableBar.Vertical
            ? RichTextBox.GetPortableThumb(layout.VerticalBar.Height, Items.Count - layout.MaximumTop, layout.MaximumTop, top)
            : _multiColumn
                ? RichTextBox.GetPortableThumb(layout.HorizontalBar.Width, layout.VisibleColumns, layout.MaximumColumn, top / layout.RowsPerColumn)
                : RichTextBox.GetPortableThumb(layout.HorizontalBar.Width, layout.Viewport.Width, layout.MaximumHorizontal, GetPortableLeft(layout));
    }

    private void PaintPortableScrollBars(Graphics graphics, in PortableListLayout layout)
    {
        Rectangle vertical = layout.VerticalBar, horizontal = layout.HorizontalBar;
        if (vertical.Width > 0)
        {
            graphics.FillRectangle(SystemBrushes.ScrollBar, vertical);
            (float start, float length) = GetPortableThumb(PortableBar.Vertical, layout);
            graphics.FillRectangle(SystemBrushes.ControlDark, vertical.X + 2, vertical.Y + start, Math.Max(1, vertical.Width - 4), length);
        }

        if (horizontal.Height > 0)
        {
            graphics.FillRectangle(SystemBrushes.ScrollBar, horizontal);
            (float start, float length) = GetPortableThumb(PortableBar.Horizontal, layout);
            graphics.FillRectangle(SystemBrushes.ControlDark, horizontal.X + start, horizontal.Y + 2, length, Math.Max(1, horizontal.Height - 4));
        }

        if (vertical.Width > 0 && horizontal.Height > 0)
        {
            graphics.FillRectangle(SystemBrushes.Control, vertical.X, horizontal.Y, vertical.Width, horizontal.Height);
        }
    }

    /// <summary>Moves a bar to a position in its own range.</summary>
    private void ScrollPortableBar(PortableBar bar, double position, in PortableListLayout layout)
    {
        int value = (int)Math.Clamp(Math.Round(position), 0, int.MaxValue / 2);
        if (bar == PortableBar.Vertical)
        {
            SetPortableTopIndex(value);
        }
        else if (_multiColumn)
        {
            SetPortableTopIndex(Math.Min(value, layout.MaximumColumn) * layout.RowsPerColumn);
        }
        else
        {
            SetPortableLeft(value);
        }
    }

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        EndPortablePointer();
        PortableListLayout layout = GetPortableListLayout();
        PortableBar bar = layout.VerticalBar.Contains(e.Location) ? PortableBar.Vertical
            : layout.HorizontalBar.Contains(e.Location) ? PortableBar.Horizontal : PortableBar.None;
        if (bar == PortableBar.None)
        {
            return true;
        }

        // On Windows the bars are outside the client area: a press on them is not a click on the list.
        _portablePressedBar = bar;
        SetState(States.ValidationCancelled, true);
        (float start, float length) = GetPortableThumb(bar, layout);
        if (e.Button != MouseButtons.Left || length == 0)
        {
            return context.IsCurrent;
        }

        float position = bar == PortableBar.Vertical ? e.Y - layout.VerticalBar.Y : e.X - layout.HorizontalBar.X;
        if (position >= start && position < start + length)
        {
            _portableThumbDragged = true;
            _portableThumbOffset = position - start;
            return context.IsCurrent;
        }

        // Beside the thumb the list moves by one page.
        int direction = position < start ? -1 : 1;
        int top = GetPortableTopIndex(layout);
        ScrollPortableBar(bar, bar == PortableBar.Vertical ? top + direction * Math.Max(1, Items.Count - layout.MaximumTop)
            : _multiColumn ? top / layout.RowsPerColumn + direction * layout.VisibleColumns
            : GetPortableLeft(layout) + direction * layout.Viewport.Width, layout);
        return context.IsCurrent;
    }

    internal override bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if ((e.Button & MouseButtons.Left) == 0)
        {
            EndPortablePointer();
            return true;
        }

        PortableListLayout layout = GetPortableListLayout();
        if (_portablePressedBar is var bar && bar != PortableBar.None)
        {
            Rectangle bounds = bar == PortableBar.Vertical ? layout.VerticalBar : layout.HorizontalBar;
            float length = GetPortableThumb(bar, layout).Length;
            float room = (bar == PortableBar.Vertical ? bounds.Height : bounds.Width) - length;
            if (_portableThumbDragged && length > 0 && room > 0)
            {
                float start = (bar == PortableBar.Vertical ? e.Y - bounds.Y : e.X - bounds.X) - _portableThumbOffset;
                int range = bar == PortableBar.Vertical ? layout.MaximumTop : _multiColumn ? layout.MaximumColumn : layout.MaximumHorizontal;
                ScrollPortableBar(bar, start / room * range, layout);
            }

            return false;
        }

        if (_portableDragSelects && _selectionMode == SelectionMode.MultiExtended && Items.Count > 0)
        {
            // Outside the rows the selection goes one row on, which scrolls the list.
            Rectangle viewport = layout.Viewport;
            int index = IndexFromPoint(Math.Clamp(e.X, viewport.Left, Math.Max(viewport.Left, viewport.Right - 1)),
                Math.Clamp(e.Y, viewport.Top, Math.Max(viewport.Top, viewport.Bottom - 1)));
            int top = GetPortableTopIndex(layout);
            if (index == NoMatches)
                index = Items.Count - 1;
            else if (!_multiColumn && e.Y < viewport.Top)
                index = Math.Max(0, top - 1);
            else if (!_multiColumn && e.Y >= viewport.Bottom)
                index = Math.Min(Items.Count - 1, index + 1);
            if (index != _portableCaret)
                SelectPortableByUser(index, toggle: (ModifierKeys & Keys.Control) != 0, extend: true);
        }

        return context.IsCurrent;
    }

    internal override void InvokePortableMouseDown(MouseEventArgs e)
    {
        if (_portablePressedBar == PortableBar.None)
        {
            base.InvokePortableMouseDown(e);
        }
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        bool onBar = _portablePressedBar != PortableBar.None;
        // Public callbacks may start another press.
        EndPortablePointer();
        if (!onBar)
        {
            base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
        }
    }

    private void EndPortablePointer()
    {
        _portablePressedBar = PortableBar.None;
        _portableThumbDragged = false;
        _portableDragSelects = false;
    }
}
#endif
