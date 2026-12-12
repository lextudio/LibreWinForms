// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;
using LibreWinForms.Platform;
using Windows.Win32.UI.Controls.RichEdit;
using static Interop.Richedit;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class RichTextBox
{
    private int _portableZoomNumerator, _portableZoomDenominator;
    private PointF _portableScroll;
    private Size _portableContentSize;
    private bool _portableVerticalBar, _portableHorizontalBar;
    private bool _portableCaretTrailing, _portableKeepCaretSide;
    private float? _portablePreferredX;
    private bool _portableCaretVisible = true;
    // The caret the last paint drew, in client coordinates: where the input method composes.
    private RectangleF _portablePaintedCaret;
    private Timer? _portableCaretTimer;

    // ---- Layout

    // Rich edit shows a sunken frame for either border style; see CreateParams.
    private BorderStyle PortableFrameStyle => BorderStyle == BorderStyle.None ? BorderStyle.None : BorderStyle.Fixed3D;

    internal override Padding PortableWindowAdornments => PortableEditFrame.GetWindowAdornments(PortableFrameStyle);
    internal override Padding PortableNonClientInsets => PortableWindowAdornments;

    internal override void PaintPortableNonClient(PaintEventArgs e)
        => PortableEditFrame.PaintNonClient(e.Graphics, Size, PortableFrameStyle);

    private Rectangle PortableVerticalBarBounds
    {
        get
        {
            Rectangle client = PortableClientRectangle;
            int width = _portableVerticalBar ? Math.Min(SystemInformation.VerticalScrollBarWidth, client.Width) : 0;
            int other = _portableHorizontalBar ? SystemInformation.HorizontalScrollBarHeight : 0;
            return new Rectangle(client.Right - width, client.Top, width, Math.Max(0, client.Height - other));
        }
    }

    private Rectangle PortableHorizontalBarBounds
    {
        get
        {
            Rectangle client = PortableClientRectangle;
            int height = _portableHorizontalBar ? Math.Min(SystemInformation.HorizontalScrollBarHeight, client.Height) : 0;
            int other = _portableVerticalBar ? SystemInformation.VerticalScrollBarWidth : 0;
            return new Rectangle(client.Left, client.Bottom - height, Math.Max(0, client.Width - other), height);
        }
    }

    private Rectangle PortableViewport
    {
        get
        {
            Rectangle bounds = PortableEditFrame.GetTextViewport(PortableClientRectangle, PortableFrameStyle);
            int margin = ShowSelectionMargin ? LogicalToDeviceUnits(10) : 0;
            return new Rectangle(bounds.X + margin, bounds.Y,
                Math.Max(0, bounds.Width - margin - PortableVerticalBarBounds.Width),
                Math.Max(0, bounds.Height - PortableHorizontalBarBounds.Height));
        }
    }

    private float PortableZoom => _portableZoomNumerator > 0 && _portableZoomDenominator > 0
        ? (float)_portableZoomNumerator / _portableZoomDenominator
        : 1f;

    private bool IsPortableBarForced => ((int)ScrollBars & RichTextBoxConstants.RTB_FORCE) != 0;

    /// <summary>Brings the layout, the scroll bars and the scroll position in line with the control's settings.</summary>
    private ILibreRichTextDocument UpdatePortableLayout()
    {
        ILibreRichTextDocument document = _portableDocument!;
        bool allowVertical = Multiline && ((int)ScrollBars & RichTextBoxConstants.RTB_VERT) != 0;
        bool allowHorizontal = Multiline && !WordWrap && ((int)ScrollBars & RichTextBoxConstants.RTB_HORIZ) != 0;
        _portableVerticalBar = allowVertical && (_portableVerticalBar || IsPortableBarForced);
        _portableHorizontalBar = allowHorizontal && (_portableHorizontalBar || IsPortableBarForced);

        // Each bar takes room from the other direction, so settle in a fixed number of steps.
        for (int pass = 0; pass < 3; pass++)
        {
            SetLayout();
            bool vertical = allowVertical && (IsPortableBarForced || document.ContentHeight > PortableViewport.Height);
            bool horizontal = allowHorizontal && (IsPortableBarForced || document.ContentWidth > PortableViewport.Width);
            if (vertical == _portableVerticalBar && horizontal == _portableHorizontalBar)
            {
                break;
            }

            _portableVerticalBar = vertical || (pass == 2 && _portableVerticalBar);
            _portableHorizontalBar = horizontal || (pass == 2 && _portableHorizontalBar);
        }

        SetLayout();
        _portableScroll = ClampPortableScroll(_portableScroll);
        return document;

        void SetLayout()
        {
            // A right margin wraps the text there, whatever the width of the control is.
            float width = _rightMargin > 0 ? _rightMargin * PortableZoom : PortableViewport.Width;
            document.SetLayout(Math.Max(1f, width), DeviceDpi / 72f * PortableZoom, Multiline && (WordWrap || _rightMargin > 0));
        }
    }

    /// <summary>Extent of the content past the viewport.</summary>
    private SizeF GetPortableScrollRange()
    {
        ILibreRichTextDocument document = _portableDocument!;
        Rectangle viewport = PortableViewport;
        bool wraps = Multiline && WordWrap && _rightMargin == 0;
        float caretWidth = SystemInformation.CaretWidth;
        return new SizeF(wraps ? 0 : Math.Max(0, document.ContentWidth + caretWidth - viewport.Width),
            Math.Max(0, document.ContentHeight - viewport.Height));
    }

    private PointF ClampPortableScroll(PointF scroll)
    {
        SizeF range = GetPortableScrollRange();
        return new PointF(Math.Clamp(scroll.X, 0, range.Width), Math.Clamp(scroll.Y, 0, range.Height));
    }

    private void SetPortableScroll(PointF scroll)
    {
        PointF previous = _portableScroll;
        _portableScroll = ClampPortableScroll(scroll);
        if (previous == _portableScroll)
        {
            return;
        }

        Invalidate();
        if (previous.X != _portableScroll.X)
        {
            OnHScroll(EventArgs.Empty);
        }

        if (previous.Y != _portableScroll.Y)
        {
            OnVScroll(EventArgs.Empty);
        }
    }

    /// <summary>Called after anything that can change line breaks, positions or colors.</summary>
    private void OnPortableLayoutChanged()
    {
        if (_portableCreating || !IsHandleCreated)
        {
            return;
        }

        Invalidate();
        // Measuring everything at once is needed only when somebody asks for the size.
        if (Events[s_requestSizeEvent] is null || CallOnContentsResized)
        {
            return;
        }

        ILibreRichTextDocument document = UpdatePortableLayout();
        Size size = new((int)MathF.Ceiling(document.ContentWidth), (int)MathF.Ceiling(document.ContentHeight));
        if (size != _portableContentSize)
        {
            _portableContentSize = size;
            Rectangle viewport = PortableViewport;
            OnContentsResized(new ContentsResizedEventArgs(new Rectangle(viewport.Location, new Size(viewport.Width, size.Height))));
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (_portableDocument is not null)
        {
            OnPortableLayoutChanged();
        }
    }

    protected override void OnBorderStyleChanged(EventArgs e)
    {
        Padding insets = PortableNonClientInsets;
        Invalidate(new Rectangle(-insets.Left, -insets.Top, Width, Height));
        base.OnBorderStyleChanged(e);
    }

    // ---- Geometry, in client coordinates

    private PointF GetPortableOrigin()
    {
        Rectangle viewport = PortableViewport;
        return new PointF(viewport.X - _portableScroll.X, viewport.Y - _portableScroll.Y);
    }

    private LibreRichTextCaret HitTestPortableText(Point point)
    {
        ILibreRichTextDocument document = UpdatePortableLayout();
        PointF origin = GetPortableOrigin();
        return document.HitTest(new PointF(point.X - origin.X, point.Y - origin.Y));
    }

    private Point GetPortablePosition(int index)
    {
        ILibreRichTextDocument document = UpdatePortableLayout();
        RectangleF bounds = document.GetCaretBounds(new(Math.Clamp(index, 0, document.TextLength)));
        PointF origin = GetPortableOrigin();
        return Point.Round(new PointF(bounds.X + origin.X, bounds.Y + origin.Y));
    }

    /// <summary>The line of a position, or of the caret or the selection's start for -1.</summary>
    private int GetPortableLine(int index)
    {
        ILibreRichTextDocument document = UpdatePortableLayout();
        GetSelectionStartAndLength(out int start, out int length);
        LibreRichTextCaret caret = index >= 0 ? new(Math.Min(index, document.TextLength))
            : length == 0 ? PortableCaret
            : new(start);
        return document.GetLineFromCaret(caret);
    }

    // ---- Selection and caret

    private LibreRichTextCaret PortableCaret => new(PortableSelectionActiveEnd, _portableCaretTrailing);

    private protected override void SelectInternal(int selectionStart, int selectionLength, int textLength)
    {
        if (_portableDocument is not { } document)
        {
            // Asking for the text length would create the handle, so keep the values until it exists.
            base.SelectInternal(selectionStart, selectionLength, int.MaxValue);
            return;
        }

        GetPortableSourceSelection(out int oldStart, out int oldLength);
        selectionStart = Math.Max(0, selectionStart);
        base.SelectInternal(selectionStart, selectionLength, document.TextLength);
        GetPortableSourceSelection(out int start, out int length);
        if (!_portableKeepCaretSide)
        {
            _portableCaretTrailing = false;
            _portablePreferredX = null;
        }

        if (start != oldStart || length != oldLength)
        {
            _portablePendingFormat = null;
            if (!_portableEditing)
            {
                document.BreakTyping();
            }
        }

        if (_portableCreating || !IsHandleCreated)
        {
            return;
        }

        ResetPortableCaretBlink();
        Invalidate();
        WmSelectionChange(new SELCHANGE
        {
            chrg = new CHARRANGE { cpMin = Math.Min(start, start + length), cpMax = Math.Max(start, start + length) },
            seltyp = length == 0 ? 0 : RICH_EDIT_GET_CONTEXT_MENU_SEL_TYPE.SEL_TEXT,
        });
    }

    internal override void SetSelectedTextInternal(string? text, bool clearUndo) => SelectedText = text;

    private void SelectPortableRange(int start, int end)
    {
        int length = _portableDocument!.TextLength;
        end = end < 0 ? length : Math.Min(end, length);
        start = Math.Clamp(start, 0, length);
        SelectInternal(start, end - start, length);
    }

    private void SetPortableCaret(LibreRichTextCaret caret, bool extend, float? preferredX = null)
    {
        _portableCaretTrailing = caret.Trailing;
        _portablePreferredX = preferredX;
        _portableKeepCaretSide = true;
        try
        {
            SelectPortableCaret(caret.Position, extend);
        }
        finally
        {
            _portableKeepCaretSide = false;
        }
    }

    private bool MovePortableCaret(Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if ((keyData & Keys.Alt) != 0 || !ContainsNavigationKeyCode(key))
        {
            return false;
        }

        ILibreRichTextDocument document = UpdatePortableLayout();
        bool extend = (keyData & Keys.Shift) != 0, control = (keyData & Keys.Control) != 0;
        GetSelectionStartAndLength(out int start, out int length);
        LibreRichTextCaret caret = PortableCaret;
        float? preferredX = _portablePreferredX;
        switch (key)
        {
            case Keys.Left or Keys.Right when control:
                caret = new(FindPortableWord(document.Text, caret.Position, backwards: key == Keys.Left));
                break;
            case Keys.Left or Keys.Right when length != 0 && !extend:
                caret = CollapseSelection(key == Keys.Left);
                break;
            case Keys.Left or Keys.Right:
                caret = document.Move(caret, key == Keys.Left ? LibreRichTextMovement.Left : LibreRichTextMovement.Right, ref preferredX);
                break;
            case Keys.Home or Keys.End when control:
                caret = new(key == Keys.Home ? 0 : document.TextLength);
                break;
            case Keys.Home or Keys.End:
                caret = document.Move(caret, key == Keys.Home ? LibreRichTextMovement.LineStart : LibreRichTextMovement.LineEnd, ref preferredX);
                break;
            case Keys.Up or Keys.Down when control:
                SetPortableScroll(_portableScroll with { Y = _portableScroll.Y + (key == Keys.Up ? -1 : 1) * PortableLineHeight });
                return true;
            case Keys.Up or Keys.Down:
                caret = document.Move(caret, key == Keys.Up ? LibreRichTextMovement.Up : LibreRichTextMovement.Down, ref preferredX);
                break;
            default:
                RectangleF bounds = document.GetCaretBounds(caret);
                preferredX ??= bounds.X;
                int direction = key == Keys.PageUp ? -1 : 1;
                float page = Math.Max(bounds.Height, PortableViewport.Height - bounds.Height);
                SetPortableScroll(_portableScroll with { Y = _portableScroll.Y + direction * page });
                caret = document.HitTest(new PointF(preferredX.Value, bounds.Y + bounds.Height / 2 + direction * page));
                break;
        }

        SetPortableCaret(caret, extend, preferredX);
        ScrollPortableCaretIntoView();
        return true;

        // The side the arrow points to, which is not the earlier position in right-to-left text.
        LibreRichTextCaret CollapseSelection(bool left)
        {
            LibreRichTextCaret first = new(start), last = new(start + length, true);
            RectangleF from = document.GetCaretBounds(first), to = document.GetCaretBounds(last);
            bool ordered = from.Y < to.Y || (from.Y == to.Y && from.X <= to.X);
            return left == ordered ? first : last;
        }
    }

    private void ScrollPortableCaretIntoView()
    {
        if (_portableDocument is null || !IsHandleCreated)
        {
            return;
        }

        RectangleF caret = UpdatePortableLayout().GetCaretBounds(PortableCaret);
        Rectangle viewport = PortableViewport;
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            return;
        }

        float width = Math.Min(SystemInformation.CaretWidth, viewport.Width), height = Math.Min(caret.Height, viewport.Height);
        SetPortableScroll(new PointF(Math.Clamp(_portableScroll.X, caret.X + width - viewport.Width, caret.X),
            Math.Clamp(_portableScroll.Y, caret.Y + height - viewport.Height, caret.Y)));
    }

    private void ResetPortableCaretBlink()
    {
        _portableCaretVisible = true;
        _portableCaretTimer?.Stop();
        int interval = SystemInformation.CaretBlinkTime;
        if (!Focused || !Enabled || !IsHandleCreated || IsDisposed || interval <= 0)
        {
            return;
        }

        if (_portableCaretTimer is null)
        {
            _portableCaretTimer = new Timer();
            _portableCaretTimer.Tick += OnPortableCaretTick;
        }

        _portableCaretTimer.Interval = interval;
        _portableCaretTimer.Start();
    }

    private void OnPortableCaretTick(object? sender, EventArgs e)
    {
        if (!Focused || !Enabled || !IsHandleCreated || IsDisposed)
        {
            _portableCaretTimer?.Stop();
            return;
        }

        _portableCaretVisible = !_portableCaretVisible;
        Invalidate();
    }

    private protected override bool TryGetPortableCompositionAnchor(out RectangleF caret, out bool password)
    {
        // Set by the last paint; empty while a selection hides the caret.
        caret = _portablePaintedCaret;
        password = false;
        return true;
    }

    protected override void OnLostFocus(EventArgs e)
    {
        _portableCaretTimer?.Stop();
        ClearPortableComposition();
        _portableDocument?.BreakTyping();
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        ResetPortableCaretBlink();
        Invalidate();
    }

    // ---- Painting

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_portableDocument is not null)
        {
            ILibreRichTextDocument document = UpdatePortableLayout();
            GraphicsState state = e.Graphics.Save();
            try
            {
                e.Graphics.SetClip(e.ClipRectangle, CombineMode.Intersect);
                PaintPortableScrollBars(e.Graphics);
                Rectangle viewport = PortableViewport;
                e.Graphics.SetClip(viewport, CombineMode.Intersect);
                GetSelectionStartAndLength(out int start, out int length);
                LibreRichTextSelection? selection = length == 0 || (!Focused && HideSelection) ? null
                    : Focused ? new(start, length, SystemColors.Highlight, SystemColors.HighlightText)
                    : new(start, length, SystemColors.Control, Color.Empty);
                PointF origin = GetPortableOrigin();
                document.Draw(e.Graphics, origin, Rectangle.Intersect(viewport, e.ClipRectangle),
                    Enabled ? SystemColors.WindowText : SystemColors.GrayText, selection);
                _portablePaintedCaret = default;
                if (Focused && Enabled && length == 0)
                {
                    RectangleF caret = document.GetCaretBounds(PortableCaret);
                    _portablePaintedCaret = new RectangleF(caret.X + origin.X, caret.Y + origin.Y,
                        Math.Max(1, SystemInformation.CaretWidth), caret.Height);
                    if (_portableCaretVisible && !HasPortableComposition)
                    {
                        using SolidBrush brush = new(ForeColor);
                        e.Graphics.FillRectangle(brush, _portablePaintedCaret);
                    }
                }

                PaintPortableComposition(e.Graphics);
            }
            finally
            {
                e.Graphics.Restore(state);
            }
        }

        base.OnPaint(e);
    }
}
#endif
