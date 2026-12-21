// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;

namespace System.Windows.Forms;

public partial class ListView
{
    private sealed unsafe partial class PortableListControl
    {
        private const TextFormatFlags LineFlags = TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

        private (int From, int To) _cacheHint = (-1, -1);

        private bool HasInputFocus => _owner.ContainsFocus;

        internal void Paint(Graphics graphics, Rectangle clip)
        {
            EnsureLayout();
            Color background = _owner.Enabled ? _owner.BackColor : SystemColors.Control;
            using (SolidBrush brush = new(background))
            {
                graphics.FillRectangle(brush, clip);
            }

            Rectangle viewport = Viewport;
            PaintBackgroundImage(graphics, viewport);
            GraphicsState state = graphics.Save();
            try
            {
                graphics.SetClip(Rectangle.Intersect(viewport, clip), CombineMode.Intersect);
                PaintRows(graphics, Rectangle.Intersect(viewport, clip));
                PaintGridLines(graphics, viewport);
                Rectangle mark = GetInsertMarkBounds();
                if (!mark.IsEmpty)
                {
                    using SolidBrush brush = new(_insertMarkColor);
                    graphics.FillRectangle(brush, mark);
                }

                if (_press == Press.Marquee)
                {
                    Rectangle marquee = ToClient(MarqueeBounds);
                    using SolidBrush fill = new(Color.FromArgb(60, SystemColors.Highlight));
                    graphics.FillRectangle(fill, marquee);
                    graphics.DrawRectangle(SystemPens.Highlight, marquee.X, marquee.Y, Math.Max(0, marquee.Width - 1), Math.Max(0, marquee.Height - 1));
                }
            }
            finally
            {
                graphics.Restore(state);
            }

            // Drawing asks the application for items, which can change the list.
            if (!_owner.IsDisposed)
            {
                PaintHeader(graphics, clip);
                PaintScrollBars(graphics);
            }
        }

        private void PaintBackgroundImage(Graphics graphics, Rectangle viewport)
        {
            if (_owner.BackgroundImage is not { } image)
            {
                return;
            }

            if (_owner.BackgroundImageTiled)
            {
                using TextureBrush brush = new(image);
                brush.TranslateTransform(-_scroll.X, viewport.Top - _scroll.Y);
                graphics.FillRectangle(brush, viewport);
                return;
            }

            GraphicsState state = graphics.Save();
            graphics.SetClip(viewport, CombineMode.Intersect);
            graphics.DrawImage(image, viewport.Left - _scroll.X, viewport.Top - _scroll.Y, image.Width, image.Height);
            graphics.Restore(state);
        }

        private void PaintRows(Graphics graphics, Rectangle clip)
        {
            if (clip.Width <= 0 || clip.Height <= 0)
            {
                return;
            }

            if (_hasPositions)
            {
                for (int i = 0; i < Count; i++)
                {
                    if (ToClient(GetCell(i)).IntersectsWith(clip))
                    {
                        PaintItem(graphics, i);
                    }
                }

                return;
            }

            Rectangle area = new(ToContent(clip.Location), clip.Size);
            foreach (Block block in _blocks.ToArray())
            {
                if (block.Group is not null && block.Top < area.Bottom && block.Top + block.Height > area.Top)
                {
                    PaintGroup(graphics, block);
                }

                (int first, int last) = GetItemsIn(block, area);
                if (Virtual && first < last && _cacheHint != (first, last - 1))
                {
                    _cacheHint = (first, last - 1);
                    NMLVCACHEHINT hint = new() { iFrom = first, iTo = last - 1 };
                    Notify(PInvoke.LVN_ODCACHEHINT, ref hint);
                }

                for (int ordinal = first; ordinal < last; ordinal++)
                {
                    int index = block.GetIndex(ordinal);
                    if (index >= Count)
                    {
                        break;
                    }

                    PaintItem(graphics, index);
                }
            }
        }

        /// <summary>The places in a block, from the first to before the last, whose lines cross an area of the content.</summary>
        private (int First, int Last) GetItemsIn(Block block, Rectangle area)
        {
            int count = block.IsCollapsed ? 0 : block.Items?.Count ?? Count;
            int top = block.Top + block.HeaderHeight;
            int firstLine = _vertical ? (area.Top - top) / _cell.Height : area.Left / _cell.Width;
            int lastLine = _vertical ? (area.Bottom - 1 - top) / _cell.Height : (area.Right - 1) / _cell.Width;
            return (Math.Max(0, firstLine) * _itemsPerLine, (int)Math.Min(count, ((long)lastLine + 1) * _itemsPerLine));
        }

        /// <summary>The indexes of the items that can be seen, in the order of the view.</summary>
        internal List<int> GetVisibleItems()
        {
            EnsureLayout();
            List<int> result = [];
            Rectangle view = Viewport;
            if (_hasPositions)
            {
                for (int i = 0; i < Count; i++)
                {
                    if (ToClient(GetCell(i)).IntersectsWith(view))
                    {
                        result.Add(i);
                    }
                }

                return result;
            }

            Rectangle area = new(ToContent(view.Location), view.Size);
            foreach (Block block in _blocks)
            {
                (int first, int last) = GetItemsIn(block, area);
                for (int ordinal = first; ordinal < last && block.GetIndex(ordinal) < Count; ordinal++)
                {
                    result.Add(block.GetIndex(ordinal));
                }
            }

            return result;
        }

        /// <summary>The header of a column in client coordinates, or empty when there is none.</summary>
        internal Rectangle GetColumnHeaderBounds(int column)
        {
            EnsureLayout();
            Rectangle header = HeaderBounds;
            int x = -_scroll.X;
            foreach (int current in _columnOrder)
            {
                if (current >= _columnWidths.Count)
                {
                    break;
                }

                if (current == column)
                {
                    return Rectangle.Intersect(header, new Rectangle(x, header.Top, _columnWidths[current], header.Height));
                }

                x += _columnWidths[current];
            }

            return Rectangle.Empty;
        }

        private void PaintItem(Graphics graphics, int index)
        {
            if (GetItem(index) is not { } item || index >= Count)
            {
                return;
            }

            Parts parts = GetParts(index, item);
            bool focus = HasInputFocus;
            bool selected = IsSelected(index);
            if (_owner.OwnerDraw)
            {
                ListViewItemStates states = (selected ? ListViewItemStates.Selected : 0)
                    | (_focused == index && focus ? ListViewItemStates.Focused : 0)
                    | (_hot == index ? ListViewItemStates.Hot : 0)
                    | (!_owner.Enabled ? ListViewItemStates.Grayed : 0)
                    | (item.Checked ? ListViewItemStates.Checked : 0);
                DrawListViewItemEventArgs draw = new(graphics, item, parts.Bounds, index, states);
                Isolate(graphics, () => _owner.OnDrawItem(draw));
                if (index >= Count)
                {
                    return;
                }

                if (!draw.DrawDefault)
                {
                    if (_owner.View == View.Details)
                    {
                        PaintOwnerDrawnSubItems(graphics, index, item, parts, states);
                    }

                    return;
                }
            }

            bool shown = selected && (focus || !_owner.HideSelection);
            Rectangle highlight = _owner.View == View.Details && _owner.FullRowSelect
                ? parts.Bounds
                : _owner.View == View.Tile ? parts.Bounds : parts.Text;
            Color? selection = shown ? focus ? SystemColors.Highlight : SystemColors.ControlLight : null;
            if (_owner.View == View.Details)
            {
                PaintItemBackground(graphics, item, 0, GetFirstCell(parts));
            }
            else
            {
                PaintItemBackground(graphics, item, 0, parts.Text);
            }

            if (selection is { } color && !(_owner.View == View.Details && _owner.FullRowSelect))
            {
                using SolidBrush brush = new(color);
                graphics.FillRectangle(brush, highlight);
            }
            else if (selection is { } row)
            {
                // The other columns paint their own background first, so the highlight goes over all of them.
                for (int column = 1; column < _columnWidths.Count; column++)
                {
                    PaintItemBackground(graphics, item, column, GetSubItemCell(parts.Bounds, column));
                }

                using SolidBrush brush = new(row);
                graphics.FillRectangle(brush, parts.Bounds);
            }

            PaintImages(graphics, index, item, parts, shown && focus);
            PaintText(graphics, index, item, parts, shown, focus);
            if (_owner.View == View.Details)
            {
                for (int column = 1; column < _columnWidths.Count; column++)
                {
                    PaintSubItem(graphics, item, column, GetSubItemCell(parts.Bounds, column), shown && _owner.FullRowSelect, focus);
                }
            }

            if (_focused == index && focus && _owner.ShowFocusCues)
            {
                ControlPaint.DrawFocusRectangle(graphics, highlight);
            }
        }

        private Rectangle GetFirstCell(Parts parts)
            => _columnWidths.Count > 0 ? GetSubItemCell(parts.Bounds, 0) : parts.Bounds;

        private static void Isolate(Graphics graphics, Action draw)
        {
            // An owner's drawing must not leave its clip or transform for the next item.
            GraphicsState state = graphics.Save();
            try
            {
                draw();
            }
            finally
            {
                graphics.Restore(state);
            }
        }

        private void PaintOwnerDrawnSubItems(Graphics graphics, int index, ListViewItem item, Parts parts, ListViewItemStates states)
        {
            foreach (int column in _columnOrder)
            {
                if (column >= item.SubItems.Count || _owner._columnHeaders is not { } headers || column >= headers.Length)
                {
                    continue;
                }

                Rectangle cell = GetSubItemCell(parts.Bounds, column);
                DrawListViewSubItemEventArgs draw = new(graphics, cell, item, item.SubItems[column], index, column, headers[column], states);
                Isolate(graphics, () => _owner.OnDrawSubItem(draw));
                if (index >= Count)
                {
                    return;
                }

                if (!draw.DrawDefault)
                {
                    continue;
                }

                bool focus = HasInputFocus;
                bool shown = IsSelected(index) && (focus || !_owner.HideSelection);
                if (column == 0)
                {
                    PaintItemBackground(graphics, item, 0, cell);
                    if (shown)
                    {
                        using SolidBrush brush = new(focus ? SystemColors.Highlight : SystemColors.ControlLight);
                        graphics.FillRectangle(brush, _owner.FullRowSelect ? cell : parts.Text);
                    }

                    PaintImages(graphics, index, item, parts, shown && focus);
                    PaintText(graphics, index, item, parts, shown, focus);
                }
                else
                {
                    if (shown && _owner.FullRowSelect)
                    {
                        using SolidBrush brush = new(focus ? SystemColors.Highlight : SystemColors.ControlLight);
                        graphics.FillRectangle(brush, cell);
                    }

                    PaintSubItem(graphics, item, column, cell, shown && _owner.FullRowSelect, focus);
                }
            }
        }

        private void PaintItemBackground(Graphics graphics, ListViewItem item, int column, Rectangle bounds)
        {
            Color color = column == 0 || item.UseItemStyleForSubItems || column >= item.SubItems.Count
                ? item.BackColor
                : item.SubItems[column].BackColor;
            if (_owner.Enabled && !color.IsEmpty && color != _owner.BackColor
                && (column == 0 || item.UseItemStyleForSubItems || column < item.SubItems.Count))
            {
                using SolidBrush brush = new(color);
                graphics.FillRectangle(brush, bounds);
            }
        }

        private Color GetTextColor(Color color, bool highlighted, bool focus)
            => !_owner.Enabled ? SystemColors.GrayText
                : highlighted ? focus ? SystemColors.HighlightText : SystemColors.ControlText
                : color.IsEmpty ? _owner.ForeColor : color;

        private void PaintImages(Graphics graphics, int index, ListViewItem item, Parts parts, bool highlighted)
        {
            if (!parts.State.IsEmpty)
            {
                int state = Virtual
                    ? (int)(item.RawStateImageIndex & StateImage) >> 12
                    : (int)(_rows[index].State & StateImage) >> 12;
                if (_owner.StateImageList is { Images.Count: > 0 } images)
                {
                    if (state > 0 && state <= images.Images.Count)
                    {
                        images.Draw(graphics, parts.State.X, parts.State.Y, state - 1);
                    }
                }
                else if (state > 0 || (Virtual && _owner.CheckBoxes))
                {
                    PaintCheckBox(graphics, parts.State, state > 1);
                }
            }

            ImageList? list = _owner.View is View.LargeIcon or View.Tile ? _owner.LargeImageList : _owner.SmallImageList;
            int image = item.ImageIndexer.ActualIndex;
            if (list is not null && image >= 0 && image < list.Images.Count && parts.Icon.Width > 0)
            {
                Region? clip = null;
                if (_owner.View == View.Details)
                {
                    clip = graphics.Clip;
                    graphics.SetClip(GetFirstCell(parts), CombineMode.Intersect);
                }

                list.Draw(graphics, parts.Icon.X, parts.Icon.Y, parts.Icon.Width, parts.Icon.Height, image);
                if (highlighted && _owner.View is View.LargeIcon)
                {
                    using SolidBrush tint = new(Color.FromArgb(80, SystemColors.Highlight));
                    graphics.FillRectangle(tint, parts.Icon);
                }

                if (clip is not null)
                {
                    graphics.Clip = clip;
                    clip.Dispose();
                }
            }
        }

        private void PaintCheckBox(Graphics graphics, Rectangle bounds, bool isChecked)
        {
            graphics.FillRectangle(_owner.Enabled ? SystemBrushes.Window : SystemBrushes.Control, bounds);
            using Pen border = new(_owner.Enabled ? SystemColors.ControlDarkDark : SystemColors.GrayText);
            graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            if (!isChecked)
            {
                return;
            }

            SmoothingMode smoothing = graphics.SmoothingMode;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using Pen check = new(_owner.Enabled ? SystemColors.WindowText : SystemColors.GrayText, 2);
            float unit = bounds.Width / 13f;
            graphics.DrawLines(check,
            [
                new PointF(bounds.X + (3 * unit), bounds.Y + (6.5f * unit)),
                new PointF(bounds.X + (5.5f * unit), bounds.Y + (9 * unit)),
                new PointF(bounds.X + (10 * unit), bounds.Y + (3.5f * unit))
            ]);
            graphics.SmoothingMode = smoothing;
        }

        private void PaintText(Graphics graphics, int index, ListViewItem item, Parts parts, bool highlighted, bool focus)
        {
            if (_editIndex == index)
            {
                return;
            }

            bool hot = _hot == index && _owner.HotTracking;
            Font font = item.Font;
            Font? underlined = hot ? new Font(font, font.Style | FontStyle.Underline) : null;
            try
            {
                Color color = hot && !highlighted ? SystemColors.HotTrack : GetTextColor(item.ForeColor, highlighted, focus);
                Rectangle text = parts.Text;
                switch (_owner.View)
                {
                    case View.LargeIcon:
                        bool wrapped = text.Height > (_owner.FontHeight * 3) / 2;
                        TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis
                            | TextFormatFlags.HorizontalCenter
                            | (wrapped ? TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl : TextFormatFlags.SingleLine);
                        TextRenderer.DrawText(graphics, item.Text, underlined ?? font, text, color, Direction(flags));
                        break;
                    case View.Tile:
                        int lines = Math.Max(1, Math.Min(_columnWidths.Count, (parts.Bounds.Height - (CellPadding * 2)) / _owner.FontHeight));
                        lines = Math.Min(lines, item.SubItems.Count);
                        int top = parts.Bounds.Top + ((parts.Bounds.Height - (lines * _owner.FontHeight)) / 2);
                        for (int i = 0; i < lines; i++)
                        {
                            Rectangle line = new(text.Left, top + (i * _owner.FontHeight), text.Width, _owner.FontHeight);
                            Color lineColor = i == 0 ? color
                                : highlighted ? GetTextColor(default, highlighted, focus)
                                : !item.UseItemStyleForSubItems ? GetTextColor(item.SubItems[i].ForeColor, highlighted, focus)
                                : _owner.Enabled ? SystemColors.GrayText : color;
                            TextRenderer.DrawText(graphics, item.SubItems[i].Text, i == 0 ? underlined ?? font : GetSubItemFont(item, i),
                                line, lineColor, Direction(LineFlags));
                        }

                        break;
                    default:
                        Rectangle label = Rectangle.FromLTRB(parts.Label.Left + 2, text.Top, Math.Max(parts.Label.Left + 2, parts.Label.Right - 1), text.Bottom);
                        TextRenderer.DrawText(graphics, item.Text, underlined ?? font, label, color, Direction(LineFlags));
                        break;
                }
            }
            finally
            {
                underlined?.Dispose();
            }
        }

        private TextFormatFlags Direction(TextFormatFlags flags)
            => _owner.RightToLeft == RightToLeft.Yes ? flags | TextFormatFlags.RightToLeft : flags;

        private void PaintSubItem(Graphics graphics, ListViewItem item, int column, Rectangle cell, bool highlighted, bool focus)
        {
            if (!highlighted)
            {
                PaintItemBackground(graphics, item, column, cell);
            }

            if (column >= item.SubItems.Count || cell.Width <= CellPadding * 2)
            {
                return;
            }

            ListViewItem.ListViewSubItem subItem = item.SubItems[column];
            Color color = item.UseItemStyleForSubItems ? item.ForeColor : subItem.ForeColor;
            Rectangle text = new(cell.Left + CellPadding + 2, cell.Top, cell.Width - (CellPadding * 2) - 2, cell.Height);
            TextRenderer.DrawText(graphics, subItem.Text, GetSubItemFont(item, column), text,
                GetTextColor(color, highlighted, focus), Direction(LineFlags | GetAlignment(column)));
        }

        private TextFormatFlags GetAlignment(int column)
            => _owner._columnHeaders is { } headers && column < headers.Length
                ? headers[column].TextAlign switch
                {
                    HorizontalAlignment.Right => TextFormatFlags.Right,
                    HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
                    _ => TextFormatFlags.Left
                }
                : TextFormatFlags.Left;

        private void PaintGroup(Graphics graphics, Block block)
        {
            Rectangle bounds = ToClient(new Rectangle(0, block.Top, 0, block.HeaderHeight));
            bounds.X = 0;
            bounds.Width = Viewport.Width;
            Color color = _owner.Enabled ? SystemColors.HotTrack : SystemColors.GrayText;
            ListViewGroup? source = block.Source;
            Rectangle chevron = GetChevronBounds(block);
            Rectangle link = GetTaskLinkBounds(block);
            int left = CellPadding * 2;
            if (_owner.GroupImageList is { } images && source is not null
                && source.ImageIndexer.ActualIndex is >= 0 and int image && image < images.Images.Count)
            {
                images.Draw(graphics, left, bounds.Top + ((bounds.Height - images.ImageSize.Height) / 2), image);
                left += images.ImageSize.Width + CellPadding;
            }

            int right = (link.IsEmpty ? chevron.IsEmpty ? bounds.Right : chevron.Left : link.Left) - CellPadding;
            Rectangle text = new(left, bounds.Top + CellPadding, Math.Max(0, right - left), _owner.FontHeight);
            using (Font bold = new(_owner.Font, _owner.Font.Style | FontStyle.Bold))
            {
                TextRenderer.DrawText(graphics, source?.Header, bold, text, color,
                    Direction(LineFlags | GetGroupAlignment(source?.HeaderAlignment)));
            }

            if (!string.IsNullOrEmpty(source?.Subtitle))
            {
                text.Offset(0, _owner.FontHeight);
                TextRenderer.DrawText(graphics, source.Subtitle, _owner.Font, text, SystemColors.GrayText, Direction(LineFlags));
            }

            if (!link.IsEmpty)
            {
                using Font underlined = new(_owner.Font, _owner.Font.Style | FontStyle.Underline);
                TextRenderer.DrawText(graphics, source!.TaskLink, underlined, link, color, LineFlags);
            }

            using (Pen line = new(Color.FromArgb(110, color)))
            {
                graphics.DrawLine(line, CellPadding, bounds.Bottom - 3, bounds.Right - CellPadding, bounds.Bottom - 3);
            }

            if (!chevron.IsEmpty)
            {
                int x = chevron.Left + (chevron.Width / 2), y = chevron.Top + (chevron.Height / 2);
                int tip = block.IsCollapsed ? 2 : -2;
                using Pen pen = new(color, 1.5f);
                graphics.DrawLines(pen, [new Point(x - 4, y - tip), new Point(x, y + tip), new Point(x + 4, y - tip)]);
            }

            if (GetGroupFooterHeight(block) is > 0 and int footer)
            {
                Rectangle area = new(CellPadding * 2, ToClient(new Rectangle(0, block.Top + block.Height - footer, 0, 0)).Top,
                    Math.Max(0, bounds.Width - (CellPadding * 4)), footer);
                TextRenderer.DrawText(graphics, source!.Footer, _owner.Font, area, SystemColors.GrayText,
                    Direction(LineFlags | GetGroupAlignment(source.FooterAlignment)));
            }
        }

        private static TextFormatFlags GetGroupAlignment(HorizontalAlignment? alignment) => alignment switch
        {
            HorizontalAlignment.Right => TextFormatFlags.Right,
            HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left
        };

        private void PaintGridLines(Graphics graphics, Rectangle viewport)
        {
            if (!_owner.GridLines || _owner.View != View.Details)
            {
                return;
            }

            int x = -_scroll.X;
            foreach (int column in _columnOrder)
            {
                x += _columnWidths[column];
                graphics.DrawLine(SystemPens.ControlLight, x - 1, viewport.Top, x - 1, viewport.Bottom);
            }

            if (!IsGrouped)
            {
                // The lines go on below the last item.
                for (int y = viewport.Top + _cell.Height - 1 - (_scroll.Y % _cell.Height); y < viewport.Bottom; y += _cell.Height)
                {
                    graphics.DrawLine(SystemPens.ControlLight, viewport.Left, y, viewport.Right, y);
                }
            }
        }

        private void PaintHeader(Graphics graphics, Rectangle clip)
        {
            Rectangle header = HeaderBounds;
            header.Width = _owner.ClientSize.Width;
            if (header.Height == 0 || !header.IntersectsWith(clip) || _owner._columnHeaders is not { } columns)
            {
                return;
            }

            GraphicsState state = graphics.Save();
            try
            {
                graphics.SetClip(header, CombineMode.Intersect);
                graphics.FillRectangle(SystemBrushes.Control, header);
                int x = -_scroll.X;
                foreach (int column in _columnOrder)
                {
                    if (column >= columns.Length || column >= _columnWidths.Count)
                    {
                        break;
                    }

                    Rectangle cell = new(x, header.Top, _columnWidths[column], header.Height);
                    x = cell.Right;
                    if (!cell.IntersectsWith(header))
                    {
                        continue;
                    }

                    bool pressed = _press == Press.HeaderClick && _pressColumn == column && _pressInside;
                    if (_owner.OwnerDraw)
                    {
                        DrawListViewColumnHeaderEventArgs draw = new(graphics, cell, column, columns[column],
                            pressed ? ListViewItemStates.Selected : 0, SystemColors.ControlText, SystemColors.Control, _owner.Font);
                        Isolate(graphics, () => _owner.OnDrawColumnHeader(draw));
                        if (!draw.DrawDefault)
                        {
                            continue;
                        }
                    }

                    PaintColumnHeader(graphics, columns[column], cell, pressed);
                }

                graphics.DrawLine(SystemPens.ControlDark, header.Left, header.Bottom - 1, header.Right, header.Bottom - 1);
                if (_press == Press.HeaderDrag)
                {
                    int target = -_scroll.X + _columnOrder.Take(_dropOrder).Sum(column => _columnWidths[column]);
                    graphics.FillRectangle(SystemBrushes.Highlight, target - 1, header.Top, 3, header.Height);
                }
            }
            finally
            {
                graphics.Restore(state);
            }
        }

        private void PaintColumnHeader(Graphics graphics, ColumnHeader column, Rectangle cell, bool pressed)
        {
            if (pressed)
            {
                graphics.FillRectangle(SystemBrushes.ControlLight, cell);
            }

            graphics.DrawLine(SystemPens.ControlDark, cell.Right - 1, cell.Top + 3, cell.Right - 1, cell.Bottom - 5);
            Rectangle text = new(cell.Left + CellPadding + 2, cell.Top, Math.Max(0, cell.Width - (CellPadding * 2) - 3), cell.Height - 1);
            int image = column.ActualImageIndex_Internal;
            if (_owner.SmallImageList is { } images && image >= 0 && image < images.Images.Count)
            {
                images.Draw(graphics, text.Left, cell.Top + ((cell.Height - images.ImageSize.Height) / 2), image);
                int used = images.ImageSize.Width + ImageGap;
                text = new Rectangle(text.Left + used, text.Top, Math.Max(0, text.Width - used), text.Height);
            }

            if (text.Width > 0)
            {
                TextRenderer.DrawText(graphics, column.Text, _owner.Font, text,
                    _owner.Enabled ? SystemColors.ControlText : SystemColors.GrayText, Direction(LineFlags | GetAlignment(column.Index)));
            }
        }

        private Rectangle VerticalBarBounds
            => _hasVerticalBar ? new Rectangle(Viewport.Right, Viewport.Top, BarSize, Viewport.Height) : Rectangle.Empty;

        private Rectangle HorizontalBarBounds
            => _hasHorizontalBar ? new Rectangle(0, Viewport.Bottom, Viewport.Width, BarSize) : Rectangle.Empty;

        /// <summary>
        ///  The thumb of a scroll bar, along the bar's own axis.
        /// </summary>
        private (int Start, int Length) GetThumb(bool vertical)
        {
            Rectangle viewport = Viewport;
            int track = vertical ? viewport.Height : viewport.Width;
            int content = vertical ? _content.Height : _content.Width;
            int maximum = vertical ? MaximumScroll.Y : MaximumScroll.X;
            int position = vertical ? _scroll.Y : _scroll.X;
            int length = Math.Min(track, Math.Max(20, (int)((long)track * track / Math.Max(1, content))));
            return (maximum == 0 ? 0 : (int)((long)(track - length) * position / maximum), length);
        }

        private Rectangle GetThumbBounds(bool vertical)
        {
            Rectangle bar = vertical ? VerticalBarBounds : HorizontalBarBounds;
            if (bar.IsEmpty)
            {
                return bar;
            }

            (int start, int length) = GetThumb(vertical);
            return vertical
                ? new Rectangle(bar.Left, bar.Top + start, bar.Width, length)
                : new Rectangle(bar.Left + start, bar.Top, length, bar.Height);
        }

        private void PaintScrollBars(Graphics graphics)
        {
            if (_hasVerticalBar)
            {
                PaintScrollBar(graphics, VerticalBarBounds, GetThumbBounds(vertical: true), _press == Press.VerticalThumb);
            }

            if (_hasHorizontalBar)
            {
                PaintScrollBar(graphics, HorizontalBarBounds, GetThumbBounds(vertical: false), _press == Press.HorizontalThumb);
            }

            if (_hasVerticalBar && _hasHorizontalBar)
            {
                graphics.FillRectangle(SystemBrushes.Control, new Rectangle(VerticalBarBounds.Left, HorizontalBarBounds.Top, BarSize, BarSize));
            }
        }

        private static void PaintScrollBar(Graphics graphics, Rectangle bar, Rectangle thumb, bool pressed)
        {
            graphics.FillRectangle(SystemBrushes.Control, bar);
            thumb.Inflate(-3, -3);
            if (thumb.Width > 0 && thumb.Height > 0)
            {
                graphics.FillRectangle(pressed ? SystemBrushes.ControlDarkDark : SystemBrushes.ControlDark, thumb);
            }
        }
    }
}
#endif
