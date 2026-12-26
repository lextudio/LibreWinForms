// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class RichTextBox
{
    private enum PortablePointerMode { None, Select, SelectWords, VerticalBar, HorizontalBar }

    private PortablePointerMode _portablePointerMode;
    private PortablePointerDispatchContext _portablePointerPress;

    // The word where a selection by words began, or the distance from a thumb's start to the pointer.
    private (int Start, int End) _portableAnchorWord;
    private float _portableThumbOffset;
    private int _portableWheelRemainder;

    private float PortableLineHeight => Math.Max(1f, FontHeight * PortableZoom);

    // ---- Scroll bars

    /// <summary>A bar's thumb as a distance from the bar's start and a length.</summary>
    internal static (float Start, float Length) GetPortableThumb(int track, float visible, float range, float position)
    {
        if (range <= 0 || track <= 0)
        {
            return (0, 0);
        }

        float length = Math.Min(track, Math.Max(16, track * visible / (visible + range)));
        return ((track - length) * position / range, length);
    }

    private (float Start, float Length) GetPortableVerticalThumb()
        => GetPortableThumb(PortableVerticalBarBounds.Height, PortableViewport.Height, GetPortableScrollRange().Height, _portableScroll.Y);

    private (float Start, float Length) GetPortableHorizontalThumb()
        => GetPortableThumb(PortableHorizontalBarBounds.Width, PortableViewport.Width, GetPortableScrollRange().Width, _portableScroll.X);

    private void PaintPortableScrollBars(Graphics graphics)
    {
        Rectangle vertical = PortableVerticalBarBounds, horizontal = PortableHorizontalBarBounds;
        if (vertical.Width > 0)
        {
            graphics.FillRectangle(SystemBrushes.ScrollBar, vertical);
            (float start, float length) = GetPortableVerticalThumb();
            graphics.FillRectangle(SystemBrushes.ControlDark, vertical.X + 2, vertical.Y + start, Math.Max(1, vertical.Width - 4), length);
        }

        if (horizontal.Height > 0)
        {
            graphics.FillRectangle(SystemBrushes.ScrollBar, horizontal);
            (float start, float length) = GetPortableHorizontalThumb();
            graphics.FillRectangle(SystemBrushes.ControlDark, horizontal.X + start, horizontal.Y + 2, length, Math.Max(1, horizontal.Height - 4));
        }

        if (vertical.Width > 0 && horizontal.Height > 0)
        {
            graphics.FillRectangle(SystemBrushes.Control, vertical.X, horizontal.Y, vertical.Width, horizontal.Height);
        }
    }

    /// <summary>Starts dragging the thumb, or moves one page when the press is beside it.</summary>
    private bool PressPortableScrollBar(Point location)
    {
        bool vertical = PortableVerticalBarBounds.Contains(location);
        if (!vertical && !PortableHorizontalBarBounds.Contains(location))
        {
            return false;
        }

        float position = vertical ? location.Y - PortableVerticalBarBounds.Y : location.X - PortableHorizontalBarBounds.X;
        (float start, float length) = vertical ? GetPortableVerticalThumb() : GetPortableHorizontalThumb();
        if (length == 0)
        {
            return true;
        }

        if (position >= start && position < start + length)
        {
            _portablePointerMode = vertical ? PortablePointerMode.VerticalBar : PortablePointerMode.HorizontalBar;
            _portableThumbOffset = position - start;
            return true;
        }

        int direction = position < start ? -1 : 1;
        SetPortableScroll(vertical
            ? _portableScroll with { Y = _portableScroll.Y + direction * PortableViewport.Height }
            : _portableScroll with { X = _portableScroll.X + direction * PortableViewport.Width });
        return true;
    }

    private void DragPortableThumb(Point location)
    {
        bool vertical = _portablePointerMode == PortablePointerMode.VerticalBar;
        Rectangle bar = vertical ? PortableVerticalBarBounds : PortableHorizontalBarBounds;
        (_, float length) = vertical ? GetPortableVerticalThumb() : GetPortableHorizontalThumb();
        float room = (vertical ? bar.Height : bar.Width) - length;
        if (room <= 0)
        {
            return;
        }

        float start = (vertical ? location.Y - bar.Y : location.X - bar.X) - _portableThumbOffset;
        SizeF range = GetPortableScrollRange();
        SetPortableScroll(vertical
            ? _portableScroll with { Y = start / room * range.Height }
            : _portableScroll with { X = start / room * range.Width });
    }

    // ---- Pointer

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        EndPortablePointer();
        if (e.Button != MouseButtons.Left || _portableDocument is null)
        {
            return true;
        }

        if (!Focused)
        {
            Focus();
        }

        if (!context.IsCurrent || _portableDocument is null)
        {
            return false;
        }

        ILibreRichTextDocument document = UpdatePortableLayout();
        if (!PressPortableScrollBar(e.Location))
        {
            LibreRichTextCaret caret = HitTestPortableText(e.Location);
            string text = document.Text;
            if (e.Clicks >= 2 && text.Length > 0)
            {
                int position = Math.Min(caret.Position, text.Length - 1);
                if (position > 0 && (caret.Trailing || caret.Position == text.Length || text[position] == '\n') && text[position - 1] != '\n')
                {
                    position--;
                }

                _portableAnchorWord = GetPortableWordAt(text, position);
                _portablePointerMode = PortablePointerMode.SelectWords;
                SelectPortableRange(_portableAnchorWord.Start, _portableAnchorWord.End);
            }
            else
            {
                _portablePointerMode = PortablePointerMode.Select;
                SetPortableCaret(caret, extend: (ModifierKeys & Keys.Shift) != 0);
            }
        }

        _portablePointerPress = context;
        return context.IsCurrent;
    }

    internal override bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (_portablePointerMode == PortablePointerMode.None || _portableDocument is null)
        {
            return true;
        }

        if (!_portablePointerPress.IsCurrentPress || !Capture || (e.Button & MouseButtons.Left) == 0)
        {
            EndPortablePointer();
            return true;
        }

        ILibreRichTextDocument document = UpdatePortableLayout();
        switch (_portablePointerMode)
        {
            case PortablePointerMode.VerticalBar or PortablePointerMode.HorizontalBar:
                DragPortableThumb(e.Location);
                break;
            case PortablePointerMode.SelectWords:
                string text = document.Text;
                int position = HitTestPortableText(e.Location).Position;
                (int start, int end) = text.Length == 0 ? (0, 0) : GetPortableWordAt(text, Math.Min(position, text.Length - 1));
                if (position < _portableAnchorWord.Start)
                {
                    int anchor = Math.Min(_portableAnchorWord.End, text.Length);
                    SelectInternal(anchor, start - anchor, -1);
                }
                else
                {
                    SelectPortableRange(_portableAnchorWord.Start,
                        position <= _portableAnchorWord.End ? _portableAnchorWord.End : position == start ? start : end);
                }

                ScrollPortableCaretIntoView();
                break;
            default:
                SetPortableCaret(HitTestPortableText(e.Location), extend: true);
                ScrollPortableCaretIntoView();
                break;
        }

        return context.IsCurrent;
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        // Public callbacks may start another press.
        EndPortablePointer();
        base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture)
        {
            EndPortablePointer();
        }

        base.OnMouseCaptureChanged(e);
    }

    private void EndPortablePointer()
    {
        _portablePointerMode = PortablePointerMode.None;
        _portablePointerPress = default;
    }

    /// <summary>The run of similar characters at a position, with the spaces that follow a word.</summary>
    private static (int Start, int End) GetPortableWordAt(string text, int position)
    {
        int start = GetPortableClassStart(text, position + 1);
        int end = GetPortableClassEnd(text, position);
        while (end < text.Length && GetPortableCharClass(text[end]) == PortableCharClass.Space)
        {
            end++;
        }

        return (start, end);
    }

    // ---- Wheel and trackpad

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_portableDocument is null || e is HandledMouseEventArgs { Handled: true })
        {
            return;
        }

        UpdatePortableLayout();
        if (GetPortableScrollRange().Height <= 0)
        {
            // Nothing to scroll here, so let a parent have it.
            return;
        }

        int total = _portableWheelRemainder + e.Delta;
        int detents = total / SystemInformation.MouseWheelScrollDelta;
        _portableWheelRemainder = total % SystemInformation.MouseWheelScrollDelta;
        int lines = SystemInformation.MouseWheelScrollLines;
        float step = lines < 0 ? PortableViewport.Height : lines * PortableLineHeight;
        SetPortableScroll(_portableScroll with { Y = _portableScroll.Y - detents * step });
        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }
    }

    internal override PortableScrollFrame? CapturePortableScrollFrame(in LibreNativeScrollMetadata scroll,
        in PortablePointerDispatchContext dispatch)
    {
        if (!dispatch.IsCurrent || _portableDocument is null)
        {
            return null;
        }

        UpdatePortableLayout();
        SizeF range = GetPortableScrollRange();
        bool consumes = (scroll.Y != 0 && range.Height > 0) || (scroll.X != 0 && range.Width > 0);
        return consumes || (scroll.X == 0 && scroll.Y == 0 && range != SizeF.Empty)
            ? new PortableRichScrollFrame(this, _portableScroll, range, PortableLineHeight)
            : null;
    }

    private sealed class PortableRichScrollFrame(RichTextBox owner, PointF position, SizeF range, float lineHeight) : PortableScrollFrame
    {
        private readonly WeakReference<RichTextBox> _owner = new(owner);

        internal PointF Position { get; } = position;

        internal override bool Matches(PortableScrollFrame previous)
            => previous is PortableRichScrollFrame frame && Position == frame.Position
                && frame._owner.TryGetTarget(out RichTextBox? other) && _owner.TryGetTarget(out RichTextBox? owner)
                && ReferenceEquals(owner, other);

        internal override PortableScrollPlan Plan(in LibreNativeScrollMetadata scroll, double x, double y)
        {
            // The position is fractional, so no part of a movement has to be carried over.
            double unit = scroll.Unit == LibreNativeScrollUnit.Points ? scroll.PointScale : lineHeight;
            double left = Position.X - scroll.X * unit, top = Position.Y - scroll.Y * unit;
            if (!double.IsFinite(left) || !double.IsFinite(top))
            {
                throw new ArgumentException("The scroll distance is out of range.", nameof(scroll));
            }

            PointF next = new((float)Math.Clamp(left, 0, range.Width), (float)Math.Clamp(top, 0, range.Height));
            _ = _owner.TryGetTarget(out RichTextBox? owner);
            return new PortableRichScrollPlan(Position, new PortableRichScrollFrame(owner!, next, range, lineHeight));
        }
    }

    private sealed class PortableRichScrollPlan(PointF before, PortableRichScrollFrame frame) : PortableScrollPlan(frame, 0, 0)
    {
        internal override bool Apply(Control consumer, in PortablePointerDispatchContext dispatch)
        {
            RichTextBox owner = (RichTextBox)consumer;
            if (!dispatch.IsCurrent || owner._portableDocument is null || owner._portableScroll != before)
            {
                return false;
            }

            owner.SetPortableScroll(frame.Position);
            return dispatch.IsCurrent;
        }
    }
}
#endif
