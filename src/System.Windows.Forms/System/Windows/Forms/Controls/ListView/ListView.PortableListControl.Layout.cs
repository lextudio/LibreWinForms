// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class ListView
{
    private sealed unsafe partial class PortableListControl
    {
        private const int CellPadding = 4;
        private const int ImageGap = 3;
        private const int CheckBoxSize = 13;
        private const int MeasuredVirtualItems = 100;

        /// <summary>
        ///  A run of items under one header. Without groups there is one block that holds every item.
        /// </summary>
        private sealed class Block(GroupRow? group, ListViewGroup? source, List<int>? items)
        {
            internal GroupRow? Group { get; } = group;
            internal ListViewGroup? Source { get; } = source;
            internal int Top { get; set; }
            internal int HeaderHeight { get; set; }
            internal int Height { get; set; }
            internal bool IsCollapsed => Group is not null && (Group.State & LIST_VIEW_GROUP_STATE_FLAGS.LVGS_COLLAPSED) != 0;
            internal List<int>? Items { get; } = items;
            internal int GetIndex(int ordinal) => Items is null ? ordinal : Items[ordinal];
        }

        private readonly record struct Parts(Rectangle Bounds, Rectangle State, Rectangle Icon, Rectangle Label, Rectangle Text);

        private readonly List<Block> _blocks = [];
        private readonly Dictionary<int, (Block Block, int Ordinal)> _places = [];
        private bool _layoutValid;
        private bool _inLayout;
        private Size _layoutClient;
        private Size _cell = new(1, 1);
        private Size _content;
        private int _itemsPerLine = 1;
        private bool _vertical;
        private bool _hasVerticalBar;
        private bool _hasHorizontalBar;
        private bool _hasPositions;
        private Point _scroll;

        private static int BarSize => Math.Max(10, SystemInformation.VerticalScrollBarWidth);

        private bool IsIconView => _owner.View is View.LargeIcon or View.SmallIcon;

        private bool IsGrouped => _groupView && !Virtual && _owner.View != View.List;

        private int HeaderHeight
            => _owner.View == View.Details && _owner.HeaderStyle != ColumnHeaderStyle.None ? _owner.FontHeight + 9 : 0;

        private Rectangle HeaderBounds => new(0, 0, Viewport.Width, HeaderHeight);

        /// <summary>
        ///  The client area that shows items, without the column header and the scroll bars.
        /// </summary>
        private Rectangle Viewport
        {
            get
            {
                Size client = _owner.ClientSize;
                int top = HeaderHeight;
                return new Rectangle(0, top,
                    Math.Max(0, client.Width - (_hasVerticalBar ? BarSize : 0)),
                    Math.Max(0, client.Height - top - (_hasHorizontalBar ? BarSize : 0)));
            }
        }

        internal void InvalidateLayout()
        {
            _layoutValid = false;
            _owner.Invalidate();
        }

        /// <summary>
        ///  Drops the cached text widths too, after a change of font or view.
        /// </summary>
        internal void InvalidateMeasurements()
        {
            foreach (Row row in _rows)
            {
                row.TextWidth = -1;
            }

            InvalidateLayout();
        }

        private void InvalidateRow(int index)
        {
            if (!_layoutValid)
            {
                _owner.Invalidate();
            }
            else if (TryGetItemBounds(index, (int)PInvoke.LVIR_BOUNDS, out Rectangle bounds))
            {
                bounds.Inflate(1, 1);
                _owner.Invalidate(bounds);
            }
        }

        private void EnsureLayout()
        {
            if (_inLayout || (_layoutValid && _layoutClient == _owner.ClientSize))
            {
                return;
            }

            _inLayout = true;

            // Measuring a virtual item can call the application, which can invalidate the layout again.
            _layoutValid = true;
            bool completed = false;
            try
            {
                _layoutClient = _owner.ClientSize;
                _hasPositions = IsIconView && !_owner.AutoArrange && !Virtual && _rows.Exists(static row => row.Position is not null);
                _hasVerticalBar = _hasHorizontalBar = false;
                _cell = MeasureCell();
                CreateBlocks();

                // A bar takes room from the items, which can call for the other bar. Bars are only ever added.
                while (true)
                {
                    Rectangle viewport = Viewport;
                    Arrange(viewport.Size);
                    bool vertical = _hasVerticalBar || (_owner.Scrollable && _content.Height > viewport.Height);
                    bool horizontal = _hasHorizontalBar || (_owner.Scrollable && _content.Width > viewport.Width);
                    if (vertical == _hasVerticalBar && horizontal == _hasHorizontalBar)
                    {
                        break;
                    }

                    _hasVerticalBar = vertical;
                    _hasHorizontalBar = horizontal;
                }

                _scroll = ClampScroll(_scroll);
                completed = true;
            }
            finally
            {
                _inLayout = false;
                _layoutValid &= completed;
            }
        }

        private Point MaximumScroll
        {
            get
            {
                Rectangle viewport = Viewport;
                return new Point(Math.Max(0, _content.Width - viewport.Width), Math.Max(0, _content.Height - viewport.Height));
            }
        }

        private Point ClampScroll(Point value)
        {
            if (!_owner.Scrollable)
            {
                return Point.Empty;
            }

            Point maximum = MaximumScroll;
            return new Point(Math.Clamp(value.X, 0, maximum.X), Math.Clamp(value.Y, 0, maximum.Y));
        }

        private void CreateBlocks()
        {
            _blocks.Clear();
            _places.Clear();
            if (!IsGrouped)
            {
                _blocks.Add(new Block(null, null, null));
                return;
            }

            Dictionary<int, List<int>> members = [];
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!members.TryGetValue(_rows[i].GroupId, out List<int>? items))
                {
                    members.Add(_rows[i].GroupId, items = []);
                }

                items.Add(i);
            }

            foreach (GroupRow group in _groups)
            {
                // A group without items does not show, as on Windows.
                if (!members.TryGetValue(group.Id, out List<int>? items))
                {
                    continue;
                }

                Block block = new(group, GetGroup(group.Id), items);
                _blocks.Add(block);
                for (int i = 0; i < items.Count; i++)
                {
                    _places.Add(items[i], (block, i));
                }
            }
        }

        private void Arrange(Size viewport)
        {
            // The list view, and icons aligned to the left edge, fill columns and scroll sideways.
            _vertical = _owner.View != View.List
                && (IsGrouped || !IsIconView || _owner.Alignment != ListViewAlignment.Left);
            _itemsPerLine = _owner.View == View.Details ? 1
                : _vertical ? Math.Max(1, viewport.Width / _cell.Width)
                : Math.Max(1, viewport.Height / _cell.Height);

            int y = 0;
            int width = 0;
            foreach (Block block in _blocks)
            {
                int count = block.Items?.Count ?? Count;
                int lines = block.IsCollapsed ? 0 : (count + _itemsPerLine - 1) / _itemsPerLine;
                block.Top = y;
                block.HeaderHeight = block.Group is null ? 0 : GetGroupHeaderHeight(block);
                if (_vertical)
                {
                    block.Height = block.HeaderHeight + GetLength(lines, _cell.Height) + GetGroupFooterHeight(block);
                    width = Math.Max(width, _owner.View == View.Details ? _cell.Width : Math.Min(count, _itemsPerLine) * _cell.Width);
                }
                else
                {
                    block.Height = Math.Min(count, _itemsPerLine) * _cell.Height;
                    width = GetLength(lines, _cell.Width);
                }

                y += block.Height + (block.Group is null ? 0 : CellPadding * 2);
            }

            _content = new Size(width, y);
            if (_hasPositions)
            {
                foreach (Row row in _rows)
                {
                    if (row.Position is { } position)
                    {
                        _content = new Size(Math.Max(_content.Width, position.X + _cell.Width), Math.Max(_content.Height, position.Y + _cell.Height));
                    }
                }
            }
        }

        // A virtual list can have more rows than fit in an int of pixels.
        private static int GetLength(int lines, int size) => (int)Math.Min(int.MaxValue - 1_000_000, (long)lines * size);

        private Size GetImageSize(View view)
            => view is View.LargeIcon or View.Tile
                ? _owner.LargeImageList?.ImageSize ?? Size.Empty
                : _owner.SmallImageList?.ImageSize ?? Size.Empty;

        private bool HasStateImages => _owner.CheckBoxes || _owner.StateImageList is { Images.Count: > 0 };

        private Size StateImageSize => _owner.StateImageList is { Images.Count: > 0 } images
            ? images.ImageSize
            : new Size(CheckBoxSize, CheckBoxSize);

        private int StateImageSpace => HasStateImages ? StateImageSize.Width + ImageGap : 0;

        private Size GetCellSize()
        {
            EnsureLayout();
            return _cell;
        }

        private Size GetTileSize()
        {
            if (!_tileSize.IsEmpty)
            {
                return _tileSize;
            }

            Size image = GetImageSize(View.Tile);
            int lines = Math.Clamp(_columnWidths.Count, 1, 3);
            return new Size(Math.Max(16, image.Width) + (_owner.FontHeight * 12),
                Math.Max(image.Height, lines * _owner.FontHeight) + (CellPadding * 2));
        }

        private Size MeasureCell()
        {
            int line = _owner.FontHeight;
            Size image = GetImageSize(_owner.View);
            int stateHeight = HasStateImages ? StateImageSize.Height : 0;
            switch (_owner.View)
            {
                case View.Details:
                    return new Size(_columnWidths.Sum(), Math.Max(line + 4, Math.Max(image.Height, stateHeight) + 2));
                case View.Tile:
                    return GetTileSize();
                case View.LargeIcon:
                    Size spacing = SystemInformation.IconSpacingSize;
                    return new Size(
                        Math.Max(spacing.Width, image.Width + StateImageSpace + 43),
                        Math.Max(spacing.Height, image.Height + (CellPadding * 3) + (line * (_owner.LabelWrap ? 2 : 1))));
                default:
                    int text = 0;
                    int count = Virtual ? Math.Min(MeasuredVirtualItems, Count) : Count;
                    for (int i = 0; i < count; i++)
                    {
                        text = Math.Max(text, MeasureText(i));
                    }

                    return new Size(
                        Math.Max(line * 4, text + image.Width + ImageGap + StateImageSpace + (CellPadding * 3)),
                        Math.Max(line + 4, Math.Max(image.Height, stateHeight) + 2));
            }
        }

        private int MeasureText(int index)
        {
            ListViewItem? item = GetItem(index);
            if (!Virtual && _rows[index].TextWidth >= 0 && ReferenceEquals(_rows[index].TextFont, item?.Font))
            {
                return _rows[index].TextWidth;
            }

            int width = item is null ? 0 : MeasureText(item.Text, item.Font);
            if (!Virtual && index < _rows.Count)
            {
                _rows[index].TextWidth = width;
                _rows[index].TextFont = item?.Font;
            }

            return width;
        }

        private static int MeasureText(string? text, Font font)
            => string.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), TextFlags).Width;

        private const TextFormatFlags TextFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        private int MeasureColumn(int column, bool useHeader)
        {
            int width = 0;
            int images = StateImageSpace + (GetImageSize(View.Details) is { Width: > 0 } image ? image.Width + ImageGap : 0);
            int count = Virtual ? Math.Min(MeasuredVirtualItems, Count) : Count;
            for (int i = 0; i < count; i++)
            {
                if (GetItem(i) is not { } item)
                {
                    continue;
                }

                if (column == 0)
                {
                    width = Math.Max(width, MeasureText(i) + images + GetIndent(item));
                }
                else if (column < item.SubItems.Count)
                {
                    width = Math.Max(width, MeasureText(item.SubItems[column].Text, GetSubItemFont(item, column)));
                }
            }

            width += CellPadding * 3;
            if (!useHeader || _owner._columnHeaders is not { } headers || column >= headers.Length)
            {
                return width;
            }

            int headerImage = headers[column].ActualImageIndex_Internal >= 0 ? GetImageSize(View.Details).Width + ImageGap : 0;
            width = Math.Max(width, MeasureText(headers[column].Text, _owner.Font) + headerImage + (CellPadding * 4));

            // Sizing the last column to its header fills the room that is left.
            if (_columnOrder.Length > 0 && _columnOrder[^1] == column)
            {
                EnsureLayout();
                width = Math.Max(width, Viewport.Width - (_columnWidths.Sum() - _columnWidths[column]));
            }

            return width;
        }

        private int GetIndent(ListViewItem item)
            => item.IndentCount * Math.Max(16, GetImageSize(View.Details).Width);

        private static Font GetSubItemFont(ListViewItem item, int column)
            => item.UseItemStyleForSubItems ? item.Font : item.SubItems[column].Font;

        private int GetColumnLeft(int column)
        {
            int left = 0;
            foreach (int other in _columnOrder)
            {
                if (other == column)
                {
                    return left;
                }

                left += _columnWidths[other];
            }

            return left;
        }

        private int GetGroupHeaderHeight(Block block)
        {
            int height = _owner.FontHeight + (CellPadding * 3);
            if (!string.IsNullOrEmpty(block.Source?.Subtitle))
            {
                height += _owner.FontHeight;
            }

            return _owner.GroupImageList is { } images && block.Source is { } source && source.ImageIndexer.ActualIndex >= 0
                ? Math.Max(height, images.ImageSize.Height + (CellPadding * 2))
                : height;
        }

        private int GetGroupFooterHeight(Block block)
            => block.IsCollapsed || string.IsNullOrEmpty(block.Source?.Footer) ? 0 : _owner.FontHeight + CellPadding;

        /// <summary>
        ///  The cell of an item in content coordinates, or an empty rectangle for an item that does not show.
        /// </summary>
        private Rectangle GetCell(int index)
        {
            Block block;
            int ordinal = index;
            if (IsGrouped)
            {
                if (!_places.TryGetValue(index, out (Block Block, int Ordinal) place) || place.Block.IsCollapsed)
                {
                    return Rectangle.Empty;
                }

                (block, ordinal) = place;
            }
            else if (_blocks.Count == 0)
            {
                return Rectangle.Empty;
            }
            else
            {
                block = _blocks[0];
            }

            if (_hasPositions && _rows[index].Position is { } position)
            {
                return new Rectangle(position, _cell);
            }

            int line = ordinal / _itemsPerLine;
            int offset = ordinal % _itemsPerLine;
            return _vertical
                ? new Rectangle(offset * _cell.Width, block.Top + block.HeaderHeight + GetLength(line, _cell.Height), _cell.Width, _cell.Height)
                : new Rectangle(GetLength(line, _cell.Width), offset * _cell.Height, _cell.Width, _cell.Height);
        }

        private Rectangle ToClient(Rectangle content)
        {
            content.Offset(-_scroll.X, HeaderHeight - _scroll.Y);
            return content;
        }

        private Point ToContent(Point client) => new(client.X + _scroll.X, client.Y - HeaderHeight + _scroll.Y);

        /// <summary>
        ///  Places the check box, image and text of an item, in client coordinates.
        /// </summary>
        private Parts GetParts(int index, ListViewItem? item)
        {
            Rectangle bounds = ToClient(GetCell(index));
            Size image = GetImageSize(_owner.View);
            Size state = HasStateImages ? StateImageSize : Size.Empty;
            int line = _owner.FontHeight;
            int textWidth = item is null ? 0 : Virtual ? MeasureText(item.Text, item.Font) : MeasureText(index);
            if (_owner.View == View.LargeIcon)
            {
                int top = bounds.Top + CellPadding;
                Rectangle icon = new(bounds.Left + ((bounds.Width - image.Width) / 2), top, image.Width, image.Height);
                Rectangle check = state.IsEmpty
                    ? Rectangle.Empty
                    : new(icon.Left - state.Width - ImageGap, Math.Max(top, icon.Bottom - state.Height), state.Width, state.Height);
                int labelTop = Math.Max(icon.Bottom, check.Bottom) + ImageGap;
                Rectangle label = new(bounds.Left + 1, labelTop, bounds.Width - 2, Math.Max(0, bounds.Bottom - labelTop));
                int available = label.Width - 4;
                int lines = _owner.LabelWrap && textWidth > available ? 2 : 1;
                int shown = Math.Min(textWidth, available) + 4;
                Rectangle text = new(label.Left + ((label.Width - shown) / 2), label.Top, shown, Math.Min(label.Height, (lines * line) + 1));
                return new Parts(bounds, check, icon, label, text);
            }

            if (_owner.View == View.Tile)
            {
                Rectangle icon = new(bounds.Left + CellPadding, bounds.Top + ((bounds.Height - image.Height) / 2), image.Width, image.Height);
                int left = icon.Right + (image.Width > 0 ? CellPadding : 0);
                Rectangle label = Rectangle.FromLTRB(left, bounds.Top, Math.Max(left, bounds.Right - 2), bounds.Bottom);
                return new Parts(bounds, Rectangle.Empty, icon, label, label);
            }

            // One line: check box, small image and text, inside the first column in the details view.
            bool details = _owner.View == View.Details;
            Rectangle area = details && _columnWidths.Count > 0
                ? new Rectangle(bounds.Left + GetColumnLeft(0), bounds.Top, _columnWidths[0], bounds.Height)
                : bounds;
            int x = area.Left + CellPadding + (details && item is not null ? GetIndent(item) : 0);
            Rectangle checkBounds = default;
            if (!state.IsEmpty)
            {
                checkBounds = new Rectangle(x, area.Top + ((area.Height - state.Height) / 2), state.Width, state.Height);
                x += state.Width + ImageGap;
            }

            Rectangle iconBounds = new(x, area.Top + ((area.Height - image.Height) / 2), image.Width, image.Height);
            x += image.Width + (image.Width > 0 ? ImageGap : 0);
            x = Math.Min(x, area.Right);
            Rectangle labelBounds = new(x, area.Top, area.Right - x, area.Height);
            Rectangle textBounds = new(x, area.Top, Math.Min(labelBounds.Width, textWidth + 4), area.Height);
            return new Parts(bounds, checkBounds, iconBounds, labelBounds, textBounds);
        }

        private Rectangle GetSubItemCell(Rectangle row, int column)
            => new(row.Left + GetColumnLeft(column), row.Top, _columnWidths[column], row.Height);

        private bool TryGetItemBounds(int index, int portion, out Rectangle bounds)
        {
            bounds = default;
            if (index < 0 || index >= Count)
            {
                return false;
            }

            EnsureLayout();
            if (portion == PInvoke.LVIR_BOUNDS)
            {
                Rectangle cell = GetCell(index);
                bounds = cell.IsEmpty ? cell : ToClient(cell);
                return true;
            }

            if (GetCell(index).IsEmpty)
            {
                return true;
            }

            Parts parts = GetParts(index, GetItem(index));
            bounds = portion switch
            {
                (int)PInvoke.LVIR_ICON => parts.Icon,
                (int)PInvoke.LVIR_LABEL => _owner.View == View.Details ? parts.Label : parts.Text,
                _ => parts.Icon.Width > 0 ? Rectangle.Union(parts.Icon, parts.Text) : parts.Text
            };
            return true;
        }

        private bool TryGetSubItemBounds(int index, int column, int portion, out Rectangle bounds)
        {
            bounds = default;
            if (index < 0 || index >= Count || column < 0)
            {
                return false;
            }

            EnsureLayout();
            if (_owner.View == View.Tile)
            {
                Parts parts = GetParts(index, GetItem(index));
                bounds = column == 0 && portion != PInvoke.LVIR_LABEL
                    ? portion == PInvoke.LVIR_ICON ? parts.Icon : parts.Bounds
                    : new Rectangle(parts.Label.Left, parts.Label.Top + CellPadding + (column * _owner.FontHeight), parts.Label.Width, _owner.FontHeight);
                return true;
            }

            if (column >= _columnWidths.Count)
            {
                return false;
            }

            if (column == 0)
            {
                // Subitem 0 stands for the whole row, as it does on Windows.
                return TryGetItemBounds(index, portion, out bounds);
            }

            if (portion != PInvoke.LVIR_ICON && !GetCell(index).IsEmpty)
            {
                bounds = GetSubItemCell(ToClient(GetCell(index)), column);
            }

            return true;
        }

        private bool TryGetGroupBounds(int id, bool headerOnly, out Rectangle bounds)
        {
            EnsureLayout();
            Block? block = _blocks.Find(block => block.Group?.Id == id);
            bounds = block is null
                ? default
                : ToClient(new Rectangle(0, block.Top, Math.Max(Viewport.Width, _content.Width), headerOnly ? block.HeaderHeight : block.Height));
            return block is not null;
        }

        /// <summary>
        ///  The item whose cell holds a point in client coordinates.
        /// </summary>
        private int GetIndexAt(Point point)
        {
            EnsureLayout();
            if (!Viewport.Contains(point))
            {
                return -1;
            }

            point = ToContent(point);
            if (_hasPositions)
            {
                for (int i = Count - 1; i >= 0; i--)
                {
                    if (GetCell(i).Contains(point))
                    {
                        return i;
                    }
                }

                return -1;
            }

            foreach (Block block in _blocks)
            {
                int top = block.Top + block.HeaderHeight;
                if (block.IsCollapsed || point.Y < top || point.Y >= block.Top + block.Height)
                {
                    continue;
                }

                int column = point.X / Math.Max(1, _cell.Width);
                int row = (point.Y - top) / _cell.Height;
                int place = _vertical ? column : row;
                if (place >= _itemsPerLine && _owner.View != View.Details)
                {
                    return -1;
                }

                int ordinal = _owner.View == View.Details ? row : ((_vertical ? row : column) * _itemsPerLine) + place;
                return ordinal < (block.Items?.Count ?? Count) ? block.GetIndex(ordinal) : -1;
            }

            return -1;
        }

        private Block? GetGroupHeaderAt(Point point)
        {
            EnsureLayout();
            if (!IsGrouped || !Viewport.Contains(point))
            {
                return null;
            }

            int y = ToContent(point).Y;
            return _blocks.Find(block => y >= block.Top && y < block.Top + block.HeaderHeight);
        }

        private Rectangle GetChevronBounds(Block block)
        {
            if (block.Group is null || (block.Group.State & LIST_VIEW_GROUP_STATE_FLAGS.LVGS_COLLAPSIBLE) == 0)
            {
                return Rectangle.Empty;
            }

            int size = _owner.FontHeight + CellPadding;
            return new Rectangle(Viewport.Width - size - CellPadding, ToClient(new Rectangle(0, block.Top, 1, 1)).Top + CellPadding, size, size);
        }

        private Rectangle GetTaskLinkBounds(Block block)
        {
            if (string.IsNullOrEmpty(block.Source?.TaskLink))
            {
                return Rectangle.Empty;
            }

            int width = MeasureText(block.Source.TaskLink, _owner.Font);
            Rectangle chevron = GetChevronBounds(block);
            int right = chevron.IsEmpty ? Viewport.Width - CellPadding : chevron.Left - CellPadding;
            return new Rectangle(right - width, ToClient(new Rectangle(0, block.Top, 1, 1)).Top + CellPadding, width, _owner.FontHeight);
        }

        private int HitTest(ref LVHITTESTINFO info, bool subItems, bool groups)
        {
            EnsureLayout();
            Point point = info.pt;
            info.iItem = -1;
            info.iSubItem = 0;
            info.flags = 0;
            Size client = _owner.ClientSize;
            if (point.X < 0 || point.X >= client.Width || point.Y < 0 || point.Y >= client.Height)
            {
                info.flags |= point.Y < 0 ? LVHITTESTINFO_FLAGS.LVHT_ABOVE : point.Y >= client.Height ? LVHITTESTINFO_FLAGS.LVHT_BELOW : 0;
                info.flags |= point.X < 0 ? LVHITTESTINFO_FLAGS.LVHT_TOLEFT : point.X >= client.Width ? LVHITTESTINFO_FLAGS.LVHT_TORIGHT : 0;
                return -1;
            }

            info.flags = LVHITTESTINFO_FLAGS.LVHT_NOWHERE;
            if (groups && GetGroupHeaderAt(point) is { } block)
            {
                info.flags = GetChevronBounds(block).Contains(point)
                    ? LVHITTESTINFO_FLAGS.LVHT_EX_GROUP_COLLAPSE
                    : LVHITTESTINFO_FLAGS.LVHT_EX_GROUP_HEADER;
                return block.Group!.Id;
            }

            int index = GetIndexAt(point);
            if (index < 0)
            {
                return -1;
            }

            Parts parts = GetParts(index, GetItem(index));
            // The gaps that separate the check box, the image and the text belong to the part before them.
            Rectangle state = parts.State;
            Rectangle icon = parts.Icon;
            if (_owner.View == View.LargeIcon)
            {
                icon.Height = Math.Max(icon.Height, parts.Text.Top - icon.Top);
            }
            else
            {
                state.Width = state.Width == 0 ? 0 : Math.Max(state.Width, icon.Left - state.Left);
                icon.Width = icon.Width == 0 ? 0 : Math.Max(icon.Width, parts.Text.Left - icon.Left);
            }

            LVHITTESTINFO_FLAGS flags = state.Contains(point) ? LVHITTESTINFO_FLAGS.LVHT_ONITEMSTATEICON
                : icon.Contains(point) ? LVHITTESTINFO_FLAGS.LVHT_ONITEMICON
                : parts.Text.Contains(point) ? LVHITTESTINFO_FLAGS.LVHT_ONITEMLABEL
                : 0;
            if (_owner.View == View.Details)
            {
                int column = GetColumnAt(point.X);
                if (flags == 0 && column >= 0 && (_owner.FullRowSelect || subItems))
                {
                    flags = LVHITTESTINFO_FLAGS.LVHT_ONITEMLABEL;
                }

                info.iSubItem = subItems ? Math.Max(0, column) : 0;
            }
            else if (_owner.View == View.Tile && subItems && point.X >= parts.Label.Left)
            {
                info.iSubItem = Math.Clamp((point.Y - parts.Label.Top - CellPadding) / _owner.FontHeight, 0, Math.Max(0, _columnWidths.Count - 1));
            }

            if (flags == 0)
            {
                return -1;
            }

            info.flags = flags;
            info.iItem = index;
            return index;
        }

        /// <summary>
        ///  The column under a horizontal client position, or -1 past the last one.
        /// </summary>
        private int GetColumnAt(int x)
        {
            x += _scroll.X;
            foreach (int column in _columnOrder)
            {
                if (x < 0)
                {
                    break;
                }

                if (x < _columnWidths[column])
                {
                    return column;
                }

                x -= _columnWidths[column];
            }

            return -1;
        }

        private int GetTopIndex()
        {
            EnsureLayout();
            if (Count == 0 || _owner.View is not (View.Details or View.List))
            {
                return 0;
            }

            if (_owner.View == View.List)
            {
                return Math.Min(Count - 1, (_scroll.X + _cell.Width - 1) / _cell.Width * _itemsPerLine);
            }

            // The first item that shows whole.
            foreach (Block block in _blocks)
            {
                int count = block.IsCollapsed ? 0 : block.Items?.Count ?? Count;
                int first = Math.Max(0, (_scroll.Y - block.Top - block.HeaderHeight + _cell.Height - 1) / _cell.Height);
                if (first < count)
                {
                    return block.GetIndex(first);
                }
            }

            return Count - 1;
        }

        internal bool EnsureVisible(int index)
        {
            if (index < 0 || index >= Count)
            {
                return false;
            }

            EnsureLayout();
            Rectangle cell = GetCell(index);
            if (cell.IsEmpty)
            {
                return false;
            }

            Rectangle viewport = Viewport;
            Point target = _scroll;
            if (cell.Bottom > target.Y + viewport.Height)
            {
                target.Y = cell.Bottom - viewport.Height;
            }

            target.Y = Math.Min(target.Y, cell.Top);
            if (_owner.View != View.Details)
            {
                if (cell.Right > target.X + viewport.Width)
                {
                    target.X = cell.Right - viewport.Width;
                }

                target.X = Math.Min(target.X, cell.Left);
            }

            ScrollTo(target);
            return true;
        }

        internal Point ScrollPosition
        {
            get
            {
                EnsureLayout();
                return _scroll;
            }
        }

        internal Size ScrollStep
        {
            get
            {
                EnsureLayout();
                return new Size(_owner.View == View.List ? _cell.Width : _owner.FontHeight, _owner.View == View.Details ? _cell.Height : Math.Max(1, _cell.Height / 3));
            }
        }

        internal Point ScrollRange
        {
            get
            {
                EnsureLayout();
                return _owner.Scrollable ? MaximumScroll : Point.Empty;
            }
        }

        private void ScrollBy(int x, int y)
        {
            EnsureLayout();
            ScrollTo(new Point(_scroll.X + x, _scroll.Y + y));
        }

        internal void ScrollTo(Point position)
        {
            EnsureLayout();
            position = ClampScroll(position);
            if (_scroll != position)
            {
                _scroll = position;
                EndLabelEdit(commit: true);
                _owner.Invalidate();
            }
        }

        private Rectangle GetInsertMarkBounds()
        {
            EnsureLayout();
            if (_insertMark.iItem < 0 || _insertMark.iItem >= Count || (!IsIconView && _owner.View != View.Tile))
            {
                return Rectangle.Empty;
            }

            Rectangle cell = ToClient(GetCell(_insertMark.iItem));
            bool after = (_insertMark.dwFlags & PInvoke.LVIM_AFTER) != 0;
            return _vertical
                ? new Rectangle(after ? cell.Right - 3 : cell.Left, cell.Top, 3, cell.Height)
                : new Rectangle(cell.Left, after ? cell.Bottom - 3 : cell.Top, cell.Width, 3);
        }

        private void FindInsertMark(Point point, ref LVINSERTMARK mark)
        {
            int index = GetIndexAt(point);
            mark.iItem = index;
            mark.dwFlags = 0;
            if (index >= 0)
            {
                Rectangle cell = ToClient(GetCell(index));
                bool after = _vertical ? point.X > cell.Left + (cell.Width / 2) : point.Y > cell.Top + (cell.Height / 2);
                mark.dwFlags = after ? PInvoke.LVIM_AFTER : 0;
            }
        }

        /// <summary>
        ///  The nearest item whose cell lies in <paramref name="direction"/> from a client point.
        /// </summary>
        private int FindNearest(Point point, Keys direction)
        {
            EnsureLayout();
            int best = -1;
            long bestDistance = long.MaxValue;
            for (int i = 0; i < Count; i++)
            {
                Rectangle cell = GetCell(i);
                if (cell.IsEmpty)
                {
                    continue;
                }

                cell = ToClient(cell);
                long x = cell.Left + (cell.Width / 2) - point.X;
                long y = cell.Top + (cell.Height / 2) - point.Y;
                bool matches = direction switch
                {
                    Keys.Left => x < 0 && Math.Abs(x) >= Math.Abs(y),
                    Keys.Right => x > 0 && Math.Abs(x) >= Math.Abs(y),
                    Keys.Up => y < 0 && Math.Abs(y) >= Math.Abs(x),
                    _ => y > 0 && Math.Abs(y) >= Math.Abs(x)
                };
                long distance = (x * x) + (y * y);
                if (matches && distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            return best;
        }
    }
}
#endif
