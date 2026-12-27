// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class ListView
{
    private sealed unsafe partial class PortableListControl
    {
        private enum Press
        {
            None,
            Item,
            Empty,
            Dragged,
            Marquee,
            VerticalThumb,
            HorizontalThumb,
            Track,
            HeaderClick,
            HeaderResize,
            HeaderDrag
        }

        private const int DividerReach = 4;

        private Press _press;
        private Point _pressPoint;
        private MouseButtons _pressButton;
        private int _pressIndex = -1;
        private LVHITTESTINFO_FLAGS _pressFlags;
        private bool _pressDouble;
        private bool _pressWasOnlySelected;
        private bool _selectOnRelease;
        private Keys _pressModifiers;
        private int _pressColumn = -1;
        private bool _pressInside;
        private int _pressValue;
        private int _dropOrder;
        private Point _marqueeStart;
        private Point _marqueeEnd;
        private List<int> _marqueeBase = [];
        private int _hot = -1;
        private Timer? _hoverTimer;
        private Timer? _editTimer;
        private bool _refuseClickEdit;
        private int _editIndex = -1;
        private TextBox? _editor;
        private TextBox? _retiredEditor;
        private string _search = string.Empty;
        private long _searchTime;

        private Rectangle MarqueeBounds => Rectangle.FromLTRB(
            Math.Min(_marqueeStart.X, _marqueeEnd.X), Math.Min(_marqueeStart.Y, _marqueeEnd.Y),
            Math.Max(_marqueeStart.X, _marqueeEnd.X) + 1, Math.Max(_marqueeStart.Y, _marqueeEnd.Y) + 1);

        private void CancelPress()
        {
            if (_press != Press.None)
            {
                _press = Press.None;
                _pressIndex = _pressColumn = -1;
                _owner.Invalidate();
            }
        }

        /// <summary>
        ///  Ends a press on the items, whose place in the list changes. A drag of the header or a scroll bar goes on.
        /// </summary>
        private void CancelItemPress()
        {
            if (_press <= Press.Marquee)
            {
                CancelPress();
            }
        }

        internal void CaptureLost()
        {
            bool resizing = _press == Press.HeaderResize;
            int column = _pressColumn;
            CancelPress();
            if (resizing && column < _columnWidths.Count)
            {
                NotifyHeader(PInvoke.HDN_ENDTRACKW, column, _columnWidths[column]);
                if (column < _columnWidths.Count)
                {
                    NotifyHeader(PInvoke.HDN_ITEMCHANGEDW, column, _columnWidths[column]);
                }
            }
        }

        /// <summary>
        ///  Ends a press while the columns change or go away. The owner's columns do not match the list's at this
        ///  point, so a resize ends without a notification.
        /// </summary>
        private void AbandonPress()
        {
            if (_press == Press.HeaderResize)
            {
                _owner.AbandonHeaderTracking();
            }

            CancelPress();
        }

        /// <summary>
        ///  Handles a press on the header or a scroll bar, which are windows of their own on Windows: the list view
        ///  raises no mouse event for them.
        /// </summary>
        internal bool FrameMouseDown(MouseEventArgs e, bool doubleClick)
        {
            if (_press >= Press.VerticalThumb && e.Button != _pressButton)
            {
                // Another button does not disturb a drag of the header or a scroll bar.
                return true;
            }

            EnsureLayout();
            bool vertical = VerticalBarBounds.Contains(e.Location);
            if (vertical || HorizontalBarBounds.Contains(e.Location))
            {
                EndLabelEdit(commit: true);
                _pressPoint = e.Location;
                _pressButton = e.Button;
                _press = Press.Track;
                if (e.Button == MouseButtons.Left)
                {
                    Rectangle thumb = GetThumbBounds(vertical);
                    Rectangle bar = vertical ? VerticalBarBounds : HorizontalBarBounds;
                    int arrow = PortableInnerScrollBar.HitArrow(bar, vertical, vertical ? e.Y - bar.Y : e.X - bar.X);
                    if (arrow != 0)
                    {
                        int line = arrow * Math.Max(1, _owner.FontHeight);
                        ScrollBy(vertical ? 0 : line, vertical ? line : 0);
                    }
                    else if (thumb.Contains(e.Location))
                    {
                        _press = vertical ? Press.VerticalThumb : Press.HorizontalThumb;
                        _pressValue = vertical ? _scroll.Y : _scroll.X;
                    }
                    else if (vertical)
                    {
                        ScrollBy(0, e.Y < thumb.Top ? -Viewport.Height : Viewport.Height);
                    }
                    else
                    {
                        ScrollBy(e.X < thumb.Left ? -Viewport.Width : Viewport.Width, 0);
                    }
                }

                _owner.Invalidate();
                return true;
            }

            if (HeaderHeight == 0 || e.Y >= HeaderHeight)
            {
                return false;
            }

            EndLabelEdit(commit: true);
            _press = Press.Track;
            _pressPoint = e.Location;
            _pressButton = e.Button;
            if (e.Button != MouseButtons.Left)
            {
                return true;
            }

            int divider = GetDividerAt(e.X);
            if (divider >= 0)
            {
                if (doubleClick)
                {
                    AutoSizeColumn(divider);
                    return true;
                }

                _press = Press.HeaderResize;
                _pressColumn = divider;
                _pressValue = _columnWidths[divider];
                NotifyHeader(PInvoke.HDN_BEGINTRACKW, divider, _pressValue);
                return true;
            }

            int column = GetColumnAt(e.X);
            if (column >= 0 && (_owner.HeaderStyle == ColumnHeaderStyle.Clickable || _owner.AllowColumnReorder))
            {
                _press = Press.HeaderClick;
                _pressColumn = column;
                _pressInside = true;
                _owner.Invalidate(HeaderBounds);
            }

            return true;
        }

        /// <summary>
        ///  The column whose right edge is under a client position.
        /// </summary>
        private int GetDividerAt(int x)
        {
            int right = -_scroll.X;
            int found = -1;
            foreach (int column in _columnOrder)
            {
                right += _columnWidths[column];
                if (Math.Abs(x - right) <= DividerReach)
                {
                    // The last one wins, so a column of no width can be opened again.
                    found = column;
                }
            }

            return found;
        }

        private void AutoSizeColumn(int column)
        {
            ColumnWidthChangingEventArgs changing = new(column, MeasureColumn(column, useHeader: false));
            _owner.OnColumnWidthChanging(changing);
            if (!changing.Cancel && column < _columnWidths.Count)
            {
                SetColumnWidth(column, Math.Max(0, changing.NewWidth));
            }
        }

        internal bool FrameMouseMove(Point point)
        {
            switch (_press)
            {
                case Press.VerticalThumb:
                case Press.HorizontalThumb:
                    {
                        bool vertical = _press == Press.VerticalThumb;
                        int track = PortableInnerScrollBar.GetTrack(vertical ? VerticalBarBounds : HorizontalBarBounds, vertical);
                        int maximum = vertical ? MaximumScroll.Y : MaximumScroll.X;
                        int room = Math.Max(1, track - GetThumb(vertical).Length);
                        int moved = vertical ? point.Y - _pressPoint.Y : point.X - _pressPoint.X;
                        int value = (int)Math.Clamp(_pressValue + ((long)moved * maximum / room), 0, maximum);
                        ScrollTo(vertical ? new Point(_scroll.X, value) : new Point(value, _scroll.Y));
                        return true;
                    }

                case Press.Track:
                    return true;
                case Press.HeaderResize:
                    {
                        int column = _pressColumn;
                        int width = Math.Max(0, _pressValue + point.X - _pressPoint.X);
                        if (width != _columnWidths[column] && NotifyHeader(PInvoke.HDN_ITEMCHANGINGW, column, width) == 0
                            && _press == Press.HeaderResize && column < _columnWidths.Count)
                        {
                            _columnWidths[column] = width;
                            InvalidateLayout();
                        }

                        return true;
                    }

                case Press.HeaderClick:
                    {
                        if (_owner.AllowColumnReorder && Math.Abs(point.X - _pressPoint.X) > SystemInformation.DragSize.Width)
                        {
                            _press = Press.HeaderDrag;
                            goto case Press.HeaderDrag;
                        }

                        bool inside = HeaderBounds.Contains(point) && GetColumnAt(point.X) == _pressColumn;
                        if (inside != _pressInside)
                        {
                            _pressInside = inside;
                            _owner.Invalidate(HeaderBounds);
                        }

                        return true;
                    }

                case Press.HeaderDrag:
                    {
                        int left = -_scroll.X;
                        _dropOrder = 0;
                        foreach (int column in _columnOrder)
                        {
                            if (point.X < left + (_columnWidths[column] / 2))
                            {
                                break;
                            }

                            left += _columnWidths[column];
                            _dropOrder++;
                        }

                        _owner.Invalidate(HeaderBounds);
                        return true;
                    }

                default:
                    return false;
            }
        }

        internal bool FrameMouseUp(MouseEventArgs e)
        {
            Press press = _press;
            int column = _pressColumn;
            if (press is < Press.VerticalThumb)
            {
                return false;
            }

            if (e.Button != _pressButton)
            {
                return true;
            }

            if (press == Press.HeaderResize)
            {
                int width = _columnWidths[column];
                NotifyHeader(PInvoke.HDN_ENDTRACKW, column, width);
                CancelPress();
                if (column < _columnWidths.Count)
                {
                    NotifyHeader(PInvoke.HDN_ITEMCHANGEDW, column, _columnWidths[column]);
                }

                return true;
            }

            CancelPress();
            if (press == Press.HeaderClick && _pressInside && _owner.HeaderStyle == ColumnHeaderStyle.Clickable
                && e.Button == MouseButtons.Left)
            {
                _owner.OnColumnClick(new ColumnClickEventArgs(column));
            }
            else if (press == Press.HeaderDrag)
            {
                int from = Array.IndexOf(_columnOrder, column);
                int to = _dropOrder > from ? _dropOrder - 1 : _dropOrder;
                HDITEMW item = new() { mask = HDI_MASK.HDI_ORDER, iOrder = to };
                NotifyHeader(PInvoke.HDN_ENDDRAG, column, ref item);
            }

            return true;
        }

        /// <summary>
        ///  The default processing of a button press on the items, after the MouseDown event.
        /// </summary>
        internal void ButtonDown(MouseButtons button, Point point, bool doubleClick)
        {
            EndLabelEdit(commit: true);
            StopEditTimer();
            LVHITTESTINFO hit = new() { pt = point };
            int index = HitTest(ref hit, subItems: false, groups: false);
            _pressButton = button;
            _pressPoint = point;
            _pressIndex = index;
            _pressFlags = hit.flags;
            _pressDouble = doubleClick;
            _pressModifiers = ModifierKeys;
            _pressWasOnlySelected = index >= 0 && _selectedCount == 1 && IsSelected(index) && _focused == index;
            _refuseClickEdit = false;
            _selectOnRelease = false;
            bool control = (_pressModifiers & Keys.Control) != 0 && _owner.MultiSelect;
            bool shift = (_pressModifiers & Keys.Shift) != 0 && _owner.MultiSelect;
            if (index < 0)
            {
                _press = Press.Empty;
                LVHITTESTINFO groupHit = new() { pt = point };
                int group = HitTest(ref groupHit, subItems: false, groups: true);
                if (groupHit.flags == LVHITTESTINFO_FLAGS.LVHT_EX_GROUP_HEADER && _owner.MultiSelect
                    && _blocks.Find(block => block.Group?.Id == group) is { Items: { } members } block
                    && !GetTaskLinkBounds(block).Contains(point))
                {
                    // A click on a group's header selects its items.
                    SelectExactly([.. members]);
                }
                else if (!control && !shift && groupHit.flags != LVHITTESTINFO_FLAGS.LVHT_EX_GROUP_COLLAPSE)
                {
                    ClearSelection();
                }

                _marqueeBase = control ? GetSelection() : [];
                return;
            }

            _press = Press.Item;
            if (hit.flags == LVHITTESTINFO_FLAGS.LVHT_ONITEMSTATEICON && _owner.CheckBoxes)
            {
                // The check box changes when the button comes up; the selection stays.
                return;
            }

            if (button == MouseButtons.Left && shift)
            {
                SelectRange(index, keep: control);
            }
            else if (IsSelected(index))
            {
                ChangeState(index, Focused, Focused);
                _selectOnRelease = button == MouseButtons.Left;
            }
            else if (control && button == MouseButtons.Left)
            {
                ChangeState(index, Selected | Focused, Selected | Focused);
                _selectionMark = index;
            }
            else
            {
                SelectOnly(index);
            }

            if (index < Count && !doubleClick)
            {
                EnsureVisible(index);
            }

            if (!doubleClick)
            {
                return;
            }

            Notify(button == MouseButtons.Right ? PInvoke.NM_RDBLCLK : PInvoke.NM_DBLCLK);
            if (button == MouseButtons.Left && _owner.Activation == ItemActivation.Standard && _press == Press.Item)
            {
                Notify(PInvoke.LVN_ITEMACTIVATE);
            }
        }

        private List<int> GetSelection()
        {
            List<int> selection = [];
            for (int i = GetNextItem(-1, PInvoke.LVNI_SELECTED); i >= 0; i = GetNextItem(i, PInvoke.LVNI_SELECTED))
            {
                selection.Add(i);
            }

            return selection;
        }

        /// <summary>
        ///  The items in the order they show, without those of collapsed groups.
        /// </summary>
        private List<int>? GetVisualOrder()
            => IsGrouped ? [.. _blocks.Where(static block => !block.IsCollapsed).SelectMany(static block => block.Items!)] : null;

        private void SelectRange(int index, bool keep)
        {
            EnsureLayout();
            int mark = _selectionMark >= 0 && _selectionMark < Count ? _selectionMark : Math.Max(0, _focused);
            List<int> range;
            if (GetVisualOrder() is { } places)
            {
                int first = places.IndexOf(mark), last = places.IndexOf(index);
                first = first < 0 ? last : first;
                range = places.GetRange(Math.Min(first, last), Math.Abs(last - first) + 1);
            }
            else
            {
                range = [.. Enumerable.Range(Math.Min(mark, index), Math.Abs(index - mark) + 1)];
            }

            SelectExactly(keep ? [.. range.Union(GetSelection()).Order()] : [.. range.Order()]);
            ChangeState(index, Focused, Focused);
            _selectionMark = mark;
        }

        /// <summary>
        ///  The default processing of a pointer move over the items, before the MouseMove event.
        /// </summary>
        internal void PointerMove(Point point, MouseButtons buttons)
        {
            if ((buttons & _pressButton) == 0)
            {
                // Another window can take the release, as a drag and drop does.
                CancelItemPress();
            }

            if (_press is Press.Item or Press.Empty)
            {
                Size drag = SystemInformation.DragSize;
                if (Math.Abs(point.X - _pressPoint.X) > drag.Width || Math.Abs(point.Y - _pressPoint.Y) > drag.Height)
                {
                    if (_press == Press.Item)
                    {
                        _press = Press.Dragged;
                        NMLISTVIEW start = new() { iItem = _pressIndex, ptAction = _pressPoint };
                        Notify(_pressButton == MouseButtons.Right ? PInvoke.LVN_BEGINRDRAG : PInvoke.LVN_BEGINDRAG, ref start);
                    }
                    else if (_owner.MultiSelect)
                    {
                        _press = Press.Marquee;
                        _marqueeStart = ToContent(_pressPoint);
                    }
                }
            }

            if (_press == Press.Marquee)
            {
                Rectangle viewport = Viewport;
                ScrollBy(
                    point.X < viewport.Left ? -ScrollStep.Width : point.X >= viewport.Right ? ScrollStep.Width : 0,
                    point.Y < viewport.Top ? -ScrollStep.Height : point.Y >= viewport.Bottom ? ScrollStep.Height : 0);
                _marqueeEnd = ToContent(point);
                Rectangle marquee = MarqueeBounds;
                List<int> hit = [];
                for (int i = 0; i < Count; i++)
                {
                    Rectangle cell = GetCell(i);
                    if (!cell.IsEmpty && cell.IntersectsWith(marquee))
                    {
                        hit.Add(i);
                    }
                }

                SelectExactly(_marqueeBase.Count == 0 ? hit : [.. hit.Except(_marqueeBase).Union(_marqueeBase.Except(hit)).Order()]);
                _owner.Invalidate();
                return;
            }

            if (HeaderHeight > 0 && point.Y >= 0 && point.Y < HeaderHeight && _press == Press.None)
            {
                SetHot(-1);
                if (GetDividerAt(point.X) >= 0)
                {
                    Cursor.Current = Cursors.VSplit;
                }

                return;
            }

            LVHITTESTINFO info = new() { pt = point };
            SetHot(HitTest(ref info, subItems: false, groups: false));
            if (_hot >= 0 && _owner.Activation != ItemActivation.Standard)
            {
                Cursor.Current = Cursors.Hand;
            }
        }

        internal void PointerLeave() => SetHot(-1);

        private void SetHot(int index)
        {
            if (_hot == index)
            {
                return;
            }

            int old = _hot;
            _hot = index;
            if (_owner.HotTracking || _owner.OwnerDraw)
            {
                InvalidateRow(old);
                InvalidateRow(index);
            }

            if (_tipShown)
            {
                _tipShown = false;
                _owner.KeyboardToolTip.Hide(_owner);
            }

            _hoverTimer?.Stop();
            if (index >= 0)
            {
                if (_hoverTimer is null)
                {
                    _hoverTimer = new Timer { Interval = Math.Max(1, SystemInformation.MouseHoverTime) };
                    _hoverTimer.Tick += (_, _) => Hover();
                }

                _hoverTimer.Start();
            }
        }

        private bool _tipShown;

        private void Hover()
        {
            _hoverTimer?.Stop();
            int index = _hot;
            if (index < 0 || index >= Count || _press != Press.None || _owner.IsDisposed)
            {
                return;
            }

            if (_owner.HoverSelection && !IsSelected(index))
            {
                SelectOnly(index);
            }

            _owner.OnMouseHover(EventArgs.Empty);
            if (_hot == index && _owner.ShowItemToolTips && GetItem(index) is { ToolTipText: { Length: > 0 } text })
            {
                NotifyTipOwner();
                Point position = _owner.PointToClient(MousePosition);
                _owner.KeyboardToolTip.Show(text, _owner, position.X, position.Y + SystemInformation.CursorSize.Height, 5000);
                _tipShown = true;
            }
        }

        // The mouse tip takes the place of the focused item's keyboard tip.
        private void NotifyTipOwner() => _owner.NotifyAboutLostFocus(_owner.FocusedItem);

        /// <summary>
        ///  Finishes a press on the items. Click, MouseClick and MouseUp come from NM_CLICK, as on Windows.
        /// </summary>
        internal void ButtonUp(MouseButtons button, Point point)
        {
            Press press = _press;
            int index = _pressIndex;
            bool doubleClick = _pressDouble;
            if (press == Press.None || button != _pressButton)
            {
                return;
            }

            CancelPress();
            if (press is Press.Dragged or Press.Marquee)
            {
                return;
            }

            if (_selectOnRelease && index < Count)
            {
                if ((_pressModifiers & Keys.Control) != 0 && _owner.MultiSelect)
                {
                    ChangeState(index, 0, Selected);
                    _selectionMark = index;
                }
                else if (!doubleClick)
                {
                    SelectOnly(index);
                }
            }

            if (doubleClick && index >= 0)
            {
                // The double click was reported when the button went down.
                if (_pressFlags == LVHITTESTINFO_FLAGS.LVHT_ONITEMSTATEICON)
                {
                    ToggleCheck(index);
                }

                return;
            }

            Notify(button == MouseButtons.Right ? PInvoke.NM_RCLICK : PInvoke.NM_CLICK);
            if (_owner.IsDisposed || button != MouseButtons.Left)
            {
                return;
            }

            if (index < 0)
            {
                if (GetGroupHeaderAt(point) is { } block && GetTaskLinkBounds(block).Contains(point))
                {
                    NMLVLINK link = new() { iSubItem = block.Group!.Id };
                    Notify(PInvoke.LVN_LINKCLICK, ref link);
                }

                return;
            }

            if (_pressFlags == LVHITTESTINFO_FLAGS.LVHT_ONITEMSTATEICON)
            {
                ToggleCheck(index);
                return;
            }

            if (_owner.Activation == ItemActivation.OneClick || (_owner.Activation == ItemActivation.TwoClick && _pressWasOnlySelected))
            {
                Notify(PInvoke.LVN_ITEMACTIVATE);
            }
            else if (_owner.LabelEdit && _pressWasOnlySelected && !_refuseClickEdit && _pressModifiers == Keys.None
                && _pressFlags == LVHITTESTINFO_FLAGS.LVHT_ONITEMLABEL)
            {
                // A second click on the label edits it, unless it turns out to be a double click.
                StopEditTimer();
                _editTimer = new Timer { Interval = Math.Max(1, SystemInformation.DoubleClickTime) };
                _editTimer.Tick += (_, _) =>
                {
                    StopEditTimer();
                    if (_owner.ContainsFocus && _focused == index)
                    {
                        BeginLabelEdit(index);
                    }
                };
                _editTimer.Start();
            }
        }

        private void StopEditTimer()
        {
            _editTimer?.Dispose();
            _editTimer = null;
        }

        /// <summary>
        ///  The default processing of a key, after the KeyDown event.
        /// </summary>
        /// <returns>Whether the list used the key.</returns>
        internal bool KeyDown(Keys key)
        {
            StopEditTimer();
            NMLVKEYDOWN notification = new() { wVKey = (ushort)key };
            Notify(PInvoke.LVN_KEYDOWN, ref notification);
            if (_owner.IsDisposed || Count == 0)
            {
                return _owner.IsDisposed;
            }

            EnsureLayout();
            bool control = (ModifierKeys & Keys.Control) != 0;
            bool shift = (ModifierKeys & Keys.Shift) != 0;
            switch (key)
            {
                case Keys.Enter:
                    if (_focused >= 0 && _selectedCount > 0)
                    {
                        Notify(PInvoke.LVN_ITEMACTIVATE);
                        return true;
                    }

                    return false;
                case Keys.Space:
                    if (_focused < 0)
                    {
                        return false;
                    }

                    if (control && _owner.MultiSelect)
                    {
                        ChangeState(_focused, IsSelected(_focused) ? 0 : Selected, Selected);
                    }
                    else if (_owner.CheckBoxes)
                    {
                        ToggleCheck(_focused);
                    }
                    else
                    {
                        SelectOnly(_focused);
                    }

                    return true;
                case Keys.Left or Keys.Right when _owner.View == View.Details:
                    ScrollBy(key == Keys.Left ? -ScrollStep.Width : ScrollStep.Width, 0);
                    return true;
            }

            int target = GetNavigationTarget(key);
            if (target < 0)
            {
                return false;
            }

            if (shift && _owner.MultiSelect)
            {
                SelectRange(target, keep: false);
            }
            else if (control && _owner.MultiSelect)
            {
                ChangeState(target, Focused, Focused);
            }
            else
            {
                SelectOnly(target);
            }

            EnsureVisible(target);
            return true;
        }

        private int GetNavigationTarget(Keys key)
        {
            if (key is not (Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown))
            {
                return -1;
            }

            if (_hasPositions && _focused >= 0 && key is Keys.Up or Keys.Down or Keys.Left or Keys.Right)
            {
                Rectangle cell = ToClient(GetCell(_focused));
                return FindNearest(new Point(cell.Left + (cell.Width / 2), cell.Top + (cell.Height / 2)), key);
            }

            List<int>? order = GetVisualOrder();
            int count = order?.Count ?? Count;
            if (count == 0)
            {
                return -1;
            }

            int place = order is null ? _focused : order.IndexOf(_focused);
            if (place < 0)
            {
                return order is null ? 0 : order[0];
            }

            // The keys along a line move by one item, the keys across move by a line.
            bool along = _vertical ? key is Keys.Left or Keys.Right : key is Keys.Up or Keys.Down;
            Rectangle viewport = Viewport;
            int page = Math.Max(1, (_vertical ? viewport.Height / _cell.Height : viewport.Width / _cell.Width) - (_owner.View == View.Details ? 1 : 0)) * _itemsPerLine;
            int target = key switch
            {
                Keys.Home => 0,
                Keys.End => count - 1,
                Keys.PageUp => Math.Max(0, place - page),
                Keys.PageDown => Math.Min(count - 1, place + page),
                Keys.Left or Keys.Up => along ? Math.Max(0, place - 1) : GetPreviousLine(place),
                _ => along ? Math.Min(count - 1, place + 1) : GetNextLine(place, count)
            };
            return order is null ? target : order[target];
        }

        private (int Start, int Count, int Ordinal) GetGroupPlace(int place)
        {
            int start = 0;
            foreach (Block block in _blocks)
            {
                int count = block.IsCollapsed ? 0 : block.Items?.Count ?? Count;
                if (place < start + count)
                {
                    return (start, count, place - start);
                }

                start += count;
            }

            return (0, Count, place);
        }

        private int GetPreviousLine(int place)
        {
            (int start, _, int ordinal) = GetGroupPlace(place);
            if (ordinal >= _itemsPerLine)
            {
                return place - _itemsPerLine;
            }

            if (start == 0)
            {
                return place;
            }

            // The last line of the group above, in the same column where it has one.
            (int previous, int count, _) = GetGroupPlace(start - 1);
            int line = (count - 1) / _itemsPerLine * _itemsPerLine;
            return previous + Math.Min(count - 1, line + ordinal);
        }

        private int GetNextLine(int place, int total)
        {
            (int start, int count, int ordinal) = GetGroupPlace(place);
            if (ordinal + _itemsPerLine < count)
            {
                return place + _itemsPerLine;
            }

            if (ordinal / _itemsPerLine < (count - 1) / _itemsPerLine)
            {
                return start + count - 1;
            }

            int next = start + count;
            return next >= total ? place : next + Math.Min(GetGroupPlace(next).Count - 1, ordinal % _itemsPerLine);
        }

        /// <summary>
        ///  Finds the next item that starts with the letters typed in quick succession.
        /// </summary>
        internal void Character(char character)
        {
            if (char.IsControl(character) || Count == 0 || (character == ' ' && _search.Length == 0))
            {
                return;
            }

            long now = Environment.TickCount64;
            if (now - _searchTime > 1000)
            {
                _search = string.Empty;
            }

            _searchTime = now;

            // The same letter again goes on to the next item with it.
            bool repeated = _search.Length > 0 && _search.All(letter => letter == character);
            _search += character;
            string text = repeated ? character.ToString() : _search;
            int start = Math.Max(-1, _focused - (repeated || _search.Length == 1 ? 0 : 1));
            fixed (char* pointer = text)
            {
                LVFINDINFOW find = new()
                {
                    flags = LVFINDINFOW_FLAGS.LVFI_STRING | LVFINDINFOW_FLAGS.LVFI_PARTIAL | LVFINDINFOW_FLAGS.LVFI_WRAP,
                    psz = pointer
                };
                int index = FindItem(start, ref find);
                if (index >= 0 && index < Count)
                {
                    SelectOnly(index);
                    EnsureVisible(index);
                }
            }
        }

        /// <summary>
        ///  Opens a text box over the label of an item.
        /// </summary>
        private bool BeginLabelEdit(int index)
        {
            EndLabelEdit(commit: true);
            if (index < 0 || index >= Count || !_owner.LabelEdit)
            {
                return false;
            }

            NMLVDISPINFOW begin = default;
            begin.item.iItem = index;
            if (GetItem(index) is not { } item || Notify(PInvoke.LVN_BEGINLABELEDITW, ref begin) != 0)
            {
                return false;
            }

            if (index >= Count || (!Virtual && !ReferenceEquals(GetItem(index), item)))
            {
                // The callback took the item away. The owner is in its editing state already.
                NMLVDISPINFOW end = default;
                end.item.iItem = index;
                Notify(PInvoke.LVN_ENDLABELEDITW, ref end);
                return false;
            }

            EnsureVisible(index);
            Parts parts = GetParts(index, item);
            Rectangle bounds = _owner.View switch
            {
                View.LargeIcon => new Rectangle(parts.Label.Left, parts.Label.Top, parts.Label.Width, _owner.FontHeight + 4),
                View.Tile => new Rectangle(parts.Label.Left, parts.Label.Top + CellPadding, parts.Label.Width, _owner.FontHeight + 4),
                _ => new Rectangle(parts.Label.Left, parts.Label.Top, Math.Max(40, Math.Min(parts.Label.Width, parts.Text.Width + 30)), parts.Label.Height)
            };
            LabelEditor editor = new()
            {
                AutoSize = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = item.Font,
                Text = item.Text,
                Bounds = bounds
            };
            _editIndex = index;
            _editor = editor;
            editor.KeyDown += (_, e) =>
            {
                if (e.KeyCode is Keys.Enter or Keys.Escape)
                {
                    e.Handled = e.SuppressKeyPress = true;
                    EndLabelEdit(commit: e.KeyCode == Keys.Enter);
                }
            };
            editor.LostFocus += (_, _) => EndLabelEdit(commit: true);
            _owner.Controls.Add(editor);
            editor.SelectAll();
            editor.Focus();
            return true;
        }

        // The label editor may still wait for its disposal when the list control goes away.
        private void RetireEditor()
        {
            _retiredEditor?.Dispose();
            _retiredEditor = null;
        }

        /// <summary>
        ///  Takes the keys that end the edit before the form's accept and cancel buttons do.
        /// </summary>
        private sealed class LabelEditor : TextBox
        {
            protected override bool IsInputKey(Keys keyData)
                => (keyData & Keys.KeyCode) is Keys.Enter or Keys.Escape || base.IsInputKey(keyData);
        }

        private void EndLabelEdit(bool commit)
        {
            if (_editor is not { } editor)
            {
                return;
            }

            int index = _editIndex;
            string text = editor.Text;
            bool focused = editor.Focused;

            // Removing the text box takes its focus, which ends the edit again.
            _editor = null;
            _editIndex = -1;
            _owner.Controls.Remove(editor);
            if (focused && !_owner.Disposing && !_owner.IsDisposed)
            {
                _owner.Focus();
            }

            // The text box can be the source of the key that ends the edit.
            if (_owner.IsHandleCreated && !_owner.Disposing)
            {
                RetireEditor();
                _retiredEditor = editor;
                _owner.BeginInvoke(editor.Dispose);
            }
            else
            {
                editor.Dispose();
            }

            // The owner always hears of the end, or it would stay in its editing state.
            commit &= index < Count;
            fixed (char* pointer = text)
            {
                NMLVDISPINFOW end = default;
                end.item.iItem = index;
                end.item.pszText = commit ? pointer : null;
                Notify(PInvoke.LVN_ENDLABELEDITW, ref end);
            }

            _owner.Invalidate();
        }
    }
}
#endif
