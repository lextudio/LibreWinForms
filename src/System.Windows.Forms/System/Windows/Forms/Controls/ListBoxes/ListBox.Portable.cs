// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;

namespace System.Windows.Forms;

public partial class ListBox
{
    // The heights that MeasureItem gave, by item entry, so that they stay with an item that is moved or sorted.
    private ConditionalWeakTable<object, StrongBox<int>>? _portableHeights;

    // The start of each row and the end of the last one, when the rows have their own heights.
    private int[]? _portableOffsets;
    private bool _portableMeasuring;

    // The distance that the rows are scrolled horizontally from the side where they start.
    private int _portableHorizontalPosition;

    // The row with the focus rectangle and the row where a selection of a range starts, with a multiple selection.
    private int _portableCaret;
    private int _portableAnchor;
    private int _portableWheelRemainder;

    /// <summary>Where the rows and the scroll bars are. A bar that is not shown is empty.</summary>
    private readonly record struct PortableListLayout(Rectangle Viewport, Rectangle VerticalBar, Rectangle HorizontalBar,
        int MaximumTop, int RowsPerColumn, int VisibleColumns, int MaximumColumn, int Extent)
    {
        internal int MaximumHorizontal => Math.Max(0, Extent - Viewport.Width);
    }

    private protected virtual int PortableRowHeight => Math.Max(1, _drawMode == DrawMode.Normal ? FontHeight : ItemHeight);

    private int PortableColumnWidth => _columnWidth > 0 ? _columnWidth : LogicalToDeviceUnits(120);

    private bool IsPortableMultipleSelection => _selectionMode is SelectionMode.MultiSimple or SelectionMode.MultiExtended;

    // ---- Rows with their own heights

    private void InvalidatePortableRows()
    {
        InvalidatePortableListScrollFrame();
        _portableOffsets = null;
    }

    private void ResetPortableHeights()
    {
        _portableHeights = null;
        InvalidatePortableRows();
    }

    /// <summary>Gets the starts of the rows, or null when all have the same height.</summary>
    private int[]? GetPortableOffsets()
    {
        if (_drawMode != DrawMode.OwnerDrawVariable || !IsHandleCreated || _portableMeasuring || _itemsCollection is not { } items)
        {
            return null;
        }

        if (_portableOffsets is { } current && current.Length == items.Count + 1)
        {
            return current;
        }

        _portableHeights ??= [];
        ConditionalWeakTable<object, StrongBox<int>> heights = _portableHeights;
        ItemArray array = items.InnerArray;
        int[] offsets = new int[array.Count + 1];
        Graphics? graphics = null;
        // The handler can ask for item heights and rectangles itself.
        _portableMeasuring = true;
        try
        {
            for (int index = 0; index + 1 < offsets.Length; index++)
            {
                object entry = array.GetEntryObject(index);
                if (!heights.TryGetValue(entry, out StrongBox<int>? height))
                {
                    graphics ??= CreateGraphicsInternal();
                    MeasureItemEventArgs e = new(graphics, index, ItemHeight);
                    OnMeasureItem(e);
                    height = new(Math.Clamp(e.ItemHeight, 1, 255));
                    heights.AddOrUpdate(entry, height);
                    if (array.Count + 1 != offsets.Length)
                    {
                        // The handler changed the items; they are measured again at the next use.
                        return null;
                    }
                }

                offsets[index + 1] = offsets[index] + height.Value;
            }
        }
        finally
        {
            _portableMeasuring = false;
            graphics?.Dispose();
        }

        return _portableOffsets = offsets;
    }

    private int GetPortableItemHeight(int index)
        => GetPortableOffsets() is { } offsets && index + 1 < offsets.Length ? offsets[index + 1] - offsets[index] : PortableRowHeight;

    /// <summary>The first top row with which <paramref name="index"/> is wholly visible as the last row.</summary>
    private int GetPortableTopShowingLast(int index, int height)
    {
        if (index < 0)
        {
            return 0;
        }

        if (GetPortableOffsets() is not { } offsets || index + 1 >= offsets.Length)
        {
            return Math.Max(0, index - Math.Max(1, height / PortableRowHeight) + 1);
        }

        int top = index;
        while (top > 0 && offsets[index + 1] - offsets[top - 1] <= height)
        {
            top--;
        }

        return top;
    }

    // ---- Layout

    // Portable children have no OS non-client surface. The border and the scroll bars are inside the client
    // bounds, and drawing, point lookup, page movement and scrolling all use the area that remains.
    private PortableListLayout GetPortableListLayout()
    {
        Rectangle bounds = ClientRectangle;
        int inset = _borderStyle switch
        {
            BorderStyle.FixedSingle => 1,
            BorderStyle.Fixed3D => 2,
            _ => 0
        };
        Rectangle inner = new(inset, inset, Math.Max(0, bounds.Width - 2 * inset), Math.Max(0, bounds.Height - 2 * inset));
        int count = _itemsCollection?.Count ?? 0;
        int barWidth = Math.Min(inner.Width, SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi));
        int barHeight = Math.Min(inner.Height, SystemInformation.GetHorizontalScrollBarHeightForDpi(DeviceDpi));
        if (_multiColumn)
        {
            bool bar = _scrollAlwaysVisible;
            while (true)
            {
                Rectangle area = inner with { Height = inner.Height - (bar ? barHeight : 0) };
                int rows = Math.Max(1, area.Height / PortableRowHeight);
                int columns = (count + rows - 1) / rows;
                int visible = Math.Max(1, area.Width / PortableColumnWidth);
                int maximum = Math.Max(0, columns - visible);
                if (maximum > 0 && !bar)
                {
                    bar = true;
                    continue;
                }

                return new(area, default, bar ? new(inner.X, area.Bottom, inner.Width, barHeight) : default,
                    maximum * rows, rows, visible, maximum, 0);
            }
        }

        int extent = _horizontalScrollbar ? Math.Max(0, MaxItemWidth) : 0;
        bool vertical = _scrollAlwaysVisible, horizontal = _horizontalScrollbar && _scrollAlwaysVisible;
        while (true)
        {
            Rectangle area = new(inner.X + (vertical && RightToLeft == RightToLeft.Yes ? barWidth : 0), inner.Y,
                inner.Width - (vertical ? barWidth : 0), inner.Height - (horizontal ? barHeight : 0));
            int maximum = GetPortableTopShowingLast(count - 1, area.Height);
            bool needsVertical = maximum > 0 && !vertical, needsHorizontal = extent > area.Width && !horizontal;
            if (needsVertical || needsHorizontal)
            {
                vertical |= needsVertical;
                horizontal |= needsHorizontal;
                continue;
            }

            return new(area,
                vertical ? new(area.X == inner.X ? area.Right : inner.X, inner.Y, barWidth, area.Height) : default,
                horizontal ? new(area.X, area.Bottom, area.Width, barHeight) : default,
                maximum, 0, 1, 0, extent);
        }
    }

    private int GetPortableTopIndex() => GetPortableTopIndex(GetPortableListLayout());

    private int GetPortableTopIndex(in PortableListLayout layout)
    {
        int top = Math.Clamp(_topIndex, 0, layout.MaximumTop);
        return _multiColumn ? top - top % layout.RowsPerColumn : top;
    }

    private void SetPortableTopIndex(int index, PortableListScrollIdentity? scrollIdentity = null)
    {
        PortableListLayout layout = GetPortableListLayout();
        int top = Math.Clamp(index, 0, layout.MaximumTop);
        if (_multiColumn)
        {
            top -= top % layout.RowsPerColumn;
        }

        if (_topIndex != top)
        {
            // Publish the native plan's expected generation before invalidation
            // callbacks. Ordinary source writes retire any previous scroll carry.
            _portableListScrollIdentity = scrollIdentity;
            _topIndex = top;
            Invalidate();
        }
    }

    /// <summary>The distance of the rows' left edge from the left of the area where they are shown.</summary>
    private int GetPortableLeft(in PortableListLayout layout)
    {
        int position = Math.Clamp(_portableHorizontalPosition, 0, layout.MaximumHorizontal);
        return RightToLeft == RightToLeft.Yes ? layout.MaximumHorizontal - position : position;
    }

    private void SetPortableLeft(int left, PortableListScrollIdentity? scrollIdentity = null)
    {
        int maximum = GetPortableListLayout().MaximumHorizontal;
        left = Math.Clamp(left, 0, maximum);
        int position = RightToLeft == RightToLeft.Yes ? maximum - left : left;
        if (_portableHorizontalPosition != position)
        {
            _portableListScrollIdentity = scrollIdentity;
            _portableHorizontalPosition = position;
            Invalidate();
        }
    }

    private Rectangle GetPortableRowRectangle(int index) => GetPortableRowRectangle(index, GetPortableListLayout());

    private Rectangle GetPortableRowRectangle(int index, in PortableListLayout layout)
    {
        Rectangle viewport = layout.Viewport;
        int top = GetPortableTopIndex(layout);
        int height = PortableRowHeight;
        if (_multiColumn)
        {
            int rows = layout.RowsPerColumn;
            return new(checked(viewport.X + (index / rows - top / rows) * PortableColumnWidth), viewport.Y + index % rows * height,
                PortableColumnWidth, height);
        }

        int left = GetPortableLeft(layout);
        Rectangle row = new(viewport.X - left, viewport.Y, viewport.Width + left, height);
        if (GetPortableOffsets() is { } offsets && index + 1 < offsets.Length)
        {
            row.Y += offsets[index] - offsets[top];
            row.Height = offsets[index + 1] - offsets[index];
        }
        else
        {
            row.Y = checked(row.Y + (index - top) * height);
        }

        return row;
    }

    private int GetPortableIndexFromPoint(int x, int y)
    {
        PortableListLayout layout = GetPortableListLayout();
        if (!layout.Viewport.Contains(x, y))
        {
            return NoMatches;
        }

        int count = Items.Count;
        int index = GetPortableTopIndex(layout);
        x -= layout.Viewport.X;
        y -= layout.Viewport.Y;
        if (_multiColumn)
        {
            int row = y / PortableRowHeight;
            index = row < layout.RowsPerColumn ? index + x / PortableColumnWidth * layout.RowsPerColumn + row : count;
        }
        else if (GetPortableOffsets() is { } offsets)
        {
            y += index < count ? offsets[index] : 0;
            while (index < count && offsets[index + 1] <= y)
            {
                index++;
            }
        }
        else
        {
            index += y / PortableRowHeight;
        }

        return index < count ? index : NoMatches;
    }

    internal void EnsurePortableRowVisible(int index)
    {
        if (index < 0)
        {
            return;
        }

        PortableListLayout layout = GetPortableListLayout();
        int top = GetPortableTopIndex(layout);
        if (_multiColumn)
        {
            int rows = layout.RowsPerColumn;
            int column = Math.Clamp(top / rows, Math.Max(0, index / rows - layout.VisibleColumns + 1), index / rows);
            SetPortableTopIndex(column * rows);
        }
        else
        {
            SetPortableTopIndex(Math.Clamp(top, GetPortableTopShowingLast(index, layout.Viewport.Height), index));
        }
    }

    // ---- Painting

    /// <summary>Draws a row that is not only text.</summary>
    /// <returns><see langword="false"/> to draw the text of the row.</returns>
    private protected virtual bool TryPaintPortableRow(Graphics graphics, Rectangle row, int index, bool selected)
    {
        if (_drawMode == DrawMode.Normal)
        {
            return false;
        }

        PaintPortableRowByOwner(graphics, row, index, selected);
        return true;
    }

    /// <summary>On Windows the list box asks its owner to draw each row, with these states.</summary>
    private protected void PaintPortableRowByOwner(Graphics graphics, Rectangle row, int index, bool selected)
    {
        DrawItemState state = DrawItemState.None;
        if (selected)
            state |= DrawItemState.Selected;
        if (!Enabled)
            state |= DrawItemState.Disabled;
        if (Focused && index == FocusedIndex)
            state |= DrawItemState.Focus;
        if (!ShowPortableNativeFocusCues)
            state |= DrawItemState.NoFocusRect;

        using (SolidBrush brush = new(BackColor))
            graphics.FillRectangle(brush, row);
        GraphicsState saved = graphics.Save();
        try
        {
            using DrawItemEventArgs e = new(graphics, Font, row, index, state, ForeColor, BackColor);
            OnDrawItem(e);
        }
        finally
        {
            graphics.Restore(saved);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PortableListLayout layout = GetPortableListLayout();
        Rectangle viewport = layout.Viewport;
        GraphicsState state = e.Graphics.Save();
        try
        {
            e.Graphics.SetClip(ClientRectangle, CombineMode.Intersect);
            e.Graphics.SetClip(e.ClipRectangle, CombineMode.Intersect);
            if (_borderStyle == BorderStyle.Fixed3D)
                ControlPaint.DrawBorder3D(e.Graphics, ClientRectangle, Border3DStyle.Sunken);
            else if (_borderStyle == BorderStyle.FixedSingle)
                ControlPaint.DrawBorder(e.Graphics, ClientRectangle, SystemColors.WindowFrame, ButtonBorderStyle.Solid);

            PaintPortableScrollBars(e.Graphics, layout);
            e.Graphics.SetClip(viewport, CombineMode.Intersect);
            TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            if (_useTabStops)
                flags |= TextFormatFlags.ExpandTabs;
            if (RightToLeft == RightToLeft.Yes)
                flags |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;

            ItemArray items = Items.InnerArray;
            int version = items.Version;
            for (int index = GetPortableTopIndex(layout); index < items.Count; index++)
            {
                Rectangle row = GetPortableRowRectangle(index, layout);
                if (_multiColumn ? row.Left >= viewport.Right : row.Top >= viewport.Bottom)
                    break;
                if (!row.IntersectsWith(e.ClipRectangle) || row.Width <= 0 || viewport.Height <= 0)
                    continue;

                // The whole width can be scrolled into view.
                if (_horizontalScrollbar && !_multiColumn)
                    row.Width = Math.Max(row.Width, layout.Extent);

                string? text = GetItemText(Items[index]);
                // Formatting can run user code and retire or replace the list.
                // Do not render old item indices into a changed collection.
                if (IsDisposed || Disposing || items.Version != version)
                    break;

                bool selected = SelectedItems.GetSelected(index);
                if (TryPaintPortableRow(e.Graphics, row, index, selected))
                {
                    if (IsDisposed || Disposing || items.Version != version)
                        break;
                    continue;
                }

                Color background = selected ? SystemColors.Highlight : BackColor;
                Color foreground = !Enabled ? SystemColors.GrayText : selected ? SystemColors.HighlightText : ForeColor;
                using (SolidBrush brush = new(background))
                    e.Graphics.FillRectangle(brush, row);
                if (_useTabStops && _useCustomTabOffsets && _customTabOffsets is { Count: > 0 }
                    && RightToLeft != RightToLeft.Yes && text?.Contains('\t') == true)
                    PaintPortableTabbedText(e.Graphics, text, row, foreground, flags & ~TextFormatFlags.ExpandTabs);
                else
                    TextRenderer.DrawText(e.Graphics, text, Font, row, foreground, flags);
                if (Focused && ShowPortableNativeFocusCues && (IsPortableMultipleSelection ? index == FocusedIndex : selected))
                    ControlPaint.DrawFocusRectangle(e.Graphics, row, foreground, background);
            }
        }
        finally
        {
            e.Graphics.Restore(state);
        }

        if (!IsDisposed && !Disposing)
            base.OnPaint(e);
    }

    private void PaintPortableTabbedText(Graphics graphics, string text, Rectangle row, Color color, TextFormatFlags flags)
    {
        // The offsets are quarters of the average width of a character, as in a dialog box.
        const string letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
        float unit = Measure(letters) / (letters.Length * 4f);
        float x = 0;
        string[] parts = text.Split('\t');
        for (int part = 0; part < parts.Length; part++)
        {
            int left = (int)Math.Round(x);
            TextRenderer.DrawText(graphics, parts[part], Font, row with { X = row.X + left, Width = Math.Max(0, row.Width - left) }, color, flags);
            x = GetNextStop(x + Measure(parts[part]));
        }

        int Measure(string value) => value.Length == 0 ? 0 : TextRenderer.MeasureText(graphics, value, Font, new Size(int.MaxValue, int.MaxValue), flags).Width;

        float GetNextStop(float position)
        {
            IntegerCollection stops = _customTabOffsets!;
            if (stops.Count > 1)
            {
                foreach (int stop in stops)
                {
                    if (stop * unit > position)
                    {
                        return stop * unit;
                    }
                }
            }

            // One offset is the distance between all stops, and the stops after the last offset are eight characters apart.
            float distance = Math.Max(1, (stops.Count == 1 && stops[0] > 0 ? stops[0] : 32) * unit);
            return (MathF.Floor(position / distance) + 1) * distance;
        }
    }

    // ---- Keyboard

    private protected override bool PortableWantsArrows => true;

    private PortableTypeSearch _portableTypeSearch;

    private bool SelectPortableTypedItem(char character)
    {
        // Space marks items.
        if (char.IsControl(character) || !Enabled || Items.Count == 0 || _selectionMode == SelectionMode.None
            || (character == ' ' && (IsPortableMultipleSelection || this is CheckedListBox)))
            return false;

        int current = _selectionMode == SelectionMode.One ? SelectedIndex : FocusedIndex;
        int index = _portableTypeSearch.Find(character, current, FindString);
        if (index < 0)
            return true;
        if (_selectionMode == SelectionMode.One)
            SelectedIndex = index;
        else if (_selectionMode == SelectionMode.MultiExtended)
            SelectPortableByUser(index, toggle: false, extend: false);
        else
            MovePortableCaret(index);
        return true;
    }

    internal override bool ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (message.MsgInternal == PInvokeCore.WM_CHAR)
            return SelectPortableTypedItem((char)(int)message.WParamInternal);

        Keys modifiers = ModifierKeys;
        if (message.MsgInternal != PInvokeCore.WM_KEYDOWN || !Enabled || Items.Count == 0
            || (modifiers != Keys.None && (_selectionMode != SelectionMode.MultiExtended || (modifiers & Keys.Alt) != 0)))
            return false;

        PortableListLayout layout = GetPortableListLayout();
        Keys key = (Keys)(int)message.WParamInternal;
        if (!_multiColumn && _horizontalScrollbar && key is Keys.Left or Keys.Right)
        {
            SetPortableLeft(GetPortableLeft(layout) + (key == Keys.Left ? -1 : 1) * Math.Max(1, FontHeight / 2));
            return true;
        }

        // With one column the native list takes Left as Up and Right as Down.
        if (!_multiColumn)
            key = key switch { Keys.Left => Keys.Up, Keys.Right => Keys.Down, _ => key };

        int current = _selectionMode == SelectionMode.One ? SelectedIndex : FocusedIndex;
        if (key == Keys.Space && IsPortableMultipleSelection)
        {
            SelectPortableByUser(current, toggle: _selectionMode == SelectionMode.MultiSimple || (modifiers & Keys.Control) != 0,
                extend: (modifiers & Keys.Shift) != 0);
            return true;
        }

        int page = Math.Max(1, layout.RowsPerColumn > 0
            ? layout.RowsPerColumn * layout.VisibleColumns - 1 : GetPortablePage(layout, key == Keys.PageDown, current) - 1);
        int? next = key switch
        {
            Keys.Home => 0,
            Keys.End => Items.Count - 1,
            Keys.Up => current < 0 ? 0 : current - 1,
            Keys.Down => current + 1,
            Keys.PageUp => current < 0 ? 0 : current - page,
            Keys.PageDown => current < 0 ? 0 : current + page,
            Keys.Left when _multiColumn => current < layout.RowsPerColumn ? current : current - layout.RowsPerColumn,
            Keys.Right when _multiColumn => current + layout.RowsPerColumn >= Items.Count ? current : current + layout.RowsPerColumn,
            _ => null
        };
        if (next is not { } index)
            return false;

        index = Math.Clamp(index, 0, Items.Count - 1);
        // ProcessKeyMessage already offered the original key to managed events,
        // filters and preprocessing. The default mutation uses the public source
        // setter so selection collections, data binding and events stay together.
        if (_selectionMode == SelectionMode.One)
            SelectedIndex = index;
        else if (_selectionMode == SelectionMode.MultiExtended && (modifiers & (Keys.Control | Keys.Shift)) != Keys.Control)
            SelectPortableByUser(index, toggle: false, extend: (modifiers & Keys.Shift) != 0);
        else
            MovePortableCaret(index);
        return true;
    }

    /// <summary>How many rows are visible from the top, or at the end when the list pages up.</summary>
    private int GetPortablePage(in PortableListLayout layout, bool down, int current)
    {
        if (GetPortableOffsets() is not { } offsets)
        {
            return layout.Viewport.Height / PortableRowHeight;
        }

        int index = Math.Clamp(current, 0, offsets.Length - 2);
        if (!down)
        {
            return index - GetPortableTopShowingLast(index, layout.Viewport.Height) + 1;
        }

        int last = index;
        while (last + 2 < offsets.Length && offsets[last + 2] - offsets[index] <= layout.Viewport.Height)
        {
            last++;
        }

        return last - index + 1;
    }

    // ---- Selection by the user

    private void MovePortableCaret(int index)
    {
        _portableCaret = index;
        EnsurePortableRowVisible(index);
        Invalidate();
    }

    /// <summary>A click or a key on a row of a list with a multiple selection.</summary>
    /// <param name="toggle">Changes this row and leaves the others.</param>
    /// <param name="extend">Selects from the row where the range started; with <paramref name="toggle"/> the others stay selected.</param>
    private void SelectPortableByUser(int index, bool toggle, bool extend)
    {
        int count = Items.Count;
        if (index < 0 || index >= count)
        {
            return;
        }

        if (!extend || _portableAnchor >= count)
        {
            _portableAnchor = index;
        }

        int first = Math.Min(_portableAnchor, index), last = Math.Max(_portableAnchor, index);
        bool changed = false;
        SelectedObjectCollection selection = SelectedItems;
        if (toggle && !extend)
        {
            selection.SetSelected(index, !selection.GetSelected(index));
            changed = true;
        }
        else
        {
            for (int item = 0; item < count; item++)
            {
                bool inRange = item >= first && item <= last;
                bool selected = selection.GetSelected(item);
                if (selected != inRange && (inRange || !toggle))
                {
                    selection.SetSelected(item, inRange);
                    changed = true;
                }
            }
        }

        MovePortableCaret(index);
        if (changed)
        {
            OnSelectedIndexChanged(EventArgs.Empty);
        }
    }

    /// <summary>The primary button went down on a row, which is selected now.</summary>
    private protected virtual void OnPortableRowPressed(int previousIndex)
    {
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        nint handle = IsHandleCreated ? Handle : 0;
        if (Enabled && e.Button == MouseButtons.Left)
        {
            int index = IndexFromPoint(e.Location);
            if (index != NoMatches)
            {
                switch (_selectionMode)
                {
                    case SelectionMode.One:
                        int previous = SelectedIndex;
                        SelectedIndex = index;
                        if (!IsDisposed && !Disposing && SelectedIndex == index)
                            OnPortableRowPressed(previous);
                        break;
                    case SelectionMode.None:
                        _portableCaret = index;
                        break;
                    default:
                        bool simple = _selectionMode == SelectionMode.MultiSimple;
                        Keys modifiers = ModifierKeys;
                        _portableDragSelects = !simple;
                        SelectPortableByUser(index, toggle: simple || (modifiers & Keys.Control) != 0,
                            extend: !simple && (modifiers & Keys.Shift) != 0);
                        break;
                }
            }
        }

        // Native LISTBOX default processing changes selection before the
        // canonical Control.WmMouseDown raises the managed MouseDown event.
        if (!IsDisposed && !Disposing && (handle == 0 || (IsHandleCreated && Handle == handle)))
            base.OnMouseDown(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (IsDisposed || Disposing || !Enabled || e is HandledMouseEventArgs { Handled: true })
            return;

        long delta = (long)_portableWheelRemainder + e.Delta;
        long detents = delta / SystemInformation.MouseWheelScrollDelta;
        _portableWheelRemainder = (int)(delta % SystemInformation.MouseWheelScrollDelta);
        int lines = SystemInformation.MouseWheelScrollLines;
        PortableListLayout layout = GetPortableListLayout();
        // With several columns the list moves by columns.
        long rows = _multiColumn ? detents * layout.RowsPerColumn
            : detents * (lines < 0 ? Math.Max(1, Items.Count - layout.MaximumTop) : lines);
        SetPortableTopIndex((int)Math.Clamp(GetPortableTopIndex(layout) - rows, 0, int.MaxValue));
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }
}
#endif
