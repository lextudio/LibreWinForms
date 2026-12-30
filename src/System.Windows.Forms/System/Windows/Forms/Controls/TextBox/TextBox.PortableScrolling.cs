// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class TextBox : IPortableScrollView
{
    private enum PortableBar { None, Vertical, Horizontal }

    // The bar that was pressed, and where the pointer holds its thumb; null when it does not hold it.
    private PortableBar _portablePressedBar;
    private float? _portableThumbOffset;
    private int _portableWheelRemainder;

    // New text shows its end also without the focus, as EM_REPLACESEL does in the native control.
    private bool _portableRevealCaret;

    private bool HasPortableVerticalBar => Multiline && (_scrollBars & ScrollBars.Vertical) != 0;

    private bool HasPortableHorizontalBar => Multiline && !WordWrap && (_scrollBars & ScrollBars.Horizontal) != 0;

    /// <summary>The place inside the border, which the bars share with the text. A bar is there also with nothing to scroll.</summary>
    private Rectangle PortableBarArea
    {
        get
        {
            Rectangle area = PortableClientRectangle;
            if (BorderStyle == BorderStyle.FixedSingle)
            {
                area.Inflate(-SystemInformation.BorderSize.Width, -SystemInformation.BorderSize.Height);
            }

            return new Rectangle(area.Location, new Size(Math.Max(0, area.Width), Math.Max(0, area.Height)));
        }
    }

    private Rectangle PortableVerticalBarBounds
    {
        get
        {
            Rectangle area = PortableBarArea;
            int width = HasPortableVerticalBar ? Math.Min(SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi), area.Width) : 0;
            int other = HasPortableHorizontalBar ? SystemInformation.GetHorizontalScrollBarHeightForDpi(DeviceDpi) : 0;
            return new Rectangle(RightToLeft == RightToLeft.Yes ? area.Left : area.Right - width, area.Top,
                width, Math.Max(0, area.Height - other));
        }
    }

    private Rectangle PortableHorizontalBarBounds
    {
        get
        {
            Rectangle area = PortableBarArea;
            int height = HasPortableHorizontalBar ? Math.Min(SystemInformation.GetHorizontalScrollBarHeightForDpi(DeviceDpi), area.Height) : 0;
            int other = PortableVerticalBarBounds.Width;
            return new Rectangle(area.Left + (RightToLeft == RightToLeft.Yes ? other : 0), area.Bottom - height,
                Math.Max(0, area.Width - other), height);
        }
    }

    private Rectangle PortableTextViewport
    {
        get
        {
            Rectangle viewport = PortableEditFrame.GetTextViewport(PortableClientRectangle, BorderStyle);
            int width = PortableVerticalBarBounds.Width;
            return new Rectangle(viewport.X + (RightToLeft == RightToLeft.Yes ? width : 0), viewport.Y,
                Math.Max(0, viewport.Width - width), Math.Max(0, viewport.Height - PortableHorizontalBarBounds.Height));
        }
    }

    /// <summary>How far the text can scroll, and the height of a line.</summary>
    private (SizeF Range, float Line) GetPortableScrollRange(ILibreTextLayout? layout)
    {
        if (!Multiline || layout is null || TextLength == 0)
        {
            return (SizeF.Empty, FontHeight);
        }

        // An empty last line has a caret but may have no part in the size of the text.
        LibreTextCaret end = GetPortableNearestCaret(layout, TextLength);
        Rectangle viewport = PortableTextViewport;
        float height = Math.Max(layout.ContentSize.Height, end.Position.Y + end.Height) - viewport.Height;
        float width = WordWrap ? 0 : layout.ContentSize.Width + SystemInformation.CaretWidth - viewport.Width;
        return (new SizeF(Math.Max(0, width), Math.Max(0, height)), Math.Max(1f, end.Height));
    }

    private static LibreTextCaret GetPortableNearestCaret(ILibreTextLayout layout, int position)
        => GetPortableEditInteraction(layout) is { } edit ? edit.GetEditCaret(position, false) : layout.GetCaret(position);

    PointF? IPortableScrollView.PortableScrollPosition
    {
        get => IsDisposed || !IsHandleCreated ? null : _portableTextScroll;
        set => SetPortableScroll(value.GetValueOrDefault());
    }

    private void SetPortableScroll(PointF scroll)
    {
        SizeF range = GetPortableScrollRange(GetPortableInputLayout()).Range;
        // A layout made for this question must not pull the text back to the caret.
        _portableEnsureCaretVisible = false;
        _portableRevealCaret = false;
        PointF next = new(Math.Clamp(scroll.X, 0, range.Width), Math.Clamp(scroll.Y, 0, range.Height));
        if (next != _portableTextScroll)
        {
            _portableTextScroll = next;
            Invalidate();
        }
    }

    // As EM_SETSEL in the native control: only ScrollToCaret shows a caret that the program has moved.
    private protected override void SelectFromProgram(int start, int length, int textLength)
    {
        bool ensureCaretVisible = _portableEnsureCaretVisible || !Multiline;
        base.SelectFromProgram(start, length, textLength);
        _portableEnsureCaretVisible = ensureCaretVisible;
    }

    private protected override void RevealPortableText(bool atCaret)
    {
        if (!Multiline)
        {
            return;
        }

        _portableRevealCaret = atCaret;
        if (!atCaret)
        {
            _portableTextScroll = PointF.Empty;
        }

        Invalidate();
    }

    /// <summary>Applies what changed since the last frame: new text at the caret, or less text than was scrolled.</summary>
    private void UpdatePortableScroll(ILibreTextLayout layout)
    {
        if (!Multiline)
        {
            return;
        }

        if (_portableRevealCaret)
        {
            _portableRevealCaret = false;
            EnsurePortableCaretVisible(GetPortableNearestCaret(layout, PortableSelectionActiveEnd), Math.Max(1, SystemInformation.CaretWidth));
        }

        _portableTextScroll.Y = Math.Clamp(_portableTextScroll.Y, 0, GetPortableScrollRange(layout).Range.Height);
    }

    // ---- Bars

    private (float Start, float Length) GetPortableThumb(PortableBar bar, SizeF range) => bar == PortableBar.Vertical
        ? PortableInnerScrollBar.GetThumb(PortableVerticalBarBounds, vertical: true, PortableTextViewport.Height, range.Height,
            Math.Clamp(_portableTextScroll.Y, 0, range.Height))
        : PortableInnerScrollBar.GetThumb(PortableHorizontalBarBounds, vertical: false, PortableTextViewport.Width, range.Width,
            Math.Clamp(_portableTextScroll.X, 0, range.Width));

    private void PaintPortableScrollBars(Graphics graphics)
    {
        Rectangle vertical = PortableVerticalBarBounds, horizontal = PortableHorizontalBarBounds;
        if (vertical.Width <= 0 && horizontal.Height <= 0)
        {
            return;
        }

        SizeF range = GetPortableScrollRange(_portableTextLayout).Range;
        PortableInnerScrollBar.Paint(graphics, vertical, vertical: true, GetPortableThumb(PortableBar.Vertical, range), Enabled);
        PortableInnerScrollBar.Paint(graphics, horizontal, vertical: false, GetPortableThumb(PortableBar.Horizontal, range), Enabled);
        if (vertical.Width > 0 && horizontal.Height > 0)
        {
            graphics.FillRectangle(SystemBrushes.Control, vertical.X, horizontal.Y, vertical.Width, horizontal.Height);
        }
    }

    private PortableBar HitPortableBar(Point location)
        => PortableVerticalBarBounds.Contains(location) ? PortableBar.Vertical
            : PortableHorizontalBarBounds.Contains(location) ? PortableBar.Horizontal : PortableBar.None;

    /// <summary>Holds the thumb, or moves by one line on an arrow and by one page beside the thumb.</summary>
    private bool PressPortableScrollBar(MouseEventArgs e)
    {
        PortableBar bar = HitPortableBar(e.Location);
        if (bar == PortableBar.None)
        {
            return false;
        }

        // On Windows the bars are outside the client area: a press on them is not a click on the text.
        _portablePressedBar = bar;
        _portableEnsureCaretVisible = false;
        SetState(States.ValidationCancelled, true);
        (SizeF range, float line) = GetPortableScrollRange(GetPortableInputLayout());
        (float start, float length) = GetPortableThumb(bar, range);
        if (e.Button != MouseButtons.Left || length == 0)
        {
            return true;
        }

        bool vertical = bar == PortableBar.Vertical;
        Rectangle bounds = vertical ? PortableVerticalBarBounds : PortableHorizontalBarBounds;
        float position = vertical ? e.Y - bounds.Y : e.X - bounds.X;
        if (position >= start && position < start + length)
        {
            _portableThumbOffset = position - start;
            return true;
        }

        int arrow = PortableInnerScrollBar.HitArrow(bounds, vertical, position);
        float step = arrow != 0 ? arrow * line
            : (position < start ? -1 : 1) * Math.Max(line, (vertical ? PortableTextViewport.Height : PortableTextViewport.Width) - line);
        SetPortableScroll(vertical
            ? _portableTextScroll with { Y = _portableTextScroll.Y + step }
            : _portableTextScroll with { X = _portableTextScroll.X + step });
        return true;
    }

    private void DragPortableThumb(Point location)
    {
        bool vertical = _portablePressedBar == PortableBar.Vertical;
        Rectangle bar = vertical ? PortableVerticalBarBounds : PortableHorizontalBarBounds;
        SizeF range = GetPortableScrollRange(GetPortableInputLayout()).Range;
        float length = GetPortableThumb(_portablePressedBar, range).Length;
        float room = PortableInnerScrollBar.GetTrack(bar, vertical) - length;
        if (_portableThumbOffset is not { } offset || length <= 0 || room <= 0)
        {
            return;
        }

        float start = (vertical ? location.Y - bar.Y : location.X - bar.X) - offset - PortableInnerScrollBar.GetArrow(bar, vertical);
        SetPortableScroll(vertical
            ? _portableTextScroll with { Y = start / room * range.Height }
            : _portableTextScroll with { X = start / room * range.Width });
    }

    private void ReleasePortableScrollBar()
    {
        _portablePressedBar = PortableBar.None;
        _portableThumbOffset = null;
    }

    internal override void InvokePortableMouseDown(MouseEventArgs e)
    {
        if (_portablePressedBar == PortableBar.None)
        {
            base.InvokePortableMouseDown(e);
        }
    }

    internal override Cursor PortableCursor
        => (HasPortableVerticalBar || HasPortableHorizontalBar) && IsHandleCreated
            && HitPortableBar(PointToClient(MousePosition)) != PortableBar.None ? Cursors.Arrow : base.PortableCursor;

    // ---- Wheel and trackpad

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        // The native edit control listens to the wheel only with a vertical bar.
        if (!HasPortableVerticalBar || !IsHandleCreated || e is HandledMouseEventArgs { Handled: true })
        {
            return;
        }

        (SizeF range, float line) = GetPortableScrollRange(GetPortableInputLayout());
        if (range.Height <= 0)
        {
            // Nothing to scroll here, so let a parent have it.
            return;
        }

        int total = _portableWheelRemainder + e.Delta;
        int detents = total / SystemInformation.MouseWheelScrollDelta;
        _portableWheelRemainder = total % SystemInformation.MouseWheelScrollDelta;
        int lines = SystemInformation.MouseWheelScrollLines;
        float step = lines < 0 ? PortableTextViewport.Height : lines * line;
        SetPortableScroll(_portableTextScroll with { Y = _portableTextScroll.Y - detents * step });
        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }
    }

    internal override PortableScrollFrame? CapturePortableScrollFrame(in LibreNativeScrollMetadata scroll,
        in PortablePointerDispatchContext dispatch)
    {
        if (!dispatch.IsCurrent || !(HasPortableVerticalBar || HasPortableHorizontalBar))
        {
            return null;
        }

        (SizeF range, float line) = GetPortableScrollRange(GetPortableInputLayout());
        range = new SizeF(HasPortableHorizontalBar ? range.Width : 0, HasPortableVerticalBar ? range.Height : 0);
        bool consumes = (scroll.Y != 0 && range.Height > 0) || (scroll.X != 0 && range.Width > 0);
        return consumes || (scroll.X == 0 && scroll.Y == 0 && range != SizeF.Empty)
            ? new PortableViewScrollFrame(this, _portableTextScroll, range, line)
            : null;
    }
}
#endif
