// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

/// <summary>
///  Portable TabControl state. On Windows the control wraps comctl32's tab control and asks it
///  (TCM_GETCURSEL, TCM_GETITEMRECT, TCM_ADJUSTRECT, ...) for its selection and geometry. A
///  portable handle has no USER32 window behind it, so the selection lives in the managed
///  <see cref="_selectedIndex"/> field and the geometry below reproduces comctl32's default single
///  row layout: a strip of tab headers along <see cref="Alignment"/>, the page area inset from it.
/// </summary>
public partial class TabControl
{
    // comctl32 insets the page area this far from the control's other three edges.
    private const int PortablePageInset = 4;

    // First header's offset along the strip.
    private const int PortableFirstTabOffset = 2;

    private bool IsPortableVertical => Alignment is TabAlignment.Left or TabAlignment.Right;

    // A header lies this far from the edge of the control and from the page; the selected one grows over it.
    private int PortableTabEdge => Appearance == TabAppearance.Normal ? 2 : 0;

    /// <summary>The headers' size across <see cref="Alignment"/>, for Segoe UI 9 (15 pixels high) 20 as with comctl32.</summary>
    private int GetPortableTabHeight()
        => ShouldSerializeItemSize() && _itemSize.Height > 0
            ? _itemSize.Height
            : Appearance == TabAppearance.Normal
                ? TextRenderer.MeasureText("0", Font, TextRenderer.MaxSize, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Height + (2 * _padding.Y) - 1
                : FontHeight + (2 * _padding.Y);

    /// <summary>The strip's thickness across <see cref="Alignment"/>, up to the edge of the page.</summary>
    private int GetPortableTabStripThickness() => PortableTabEdge + GetPortableTabHeight();

    // The least header of comctl32 is six average characters wide, besides the padding.
    private const string PortableTabSample = "abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private (Font? Font, int Width) _portableLeastTabText;

    private int GetPortableLeastTabTextWidth()
    {
        if (!ReferenceEquals(_portableLeastTabText.Font, Font))
        {
            double average = MeasurePortableTabText(PortableTabSample) / (double)PortableTabSample.Length;
            _portableLeastTabText = (Font, 6 * (int)Math.Round(average));
        }

        return _portableLeastTabText.Width;
    }

    private int MeasurePortableTabText(string? text) => string.IsNullOrEmpty(text)
        ? 0
        : TextRenderer.MeasureText(text, Font, TextRenderer.MaxSize, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;

    private int GetPortableTabLength(int index)
    {
        if (SizeMode == TabSizeMode.Fixed && ShouldSerializeItemSize() && _itemSize.Width > 0)
        {
            return _itemSize.Width;
        }

        TabPage page = _tabPages[index];
        int length = MeasurePortableTabText(page.Text) + (2 * _padding.X);
        if (_imageList is not null && page.ImageIndexer.ActualIndex >= 0)
        {
            length += _imageList.ImageSize.Width + _padding.X;
        }

        return Math.Max(length, GetPortableLeastTabTextWidth() + (2 * _padding.X));
    }

    /// <summary>comctl32 selects the first item inserted into an empty, created control.</summary>
    private void SelectPortableFirstInsertedTab(int index)
    {
        if (IsHandleCreated && _selectedIndex == -1 && index >= 0)
        {
            _selectedIndex = index;
        }
    }

    /// <summary>The header rectangle of tab <paramref name="index"/> (TCM_GETITEMRECT).</summary>
    private RECT GetPortableTabRect(int index)
    {
        int edge = PortableTabEdge;
        int thickness = GetPortableTabHeight();
        int offset = PortableFirstTabOffset;
        for (int i = 0; i < index; i++)
        {
            offset += GetPortableTabLength(i);
        }

        int length = GetPortableTabLength(index);
        Size size = ClientSize;
        Rectangle bounds = Alignment switch
        {
            TabAlignment.Bottom => new Rectangle(offset, size.Height - edge - thickness, length, thickness),
            TabAlignment.Left => new Rectangle(edge, offset, thickness, length),
            TabAlignment.Right => new Rectangle(size.Width - edge - thickness, offset, thickness, length),
            _ => new Rectangle(offset, edge, length, thickness),
        };

        return bounds;
    }

    /// <summary>The page area (TCM_ADJUSTRECT with fLarger = FALSE), in client coordinates.</summary>
    private Rectangle GetPortableDisplayRectangle()
    {
        int strip = TabCount > 0 ? GetPortableTabStripThickness() + Math.Max(1, PortableTabEdge) : PortablePageInset;
        Size size = ClientSize;
        int acrossStrip = IsPortableVertical ? size.Width : size.Height;
        int alongStrip = IsPortableVertical ? size.Height : size.Width;
        int acrossLength = Math.Max(0, acrossStrip - strip - PortablePageInset);
        int alongLength = Math.Max(0, alongStrip - (2 * PortablePageInset));

        return Alignment switch
        {
            TabAlignment.Bottom => new Rectangle(PortablePageInset, PortablePageInset, alongLength, acrossLength),
            TabAlignment.Left => new Rectangle(strip, PortablePageInset, acrossLength, alongLength),
            TabAlignment.Right => new Rectangle(PortablePageInset, PortablePageInset, acrossLength, alongLength),
            _ => new Rectangle(PortablePageInset, strip, alongLength, acrossLength),
        };
    }

    private int _portableHotTab = -1;

    /// <summary>The header at a point in client coordinates, or -1.</summary>
    private int GetPortableTabAt(Point point)
    {
        for (int i = 0; i < TabCount; i++)
        {
            if (((Rectangle)GetPortableTabRect(i)).Contains(point))
            {
                return i;
            }
        }

        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (TabCount > 0)
        {
            Graphics graphics = e.Graphics;
            if (Appearance == TabAppearance.Normal)
            {
                PaintPortablePane(graphics);
            }

            int selected = SelectedIndex;
            for (int i = 0; i < TabCount; i++)
            {
                if (i != selected)
                {
                    PaintPortableTab(graphics, i, isSelected: false);
                }
            }

            // The selected header lies over its neighbors and over the edge of the page.
            if (selected >= 0 && selected < TabCount)
            {
                PaintPortableTab(graphics, selected, isSelected: true);
            }
        }

        base.OnPaint(e);
    }

    private void PaintPortablePane(Graphics graphics)
    {
        int strip = GetPortableTabStripThickness();
        Size size = ClientSize;
        Rectangle pane = Alignment switch
        {
            TabAlignment.Bottom => new(0, 0, size.Width, size.Height - strip),
            TabAlignment.Left => new(strip, 0, size.Width - strip, size.Height),
            TabAlignment.Right => new(0, 0, size.Width - strip, size.Height),
            _ => new(0, strip, size.Width, size.Height - strip),
        };
        if (pane.Width <= 0 || pane.Height <= 0)
        {
            return;
        }

        if (Application.RenderWithVisualStyles)
        {
            TabRenderer.DrawTabPage(graphics, pane);
        }
        else
        {
            ControlPaint.DrawBorder3D(graphics, pane, Border3DStyle.RaisedInner);
        }
    }

    private void PaintPortableTab(Graphics graphics, int index, bool isSelected)
    {
        Rectangle bounds = GetPortableTabRect(index);
        TabPage page = _tabPages[index];
        if (_drawMode == TabDrawMode.OwnerDrawFixed)
        {
            PaintPortableTabFace(graphics, bounds, index, isSelected);
            using DrawItemEventArgs draw = new(
                graphics,
                Font,
                bounds,
                index,
                isSelected ? DrawItemState.Selected : DrawItemState.None,
                ForeColor,
                BackColor);
            OnDrawItem(draw);
            return;
        }

        PaintPortableTabFace(graphics, bounds, index, isSelected);

        // Texts and pictures of the headers at the sides are turned: up at the left, down at the right.
        GraphicsState state = graphics.Save();
        try
        {
            graphics.TranslateTransform(bounds.X + (bounds.Width / 2f), bounds.Y + (bounds.Height / 2f));
            int length = IsPortableVertical ? bounds.Height : bounds.Width;
            int thickness = IsPortableVertical ? bounds.Width : bounds.Height;
            if (IsPortableVertical)
            {
                graphics.RotateTransform(Alignment == TabAlignment.Left ? -90 : 90);
            }

            // The selected header begins two pixels nearer to the edge.
            float shift = !isSelected || Appearance != TabAppearance.Normal ? 0 : Alignment == TabAlignment.Bottom ? 1 : -1;
            RectangleF content = new(-length / 2f, (-thickness / 2f) + shift, length, thickness);
            if (_imageList is not null && page.ImageIndexer.ActualIndex is >= 0 and int image && image < _imageList.Images.Count)
            {
                Size size = _imageList.ImageSize;
                using Image picture = _imageList.Images[image];
                graphics.DrawImage(picture, content.X + _padding.X, content.Y + ((thickness - size.Height) / 2), size.Width, size.Height);
                float used = _padding.X + size.Width;
                content = new(content.X + used, content.Y, Math.Max(0, content.Width - used), content.Height);
            }

            // The text begins after the padding, also in a header wider than it; one of a fixed size has it in the middle.
            if (SizeMode != TabSizeMode.Fixed)
            {
                content.Width = Math.Min(content.Width, MeasurePortableTabText(page.Text) + (2 * _padding.X));
            }

            using StringFormat format = new(StringFormatFlags.NoWrap)
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                HotkeyPrefix = System.Drawing.Text.HotkeyPrefix.Show
            };
            using SolidBrush brush = new(Enabled ? ForeColor : SystemColors.GrayText);
            graphics.DrawString(page.Text, Font, brush, content, format);
        }
        finally
        {
            graphics.Restore(state);
        }

        if (isSelected && Focused && ShowFocusCues)
        {
            ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(bounds, -3, -3));
        }
    }

    private void PaintPortableTabFace(Graphics graphics, Rectangle bounds, int index, bool isSelected)
    {
        bool isHot = index == _portableHotTab;
        if (Appearance != TabAppearance.Normal)
        {
            if (Application.RenderWithVisualStyles)
            {
                ButtonRenderer.DrawButton(graphics, bounds, !Enabled ? VisualStyles.PushButtonState.Disabled
                    : isSelected ? VisualStyles.PushButtonState.Pressed
                    : isHot ? VisualStyles.PushButtonState.Hot
                    : VisualStyles.PushButtonState.Normal);
            }
            else if (isSelected || Appearance == TabAppearance.Buttons)
            {
                ControlPaint.DrawButton(graphics, bounds, isSelected ? ButtonState.Pushed : ButtonState.Normal);
            }

            return;
        }

        // Everything is painted as at the top and then turned to its side.
        Size size = ClientSize;
        Rectangle top = Alignment switch
        {
            TabAlignment.Bottom => new(bounds.X, PortableTabEdge, bounds.Width, bounds.Height),
            TabAlignment.Left or TabAlignment.Right => new(bounds.Y, PortableTabEdge, bounds.Height, bounds.Width),
            _ => bounds,
        };
        top = isSelected
            ? Rectangle.FromLTRB(Math.Max(0, top.Left - 2), 0, top.Right + 2, top.Bottom + 1)
            : top;

        GraphicsState state = graphics.Save();
        try
        {
            using Matrix side = Alignment switch
            {
                TabAlignment.Bottom => new(1, 0, 0, -1, 0, size.Height),
                TabAlignment.Left => new(0, 1, 1, 0, 0, 0),
                TabAlignment.Right => new(0, 1, -1, 0, size.Width, 0),
                _ => new(),
            };
            graphics.MultiplyTransform(side);
            if (Application.RenderWithVisualStyles)
            {
                TabRenderer.DrawTabItem(graphics, top, !Enabled ? VisualStyles.TabItemState.Disabled
                    : isSelected ? VisualStyles.TabItemState.Selected
                    : isHot ? VisualStyles.TabItemState.Hot
                    : VisualStyles.TabItemState.Normal);
            }
            else
            {
                using SolidBrush brush = new(SystemColors.Control);
                graphics.FillRectangle(brush, top);
                ControlPaint.DrawBorder3D(graphics, top, Border3DStyle.RaisedInner, Border3DSide.Left | Border3DSide.Top | Border3DSide.Right);
            }
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (e.Button == MouseButtons.Left && Enabled && GetPortableTabAt(e.Location) is >= 0 and int index)
        {
            SelectedIndex = index;
        }

        return context.IsCurrent;
    }

    internal override bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        SetPortableHotTab(GetPortableTabAt(e.Location));
        return context.IsCurrent;
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        SetPortableHotTab(-1);
        base.OnMouseLeave(e);
    }

    private void SetPortableHotTab(int index)
    {
        if (index != _portableHotTab)
        {
            _portableHotTab = index;
            Invalidate();
        }
    }

    internal override bool ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (!Enabled || message.MsgInternal != PInvokeCore.WM_KEYDOWN || TabCount == 0)
        {
            return false;
        }

        int? next = (Keys)(int)message.WParamInternal switch
        {
            Keys.Left or Keys.Up => Math.Max(0, SelectedIndex - 1),
            Keys.Right or Keys.Down => Math.Min(TabCount - 1, SelectedIndex + 1),
            Keys.Home => 0,
            Keys.End => TabCount - 1,
            _ => null,
        };
        if (next is not { } index)
        {
            return false;
        }

        if (index != SelectedIndex)
        {
            SelectedIndex = index;
        }

        return true;
    }
}
#endif
