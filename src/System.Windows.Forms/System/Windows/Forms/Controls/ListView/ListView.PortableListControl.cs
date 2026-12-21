// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Collections;
using System.Drawing;
using System.Runtime.CompilerServices;

namespace System.Windows.Forms;

public partial class ListView
{
    /// <summary>
    ///  The list control that comctl32 provides on Windows. It answers the LVM_* messages that <see cref="ListView"/>
    ///  sends and reports changes with the same notifications, so the ListView code above it stays the shared one.
    ///  Texts, images and colors are read from the owner's items; only native state is kept here.
    /// </summary>
    private sealed unsafe partial class PortableListControl : IDisposable
    {
        private const LIST_VIEW_ITEM_STATE_FLAGS Selected = LIST_VIEW_ITEM_STATE_FLAGS.LVIS_SELECTED;
        private const LIST_VIEW_ITEM_STATE_FLAGS Focused = LIST_VIEW_ITEM_STATE_FLAGS.LVIS_FOCUSED;
        private const LIST_VIEW_ITEM_STATE_FLAGS StateImage = LIST_VIEW_ITEM_STATE_FLAGS.LVIS_STATEIMAGEMASK;
        private const LIST_VIEW_ITEM_STATE_FLAGS Unchecked = (LIST_VIEW_ITEM_STATE_FLAGS)(1 << 12);
        private const LIST_VIEW_ITEM_STATE_FLAGS Checked = (LIST_VIEW_ITEM_STATE_FLAGS)(2 << 12);
        private const int NoGroup = -2;

        private sealed class Row
        {
            internal int Id { get; init; }
            internal LIST_VIEW_ITEM_STATE_FLAGS State { get; set; }
            internal int GroupId { get; set; } = NoGroup;
            internal Point? Position { get; set; }

            // Measured once per text, font and view.
            internal int TextWidth { get; set; } = -1;
            internal Font? TextFont { get; set; }
        }

        private sealed class GroupRow(int id)
        {
            internal int Id { get; } = id;
            internal LIST_VIEW_GROUP_STATE_FLAGS State { get; set; }
        }

        private readonly ListView _owner;
        private readonly List<Row> _rows = [];
        private readonly List<int> _columnWidths = [];
        private readonly List<GroupRow> _groups = [];
        private int[] _columnOrder = [];
        private bool _groupView;
        private BitArray _virtualSelection = new(0);
        private int _virtualCount;
        private int _focused = -1;
        private int _selectionMark = -1;
        private int _selectedCount;
        private Size _tileSize;
        private LVINSERTMARK _insertMark;
        private Color _insertMarkColor = Color.Black;

        internal PortableListControl(ListView owner)
        {
            _owner = owner;
            _insertMark.iItem = -1;
            Recreate();
        }

        private bool Virtual => _owner.VirtualMode;

        internal int Count => Virtual ? _virtualCount : _rows.Count;

        /// <summary>
        ///  Applies the styles that Windows only reads when it creates the window.
        /// </summary>
        internal void Recreate()
        {
            if (Virtual)
            {
                SetVirtualCount(_owner.DesignMode ? 0 : _owner.VirtualListSize);
            }
            else if (_virtualCount > 0)
            {
                // Virtual mode was turned off. Nothing of its items stays.
                SetVirtualCount(0);
                DeleteAllRows();
            }

            ApplyCheckBoxes(_owner.CheckBoxes);
            InvalidateMeasurements();
        }

        private nint Notify<T>(uint code, ref T notification) where T : unmanaged
        {
            if (_owner.IsDisposed)
            {
                return 0;
            }

            fixed (T* pointer = &notification)
            {
                // Every notification starts with its header.
                NMHDR* header = (NMHDR*)pointer;
                header->hwndFrom = _owner.HWND;
                header->code = code;
                Message message = Message.Create(_owner.Handle, (int)MessageId.WM_REFLECT_NOTIFY, 0, (nint)pointer);
                _owner.WndProc(ref message);
                return message.Result;
            }
        }

        private void Notify(uint code)
        {
            NMHDR header = default;
            Notify(code, ref header);
        }

        private nint NotifyItem(uint code, int index, LIST_VIEW_ITEM_STATE_FLAGS oldState, LIST_VIEW_ITEM_STATE_FLAGS newState)
        {
            NMLISTVIEW notification = new()
            {
                iItem = index,
                uOldState = (uint)oldState,
                uNewState = (uint)newState,
                uChanged = LIST_VIEW_ITEM_FLAGS.LVIF_STATE,
                lParam = !Virtual && index >= 0 && index < _rows.Count ? _rows[index].Id : 0
            };
            return Notify(code, ref notification);
        }

        /// <summary>
        ///  The item at <paramref name="index"/>. In virtual mode this asks the application for it.
        /// </summary>
        private ListViewItem? GetItem(int index)
        {
            if (index < 0 || index >= Count)
            {
                return null;
            }

            if (Virtual)
            {
                return _owner.Items[index];
            }

            _owner._listItemsTable.TryGetValue(_rows[index].Id, out ListViewItem? item);
            return item;
        }

        private LIST_VIEW_ITEM_STATE_FLAGS GetState(int index)
            => !Virtual
                ? _rows[index].State
                : (_virtualSelection[index] ? Selected : 0) | (_focused == index ? Focused : 0);

        /// <summary>
        ///  The state the application reads. In virtual mode the application itself owns the state image.
        /// </summary>
        private LIST_VIEW_ITEM_STATE_FLAGS ReadState(int index, LIST_VIEW_ITEM_STATE_FLAGS mask)
        {
            LIST_VIEW_ITEM_STATE_FLAGS state = GetState(index);
            if (Virtual && (mask & StateImage) != 0 && GetItem(index) is { } item)
            {
                state |= item.RawStateImageIndex & StateImage;
            }

            return state & mask;
        }

        private bool IsSelected(int index) => (GetState(index) & Selected) != 0;

        private void StoreState(int index, LIST_VIEW_ITEM_STATE_FLAGS state)
        {
            bool wasSelected = IsSelected(index);
            bool selected = (state & Selected) != 0;
            if (Virtual)
            {
                _virtualSelection[index] = selected;
            }
            else
            {
                _rows[index].State = state;
            }

            _selectedCount += (selected ? 1 : 0) - (wasSelected ? 1 : 0);
            if ((state & Focused) != 0)
            {
                _focused = index;
            }
            else if (_focused == index)
            {
                _focused = -1;
            }
        }

        /// <summary>
        ///  Changes the masked state bits of one item. The application can refuse the change in LVN_ITEMCHANGING.
        /// </summary>
        internal bool ChangeState(int index, LIST_VIEW_ITEM_STATE_FLAGS state, LIST_VIEW_ITEM_STATE_FLAGS mask)
        {
            if (index < 0 || index >= Count)
            {
                return false;
            }

            if (Virtual)
            {
                // The application owns the state image of a virtual item.
                mask &= ~StateImage;
            }

            LIST_VIEW_ITEM_STATE_FLAGS old = GetState(index);
            LIST_VIEW_ITEM_STATE_FLAGS next = (old & ~mask) | (state & mask);
            if (old == next)
            {
                return true;
            }

            if ((next & Focused) != 0 && (old & Focused) == 0 && _focused >= 0)
            {
                ChangeState(_focused, 0, Focused);
            }

            if (!_owner.MultiSelect && (next & Selected) != 0 && (old & Selected) == 0 && _selectedCount > 0)
            {
                ClearSelection(except: index);
            }

            // Both callbacks above run user code, which can change the list and this item.
            if (index >= Count)
            {
                return false;
            }

            old = GetState(index);
            next = (old & ~mask) | (state & mask);
            if (old == next)
            {
                return true;
            }

            if (NotifyItem(PInvoke.LVN_ITEMCHANGING, index, old, next) != 0 || index >= Count)
            {
                return false;
            }

            StoreState(index, next);
            InvalidateRow(index);
            NotifyItem(PInvoke.LVN_ITEMCHANGED, index, old, next);
            return true;
        }

        private void ChangeAllStates(LIST_VIEW_ITEM_STATE_FLAGS state, LIST_VIEW_ITEM_STATE_FLAGS mask)
        {
            if (!Virtual)
            {
                for (int i = 0; i < Count; i++)
                {
                    ChangeState(i, state, mask);
                }

                return;
            }

            if ((mask & Focused) != 0 && (state & Focused) == 0 && _focused >= 0)
            {
                ChangeState(_focused, 0, Focused);
            }

            if ((mask & Selected) == 0)
            {
                return;
            }

            bool select = (state & Selected) != 0;
            if (_selectedCount == (select ? _virtualCount : 0))
            {
                return;
            }

            // Windows reports a change of every virtual item once, as item -1.
            _virtualSelection.SetAll(select);
            _selectedCount = select ? _virtualCount : 0;
            _owner.Invalidate();
            NotifyItem(PInvoke.LVN_ITEMCHANGED, -1, select ? 0 : Selected, select ? Selected : 0);
        }

        private void ClearSelection(int except = -1)
        {
            if (_selectedCount == 0 || (_selectedCount == 1 && except >= 0 && except < Count && IsSelected(except)))
            {
                return;
            }

            if (Virtual && _selectedCount > 1)
            {
                // One notification for all of them, the kept item included: the callers select it again.
                ChangeAllStates(0, Selected);
                return;
            }

            for (int i = 0; i < Count && _selectedCount > 0; i++)
            {
                if (i != except && IsSelected(i))
                {
                    ChangeState(i, 0, Selected);
                }
            }
        }

        /// <summary>
        ///  Selects <paramref name="index"/> alone and gives it the focus.
        /// </summary>
        private void SelectOnly(int index)
        {
            ClearSelection(except: index);
            ChangeState(index, Selected | Focused, Selected | Focused);
            _selectionMark = index;
        }

        /// <summary>
        ///  Selects exactly the items in <paramref name="indices"/>, in the order given.
        /// </summary>
        private void SelectExactly(List<int> indices)
        {
            if (Virtual && indices.Count > 1 && indices[^1] - indices[0] == indices.Count - 1)
            {
                // A run of virtual items is reported as one range.
                int from = indices[0], to = indices[^1];
                bool same = _selectedCount == indices.Count;
                for (int i = from; same && i <= to; i++)
                {
                    same = _virtualSelection[i];
                }

                if (same)
                {
                    return;
                }

                ChangeAllStates(0, Selected);
                if (to >= Count)
                {
                    return;
                }

                for (int i = from; i <= to; i++)
                {
                    _virtualSelection[i] = true;
                }

                _selectedCount = indices.Count;
                _owner.Invalidate();
                NMLVODSTATECHANGE change = new() { iFrom = from, iTo = to, uNewState = Selected, uOldState = 0 };
                Notify(PInvoke.LVN_ODSTATECHANGED, ref change);
                return;
            }

            HashSet<int> wanted = [.. indices];
            for (int i = 0; i < Count && _selectedCount > 0; i++)
            {
                if (IsSelected(i) && !wanted.Contains(i))
                {
                    ChangeState(i, 0, Selected);
                }
            }

            foreach (int index in indices)
            {
                ChangeState(index, Selected, Selected);
            }
        }

        private void ToggleCheck(int index)
        {
            if (!Virtual && index >= 0 && index < _rows.Count && _owner.CheckBoxes)
            {
                ChangeState(index, (_rows[index].State & StateImage) == Checked ? Unchecked : Checked, StateImage);
            }
        }

        private void SetVirtualCount(int count)
        {
            StopEditTimer();
            if (_editIndex >= count)
            {
                EndLabelEdit(commit: false);
            }

            // What the pointer holds can be gone: the pressed item, or the items a marquee started from.
            if (_press == Press.Item ? _pressIndex >= count : count < _virtualCount)
            {
                CancelItemPress();
            }

            if (count != _virtualSelection.Length)
            {
                BitArray old = _virtualSelection;
                _virtualSelection = new BitArray(count);
                _selectedCount = 0;
                for (int i = 0; i < Math.Min(count, old.Length); i++)
                {
                    if (old[i])
                    {
                        _virtualSelection[i] = true;
                        _selectedCount++;
                    }
                }
            }

            _virtualCount = count;
            _cacheHint = (-1, -1);
            _focused = _focused < count ? _focused : -1;
            _selectionMark = _selectionMark < count ? _selectionMark : -1;
            InvalidateLayout();
        }

        private void ApplyCheckBoxes(bool checkBoxes)
        {
            foreach (Row row in _rows)
            {
                if (checkBoxes && (row.State & StateImage) == 0)
                {
                    row.State |= Unchecked;
                }
            }

            InvalidateLayout();
        }

        private int InsertRow(ref LVITEMW item)
        {
            int index = Math.Clamp(item.iItem, 0, _rows.Count);
            Row row = new()
            {
                Id = PARAM.ToInt(item.lParam),
                GroupId = (item.mask & LIST_VIEW_ITEM_FLAGS.LVIF_GROUPID) != 0 ? item.iGroupId : NoGroup
            };

            if (_owner.CheckBoxes)
            {
                row.State = Unchecked;
            }

            StopEditTimer();
            _rows.Insert(index, row);
            _editIndex += _editIndex >= index ? 1 : 0;
            _pressIndex += _press == Press.Item && _pressIndex >= index ? 1 : 0;
            _hot += _hot >= index ? 1 : 0;
            _focused += _focused >= index ? 1 : 0;
            _selectionMark += _selectionMark >= index ? 1 : 0;
            _insertMark.iItem = -1;
            InvalidateLayout();

            // The owner sets the state in a message of its own, once the item can be found.
            return index;
        }

        private bool DeleteRow(int index)
        {
            if (index < 0 || index >= _rows.Count)
            {
                return false;
            }

            StopEditTimer();
            if (_editIndex == index)
            {
                EndLabelEdit(commit: false);
                if (index >= _rows.Count)
                {
                    return false;
                }
            }

            if ((_rows[index].State & Selected) != 0)
            {
                _selectedCount--;
            }

            _rows.RemoveAt(index);
            _editIndex -= _editIndex > index ? 1 : 0;
            if (_focused == index)
            {
                // The focus stays at the same place in the list, as it does on Windows.
                _focused = Math.Min(index, _rows.Count - 1);
                if (_focused >= 0)
                {
                    _rows[_focused].State |= Focused;
                }
            }
            else if (_focused > index)
            {
                _focused--;
            }

            if (_selectionMark >= index)
            {
                _selectionMark--;
            }

            _hot = -1;
            _insertMark.iItem = -1;
            if (_press == Press.Item && _pressIndex != index)
            {
                _pressIndex -= _pressIndex > index ? 1 : 0;
            }
            else
            {
                CancelItemPress();
            }

            InvalidateLayout();
            return true;
        }

        private void DeleteAllRows()
        {
            StopEditTimer();
            EndLabelEdit(commit: false);
            _rows.Clear();
            _selectedCount = 0;
            _focused = _selectionMark = _hot = -1;
            _insertMark.iItem = -1;
            _scroll = Point.Empty;
            CancelItemPress();
            InvalidateLayout();
        }

        /// <summary>
        ///  Sorts by the owner's comparison of two item ids. The sort is stable and survives an inconsistent comparer.
        /// </summary>
        internal void Sort(Func<int, int, int> compare)
        {
            Row? focused = _focused >= 0 && _focused < _rows.Count ? _rows[_focused] : null;
            Row? mark = _selectionMark >= 0 && _selectionMark < _rows.Count ? _rows[_selectionMark] : null;
            Row[] sorted = [.. _rows.OrderBy(static row => row.Id, Comparer<int>.Create((x, y) => compare(x, y)))];
            if (sorted.Length != _rows.Count || sorted.SequenceEqual(_rows))
            {
                return;
            }

            StopEditTimer();
            Row? edited = _editIndex >= 0 && _editIndex < _rows.Count ? _rows[_editIndex] : null;
            _rows.Clear();
            _rows.AddRange(sorted);
            _editIndex = edited is null ? -1 : _rows.IndexOf(edited);
            CancelItemPress();
            _focused = focused is null ? -1 : _rows.IndexOf(focused);
            _selectionMark = mark is null ? -1 : _rows.IndexOf(mark);
            _hot = -1;
            InvalidateLayout();
        }

        private int GetNextItem(int start, uint flags)
        {
            if ((flags & PInvoke.LVNI_FOCUSED) != 0)
            {
                return _focused > start && _focused < Count
                    && ((flags & PInvoke.LVNI_SELECTED) == 0 || IsSelected(_focused)) ? _focused : -1;
            }

            if ((flags & PInvoke.LVNI_SELECTED) != 0 && _selectedCount == 0)
            {
                return -1;
            }

            for (int i = Math.Max(start, -1) + 1; i < Count; i++)
            {
                if ((flags & PInvoke.LVNI_SELECTED) == 0 || IsSelected(i))
                {
                    return i;
                }
            }

            return -1;
        }

        private int FindItem(int start, ref LVFINDINFOW find)
        {
            int count = Count;
            if (Virtual)
            {
                NMLVFINDITEMW search = new() { iStart = start + 1, lvfi = find };
                return count == 0 ? -1 : (int)Notify(PInvoke.LVN_ODFINDITEMW, ref search);
            }

            if ((find.flags & LVFINDINFOW_FLAGS.LVFI_PARAM) != 0)
            {
                int id = PARAM.ToInt(find.lParam);
                int first = Math.Max(start + 1, 0);
                for (int i = first; i < count; i++)
                {
                    if (_rows[i].Id == id)
                    {
                        return i;
                    }
                }

                return -1;
            }

            if ((find.flags & LVFINDINFOW_FLAGS.LVFI_NEARESTXY) != 0)
            {
                return FindNearest(find.pt, (Keys)find.vkDirection);
            }

            string text = find.psz.ToString();
            bool partial = (find.flags & LVFINDINFOW_FLAGS.LVFI_PARTIAL) != 0;
            int total = (find.flags & LVFINDINFOW_FLAGS.LVFI_WRAP) != 0 ? count : count - (start + 1);
            for (int i = 0; i < total; i++)
            {
                int index = (start + 1 + i) % count;
                string candidate = GetItem(index)?.Text ?? string.Empty;
                if (partial
                    ? candidate.StartsWith(text, StringComparison.CurrentCultureIgnoreCase)
                    : candidate.Equals(text, StringComparison.CurrentCultureIgnoreCase))
                {
                    return index;
                }
            }

            return -1;
        }

        private GroupRow? FindGroup(int id) => _groups.Find(group => group.Id == id);

        private ListViewGroup? GetGroup(int id)
        {
            if (_owner._defaultGroup is { } standard && standard.ID == id)
            {
                return standard;
            }

            if (_owner._groups is { } groups)
            {
                foreach (ListViewGroup group in groups)
                {
                    if (group.ID == id)
                    {
                        return group;
                    }
                }
            }

            return null;
        }

        private int SetGroup(int id, in LVGROUP value)
        {
            if (FindGroup(id) is not { } group)
            {
                return -1;
            }

            if ((value.mask & LVGROUP_MASK.LVGF_STATE) != 0)
            {
                group.State = value.state;
            }

            InvalidateLayout();
            return id;
        }

        private int InsertGroup(int index, in LVGROUP value)
        {
            if (FindGroup(value.iGroupId) is not null)
            {
                return -1;
            }

            index = index < 0 || index > _groups.Count ? _groups.Count : index;
            _groups.Insert(index, new GroupRow(value.iGroupId));
            SetGroup(value.iGroupId, value);
            return index;
        }

        private int RemoveGroup(int id)
        {
            int index = _groups.FindIndex(group => group.Id == id);
            if (index < 0)
            {
                return -1;
            }

            _groups.RemoveAt(index);
            InvalidateLayout();
            return index;
        }

        private bool SetColumnOrder(ReadOnlySpan<int> order)
        {
            if (order.Length != _columnWidths.Count)
            {
                return false;
            }

            _columnOrder = order.ToArray();
            InvalidateLayout();
            return true;
        }

        private int InsertColumn(int index, in LVCOLUMNW column)
        {
            index = Math.Clamp(index, 0, _columnWidths.Count);
            _columnWidths.Insert(index, (column.mask & LVCOLUMNW_MASK.LVCF_WIDTH) != 0 ? Math.Max(0, column.cx) : 0);

            // The new column shows at its own index; the owner sends the final order next.
            List<int> order = [.. _columnOrder.Select(existing => existing >= index ? existing + 1 : existing)];
            order.Insert(Math.Min(index, order.Count), index);
            _columnOrder = [.. order];
            AbandonPress();
            InvalidateLayout();
            return index;
        }

        private bool DeleteColumn(int index)
        {
            if (index < 0 || index >= _columnWidths.Count)
            {
                return false;
            }

            _columnWidths.RemoveAt(index);
            _columnOrder = [.. _columnOrder.Where(column => column != index).Select(column => column > index ? column - 1 : column)];
            AbandonPress();
            InvalidateLayout();
            return true;
        }

        internal int? GetColumnWidth(int index) => index >= 0 && index < _columnWidths.Count ? _columnWidths[index] : null;

        private bool SetColumnWidth(int index, int width)
        {
            if (index < 0 || index >= _columnWidths.Count)
            {
                return false;
            }

            width = width < 0 ? MeasureColumn(index, useHeader: width == PInvoke.LVSCW_AUTOSIZE_USEHEADER) : width;
            if (_columnWidths[index] != width)
            {
                _columnWidths[index] = width;
                InvalidateLayout();
                if (_owner.View == View.Details)
                {
                    NotifyHeader(PInvoke.HDN_ITEMCHANGEDW, index, width);
                }
            }

            return true;
        }

        /// <summary>
        ///  Sends a header notification the way the header window does, through the parent's WM_NOTIFY.
        /// </summary>
        private nint NotifyHeader(uint code, int column, ref HDITEMW item)
        {
            fixed (HDITEMW* pointer = &item)
            {
                NMHEADERW notification = new() { iItem = column, pitem = pointer };
                notification.hdr.hwndFrom = _owner.HWND;
                notification.hdr.code = code;
                Message message = Message.Create(_owner.Handle, (int)PInvokeCore.WM_NOTIFY, 0, (nint)(&notification));
                _owner.WmNotify(ref message);
                return message.Result;
            }
        }

        private nint NotifyHeader(uint code, int column, int width)
        {
            HDITEMW item = new() { mask = HDI_MASK.HDI_WIDTH, cxy = width };
            return NotifyHeader(code, column, ref item);
        }

        private static LRESULT Bool(bool value) => (LRESULT)(nint)(value ? 1 : 0);

        /// <summary>
        ///  Answers one list-view message, or returns false for a message that is not the list view's.
        /// </summary>
        internal bool Process(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result)
        {
            result = default;
            int index = (int)(nint)(nuint)wParam;
            void* data = (void*)(nint)lParam;
            switch (message)
            {
                case PInvoke.LVM_GETITEMCOUNT:
                    result = (LRESULT)Count;
                    return true;
                case PInvoke.LVM_SETITEMCOUNT:
                    if (Virtual)
                    {
                        SetVirtualCount(Math.Max(0, index));
                    }

                    result = Bool(true);
                    return true;
                case PInvoke.LVM_INSERTITEMW:
                    result = (LRESULT)InsertRow(ref Unsafe.AsRef<LVITEMW>(data));
                    return true;
                case PInvoke.LVM_DELETEITEM:
                    result = Bool(DeleteRow(index));
                    return true;
                case PInvoke.LVM_DELETEALLITEMS:
                    DeleteAllRows();
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_GETITEMW:
                    result = Bool(ReadItem(ref Unsafe.AsRef<LVITEMW>(data)));
                    return true;
                case PInvoke.LVM_SETITEMW:
                    result = Bool(WriteItem(ref Unsafe.AsRef<LVITEMW>(data)));
                    return true;
                case PInvoke.LVM_SETITEMTEXTW:
                    if (!Virtual && index >= 0 && index < _rows.Count)
                    {
                        _rows[index].TextWidth = -1;
                    }

                    InvalidateLayout();
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_SETITEMSTATE:
                    {
                        LVITEMW* item = (LVITEMW*)data;
                        if (index == -1)
                        {
                            ChangeAllStates(item->state, item->stateMask);
                            result = Bool(true);
                        }
                        else
                        {
                            result = Bool(ChangeState(index, item->state, item->stateMask));
                        }

                        return true;
                    }

                case PInvoke.LVM_GETITEMSTATE:
                    result = index >= 0 && index < Count
                        ? (LRESULT)(nint)(uint)ReadState(index, (LIST_VIEW_ITEM_STATE_FLAGS)(uint)(nint)lParam)
                        : default;
                    return true;
                case PInvoke.LVM_GETNEXTITEM:
                    result = (LRESULT)GetNextItem(index, (uint)(nint)lParam);
                    return true;
                case PInvoke.LVM_GETSELECTEDCOUNT:
                    result = (LRESULT)_selectedCount;
                    return true;
                case PInvoke.LVM_SETSELECTIONMARK:
                    result = (LRESULT)_selectionMark;
                    _selectionMark = (int)(nint)lParam;
                    return true;
                case PInvoke.LVM_FINDITEMW:
                    result = (LRESULT)FindItem(index, ref Unsafe.AsRef<LVFINDINFOW>(data));
                    return true;

                case PInvoke.LVM_INSERTCOLUMNW:
                    result = (LRESULT)InsertColumn(index, in Unsafe.AsRef<LVCOLUMNW>(data));
                    return true;
                case PInvoke.LVM_SETCOLUMNW:
                    if (index >= 0 && index < _columnWidths.Count && (((LVCOLUMNW*)data)->mask & LVCOLUMNW_MASK.LVCF_WIDTH) != 0)
                    {
                        SetColumnWidth(index, ((LVCOLUMNW*)data)->cx);
                    }

                    _owner.Invalidate();
                    result = Bool(index >= 0 && index < _columnWidths.Count);
                    return true;
                case PInvoke.LVM_DELETECOLUMN:
                    result = Bool(DeleteColumn(index));
                    return true;
                case PInvoke.LVM_SETCOLUMNWIDTH:
                    // The width is a signed 16-bit value on the wire; the negative ones ask for an automatic width.
                    result = Bool(SetColumnWidth(index, (short)(nint)lParam));
                    return true;
                case PInvoke.LVM_GETCOLUMNWIDTH:
                    result = (LRESULT)(_owner.View == View.List
                        ? GetCellSize().Width
                        : index >= 0 && index < _columnWidths.Count ? _columnWidths[index] : 0);
                    return true;
                case PInvoke.LVM_SETCOLUMNORDERARRAY:
                    result = Bool(SetColumnOrder(new ReadOnlySpan<int>(data, index)));
                    return true;

                case PInvoke.LVM_ENABLEGROUPVIEW:
                    {
                        bool enable = index != 0;
                        result = (LRESULT)(_groupView == enable ? 0 : 1);
                        _groupView = enable;
                        InvalidateLayout();
                        return true;
                    }

                case PInvoke.LVM_ISGROUPVIEWENABLED:
                    result = Bool(_groupView);
                    return true;
                case PInvoke.LVM_HASGROUP:
                    result = Bool(FindGroup(index) is not null);
                    return true;
                case PInvoke.LVM_INSERTGROUP:
                    result = (LRESULT)InsertGroup(index, in Unsafe.AsRef<LVGROUP>(data));
                    return true;
                case PInvoke.LVM_SETGROUPINFO:
                    result = (LRESULT)SetGroup(index, in Unsafe.AsRef<LVGROUP>(data));
                    return true;
                case PInvoke.LVM_REMOVEGROUP:
                    result = (LRESULT)RemoveGroup(index);
                    return true;
                case PInvoke.LVM_REMOVEALLGROUPS:
                    _groups.Clear();
                    InvalidateLayout();
                    return true;
                case PInvoke.LVM_GETGROUPSTATE:
                    result = (LRESULT)(nint)(uint)((FindGroup(index)?.State ?? 0) & (LIST_VIEW_GROUP_STATE_FLAGS)(uint)(nint)lParam);
                    return true;
                case PInvoke.LVM_GETGROUPRECT:
                    {
                        RECT* rect = (RECT*)data;
                        bool found = TryGetGroupBounds(index, headerOnly: rect->top == (int)PInvoke.LVGGR_HEADER, out Rectangle bounds);
                        *rect = bounds;
                        result = Bool(found);
                        return true;
                    }

                case PInvoke.LVM_GETTOPINDEX:
                    result = (LRESULT)GetTopIndex();
                    return true;
                case PInvoke.LVM_ENSUREVISIBLE:
                    result = Bool(EnsureVisible(index));
                    return true;
                case PInvoke.LVM_SCROLL:
                    ScrollBy(index, (int)(nint)lParam);
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_REDRAWITEMS:
                case PInvoke.LVM_SETBKCOLOR:
                case PInvoke.LVM_SETTEXTCOLOR:
                case PInvoke.LVM_SETTEXTBKCOLOR:
                case PInvoke.LVM_SETBKIMAGEW:
                    _owner.Invalidate();
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_UPDATE:
                case PInvoke.LVM_ARRANGE:
                case PInvoke.LVM_SETVIEW:
                    InvalidateMeasurements();
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_SETIMAGELIST:
                    // The images are read from the owner's image lists when they are drawn.
                    InvalidateLayout();
                    return true;
                case PInvoke.LVM_SETEXTENDEDLISTVIEWSTYLE:
                    if ((index & (int)PInvoke.LVS_EX_CHECKBOXES) != 0)
                    {
                        ApplyCheckBoxes(((int)(nint)lParam & (int)PInvoke.LVS_EX_CHECKBOXES) != 0);
                    }

                    _owner.Invalidate();
                    return true;

                case PInvoke.LVM_HITTEST:
                    result = (LRESULT)HitTest(ref Unsafe.AsRef<LVHITTESTINFO>(data), subItems: false, groups: index == -1);
                    return true;
                case PInvoke.LVM_SUBITEMHITTEST:
                    result = (LRESULT)HitTest(ref Unsafe.AsRef<LVHITTESTINFO>(data), subItems: true, groups: false);
                    return true;
                case PInvoke.LVM_GETITEMRECT:
                    {
                        RECT* rect = (RECT*)data;
                        bool found = TryGetItemBounds(index, rect->left, out Rectangle bounds);
                        *rect = bounds;
                        result = Bool(found);
                        return true;
                    }

                case PInvoke.LVM_GETSUBITEMRECT:
                    {
                        RECT* rect = (RECT*)data;
                        bool found = TryGetSubItemBounds(index, rect->top, rect->left, out Rectangle bounds);
                        *rect = bounds;
                        result = Bool(found);
                        return true;
                    }

                case PInvoke.LVM_GETITEMPOSITION:
                    {
                        bool found = TryGetItemBounds(index, (int)PInvoke.LVIR_BOUNDS, out Rectangle bounds);
                        *(Point*)data = bounds.Location;
                        result = Bool(found);
                        return true;
                    }

                case PInvoke.LVM_SETITEMPOSITION32:
                    if (!Virtual && index >= 0 && index < _rows.Count)
                    {
                        EnsureLayout();
                        Point position = *(Point*)data;
                        position.Offset(_scroll);
                        _rows[index].Position = position;
                        InvalidateLayout();
                    }

                    result = Bool(true);
                    return true;

                case PInvoke.LVM_SETTILEVIEWINFO:
                    if ((((LVTILEVIEWINFO*)data)->dwMask & LVTILEVIEWINFO_MASK.LVTVIM_TILESIZE) != 0)
                    {
                        _tileSize = new Size(((LVTILEVIEWINFO*)data)->sizeTile.cx, ((LVTILEVIEWINFO*)data)->sizeTile.cy);
                    }

                    InvalidateLayout();
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_GETTILEVIEWINFO:
                    ((LVTILEVIEWINFO*)data)->sizeTile = GetTileSize();
                    result = Bool(true);
                    return true;

                case PInvoke.LVM_SETINSERTMARK:
                    _insertMark = *(LVINSERTMARK*)data;
                    _owner.Invalidate();
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_GETINSERTMARKRECT:
                    {
                        Rectangle bounds = GetInsertMarkBounds();
                        *(RECT*)data = bounds;
                        result = Bool(!bounds.IsEmpty);
                        return true;
                    }

                case PInvoke.LVM_INSERTMARKHITTEST:
                    FindInsertMark(*(Point*)(nint)(nuint)wParam, ref Unsafe.AsRef<LVINSERTMARK>(data));
                    result = Bool(true);
                    return true;
                case PInvoke.LVM_SETINSERTMARKCOLOR:
                    _insertMarkColor = new COLORREF((uint)(nint)lParam);
                    _owner.Invalidate();
                    return true;
                case PInvoke.LVM_GETINSERTMARKCOLOR:
                    result = (LRESULT)(nint)(uint)ColorTranslator.ToWin32(_insertMarkColor);
                    return true;

                case PInvoke.LVM_EDITLABELW:
                    result = Bool(BeginLabelEdit(index));
                    return true;
                case PInvokeCore.WM_TIMER when index == LVLABELEDITTIMER:
                    // The owner refuses the edit that the click it is handling would start.
                    _refuseClickEdit = true;
                    StopEditTimer();
                    return true;

                case PInvoke.CCM_GETVERSION:
                    result = (LRESULT)6;
                    return true;
            }

            // An unknown list-view or common-control message has no answer, and there is no native window to ask.
            return message is >= PInvoke.LVM_FIRST and < PInvoke.LVM_FIRST + 0x100
                or >= PInvoke.CCM_FIRST and < PInvoke.CCM_FIRST + 0x100;
        }

        private bool ReadItem(ref LVITEMW item)
        {
            int index = item.iItem;
            if (index < 0 || index >= Count)
            {
                return false;
            }

            if ((item.mask & LIST_VIEW_ITEM_FLAGS.LVIF_PARAM) != 0)
            {
                item.lParam = Virtual ? 0 : _rows[index].Id;
            }

            if ((item.mask & LIST_VIEW_ITEM_FLAGS.LVIF_STATE) != 0)
            {
                item.state = ReadState(index, item.stateMask);
            }

            if ((item.mask & LIST_VIEW_ITEM_FLAGS.LVIF_GROUPID) != 0)
            {
                item.iGroupId = Virtual ? NoGroup : _rows[index].GroupId;
            }

            return true;
        }

        private bool WriteItem(ref LVITEMW item)
        {
            int index = item.iItem;
            if (Virtual || index < 0 || index >= _rows.Count)
            {
                return false;
            }

            Row row = _rows[index];
            if ((item.mask & LIST_VIEW_ITEM_FLAGS.LVIF_GROUPID) != 0)
            {
                row.GroupId = item.iGroupId;
            }

            row.TextWidth = -1;
            InvalidateLayout();
            return (item.mask & LIST_VIEW_ITEM_FLAGS.LVIF_STATE) == 0 || ChangeState(index, item.state, item.stateMask);
        }

        public void Dispose()
        {
            AbandonPress();
            StopEditTimer();
            _hoverTimer?.Dispose();
            _hoverTimer = null;
            EndLabelEdit(commit: false);
            RetireEditor();
        }
    }
}
#endif
