// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Drawing.Drawing2D;
using LibreWinForms.Platform;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class ListView : IPortableMessageTarget
{
    private PortableListControl? _portableList;
    private MouseButtons _portableClickButton;
    private Point _portableClickPoint;
    private long _portableClickTime;
    private int _portableWheelRemainder;

    /// <summary>
    ///  The control that stands in for comctl32's list view while this control has a handle.
    /// </summary>
    private PortableListControl PortableList => _portableList ??= new PortableListControl(this);

    internal IEnumerable<ListViewItem> GetPortableVisibleItems()
    {
        foreach (int index in PortableList.GetVisibleItems())
        {
            if (index < Items.Count && Items[index] is { } item)
            {
                yield return item;
            }
        }
    }

    internal Rectangle GetPortableColumnHeaderBounds(ColumnHeader column) => PortableList.GetColumnHeaderBounds(column.Index);

    private void AbandonHeaderTracking()
    {
        _listViewState[LISTVIEWSTATE_headerControlTracking] = false;
        _listViewState1[LISTVIEWSTATE1_cancelledColumnWidthChanging] = false;
        _newWidthForColumnWidthChangingCancelled = -1;
        _columnHeaderClicked = null;
        _columnHeaderClickedWidth = -1;
    }

    bool IPortableMessageTarget.TryProcessPortableMessage(uint message, WPARAM wParam, LPARAM lParam, out LRESULT result)
    {
        if (_portableList is null && !IsHandleCreated)
        {
            if (IsDisposed || Disposing)
            {
                result = default;
                return true;
            }

            // Like any message to a window that does not exist yet, this one creates it with its items.
            _ = Handle;
        }

        return PortableList.Process(message, wParam, lParam, out result);
    }

    /// <summary>
    ///  The width of a column in the list control, or null for a column that has not been added to it yet.
    /// </summary>
    internal int? GetPortableColumnWidth(int index) => PortableList.GetColumnWidth(index);

    private void DestroyPortableList()
    {
        PortableListControl? list = _portableList;
        list?.Dispose();
        _portableList = null;
    }

    internal override Padding PortableWindowAdornments => PortableEditFrame.GetWindowAdornments(BorderStyle);

    internal override Padding PortableNonClientInsets => PortableWindowAdornments;

    internal override void PaintPortableNonClient(PaintEventArgs e)
    {
        if (BorderStyle == BorderStyle.FixedSingle)
        {
            ControlPaint.DrawBorder(e.Graphics, new Rectangle(Point.Empty, Size), SystemColors.WindowFrame, ButtonBorderStyle.Solid);
        }
        else
        {
            PortableEditFrame.PaintNonClient(e.Graphics, Size, BorderStyle);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        GraphicsState state = e.Graphics.Save();
        try
        {
            PortableList.Paint(e.Graphics, e.ClipRectangle);
        }
        finally
        {
            e.Graphics.Restore(state);
        }

        if (!IsDisposed && !Disposing)
        {
            base.OnPaint(e);
        }
    }

    internal override void InvokePortableMouseDown(MouseEventArgs e)
    {
        bool doubleClick = IsPortableDoubleClick(e) || e.Clicks == 2;
        if (doubleClick)
        {
            // The next click starts over.
            _portableClickButton = MouseButtons.None;
        }

        if (PortableList.FrameMouseDown(e, doubleClick))
        {
            return;
        }

        MessageId message = e.Button switch
        {
            MouseButtons.Left => doubleClick ? PInvokeCore.WM_LBUTTONDBLCLK : PInvokeCore.WM_LBUTTONDOWN,
            MouseButtons.Right => doubleClick ? PInvokeCore.WM_RBUTTONDBLCLK : PInvokeCore.WM_RBUTTONDOWN,
            MouseButtons.Middle => doubleClick ? PInvokeCore.WM_MBUTTONDBLCLK : PInvokeCore.WM_MBUTTONDOWN,
            _ => default
        };

        if ((uint)message == 0)
        {
            base.InvokePortableMouseDown(e);
            return;
        }

        // WndProc raises MouseDown and then runs the default processing, which selects the item.
        SendPortableMouseMessage(message, e.Location);
    }

    // Not every backend counts clicks.
    private bool IsPortableDoubleClick(MouseEventArgs e)
    {
        long now = Environment.TickCount64;
        Size reach = SystemInformation.DoubleClickSize;
        bool result = _portableClickButton == e.Button && now - _portableClickTime <= SystemInformation.DoubleClickTime
            && Math.Abs(e.X - _portableClickPoint.X) <= reach.Width && Math.Abs(e.Y - _portableClickPoint.Y) <= reach.Height;
        _portableClickButton = e.Button;
        _portableClickPoint = e.Location;
        _portableClickTime = now;
        return result;
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        if (PortableList.FrameMouseUp(e))
        {
            return;
        }

        MessageId message = e.Button switch
        {
            MouseButtons.Left => PInvokeCore.WM_LBUTTONUP,
            MouseButtons.Right => PInvokeCore.WM_RBUTTONUP,
            MouseButtons.Middle => PInvokeCore.WM_MBUTTONUP,
            _ => default
        };

        if ((uint)message == 0)
        {
            base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
            return;
        }

        if (!ValidationCancelled && e.Button != MouseButtons.Middle)
        {
            PortableList.ButtonUp(e.Button, e.Location);
        }

        if (!IsDisposed && !Disposing && IsHandleCreated)
        {
            SendPortableMouseMessage(message, e.Location);
        }
    }

    private void SendPortableMouseMessage(MessageId message, Point point)
    {
        Message m = Message.Create(Handle, (int)(uint)message, 0, PARAM.FromPoint(point));
        WndProc(ref m);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        // Raised when the press is taken away, not by its release.
        _portableList?.CaptureLost();
        base.OnMouseCaptureChanged(e);
    }

    internal override bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (PortableList.FrameMouseMove(e.Location))
        {
            return false;
        }

        PortableList.PointerMove(e.Location, e.Button);
        return context.IsCurrent;
    }

    protected override void DefWndProc(ref Message m)
    {
        switch ((uint)m.Msg)
        {
            case PInvokeCore.WM_LBUTTONDOWN:
            case PInvokeCore.WM_LBUTTONDBLCLK:
                PortableList.ButtonDown(MouseButtons.Left, PARAM.ToPoint(m.LParam), (uint)m.Msg == PInvokeCore.WM_LBUTTONDBLCLK);
                return;
            case PInvokeCore.WM_RBUTTONDOWN:
            case PInvokeCore.WM_RBUTTONDBLCLK:
                PortableList.ButtonDown(MouseButtons.Right, PARAM.ToPoint(m.LParam), (uint)m.Msg == PInvokeCore.WM_RBUTTONDBLCLK);
                return;
            case PInvokeCore.WM_MBUTTONDOWN:
            case PInvokeCore.WM_MBUTTONDBLCLK:
                return;
        }

        if (_portableList is not null && _portableList.Process((uint)m.Msg, (WPARAM)m.WParam, (LPARAM)m.LParam, out LRESULT result))
        {
            m.Result = result;
            return;
        }

        base.DefWndProc(ref m);
    }

    // Typing searches the items, so a character is not a mnemonic of the form. The native control asks for
    // characters through WM_GETDLGCODE.
    protected override bool IsInputChar(char charCode) => charCode != '\t' || base.IsInputChar(charCode);

    internal override void ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (!Enabled)
        {
            return;
        }

        if (message.MsgInternal == PInvokeCore.WM_KEYDOWN)
        {
            PortableList.KeyDown((Keys)(int)message.WParamInternal);
        }
        else if (message.MsgInternal == PInvokeCore.WM_CHAR)
        {
            PortableList.Character((char)(nint)message.WParam);
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (IsDisposed || Disposing || !Enabled || e is HandledMouseEventArgs { Handled: true })
        {
            return;
        }

        Point range = PortableList.ScrollRange;
        if (range.IsEmpty)
        {
            return;
        }

        int detent = SystemInformation.MouseWheelScrollDelta;
        int total = _portableWheelRemainder + e.Delta;
        int steps = total / detent;
        _portableWheelRemainder = total % detent;
        int lines = SystemInformation.MouseWheelScrollLines;
        Point position = PortableList.ScrollPosition;
        Size step = PortableList.ScrollStep;
        if (range.Y > 0)
        {
            position.Y -= steps * (lines < 0 ? ClientSize.Height : lines * step.Height);
        }
        else
        {
            position.X -= steps * step.Width;
        }

        PortableList.ScrollTo(position);
        if (e is HandledMouseEventArgs handled)
        {
            handled.Handled = true;
        }
    }

    internal override PortableScrollFrame? CapturePortableScrollFrame(in LibreNativeScrollMetadata scroll,
        in PortablePointerDispatchContext dispatch)
    {
        if (!dispatch.IsCurrent)
        {
            return null;
        }

        PortableListViewScrollFrame frame = new(ReadPortableScrollValues());
        bool hasX = frame.Values.MinX != 0;
        bool hasY = frame.Values.MinY != 0;
        bool still = scroll.X == 0 && scroll.Y == 0;

        // Momentum after its first packet comes only to the control that took that one, and nothing else can take it.
        if (scroll.MomentumPhase > 1 || (hasX && (still || scroll.X != 0)) || (hasY && (still || scroll.Y != 0)))
        {
            return frame;
        }

        // A list that cannot move this way leaves the gesture to the container that can. With no such container it
        // takes the gesture and stays where it is, as the native control does.
        for (Control? parent = ParentInternal; parent is not null; parent = parent.ParentInternal)
        {
            if (parent.CapturePortableScrollFrame(scroll, dispatch) is not null)
            {
                return null;
            }
        }

        return frame;
    }

    private PortableScrollValues ReadPortableScrollValues()
    {
        Point position = PortableList.ScrollPosition;
        Point range = PortableList.ScrollRange;
        Size step = PortableList.ScrollStep;
        return new(-position.X, -position.Y, -range.X, -range.Y, step.Width, step.Height);
    }

    private readonly record struct PortableScrollValues(int X, int Y, int MinX, int MinY, int SmallX, int SmallY);

    private sealed class PortableListViewScrollFrame(PortableScrollValues values) : PortableScrollFrame
    {
        internal PortableScrollValues Values { get; } = values;

        internal override bool Matches(PortableScrollFrame previous)
            => previous is PortableListViewScrollFrame frame && frame.Values == Values;

        internal override PortableScrollPlan Plan(in LibreNativeScrollMetadata scroll, double x, double y)
        {
            double dx = scroll.X * (scroll.Unit == LibreNativeScrollUnit.Points ? scroll.PointScale : Values.SmallX);
            double dy = scroll.Y * (scroll.Unit == LibreNativeScrollUnit.Points ? scroll.PointScale : Values.SmallY);
            (int nextX, double tailX) = AccumulatePortableScroll(Values.X, Values.MinX, dx, x);
            (int nextY, double tailY) = AccumulatePortableScroll(Values.Y, Values.MinY, dy, y);
            return new PortableListViewScrollPlan(new(Values with { X = nextX, Y = nextY }), tailX, tailY);
        }
    }

    private sealed class PortableListViewScrollPlan(PortableListViewScrollFrame frame, double x, double y)
        : PortableScrollPlan(frame, x, y)
    {
        internal override bool Apply(Control consumer, in PortablePointerDispatchContext dispatch)
        {
            if (!dispatch.IsCurrent)
            {
                return false;
            }

            ((ListView)consumer).PortableList.ScrollTo(new Point(-frame.Values.X, -frame.Values.Y));
            return dispatch.IsCurrent;
        }
    }
}
#endif
