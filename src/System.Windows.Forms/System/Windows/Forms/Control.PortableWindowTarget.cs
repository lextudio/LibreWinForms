// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;
using Windows.Win32.System.SystemServices;

namespace System.Windows.Forms;

public unsafe partial class Control
{
    /// <summary>
    ///  Whether someone else reads the messages of this control, as the designer of a control on a design surface does.
    ///  Its mouse input must come as messages, since a call of OnMouseDown would go past that reader.
    /// </summary>
    internal bool IsPortableWindowTargetReplaced => !ReferenceEquals(_window.WindowTarget, _window);

    internal void SendPortableWindowTargetMessage(MessageId message, WPARAM wParam = default, LPARAM lParam = default)
    {
        Message m = Message.Create((HWND)Handle, message, wParam, lParam);
        _window.WindowTarget.OnMessage(ref m);
    }

    /// <summary>
    ///  Offers a mouse event to the windows lying over others, in the place of the WH_MOUSE hook they have on Windows.
    /// </summary>
    private static bool FilterPortableMouse(Control target, in LibreInputEvent input)
    {
        List<IPortableMouseOverlay> overlays = IPortableMouseOverlay.Active;
        if (overlays.Count == 0 || GetPortableMouseMessage(input) is not { } message)
            return false;

        // A callback may close a designer and with it its overlay.
        foreach (IPortableMouseOverlay overlay in overlays.ToArray())
        {
            if (overlay.FilterMouse(target, message, s_portableMousePosition))
                return true;
        }

        return false;
    }

    private void DispatchPortableWindowTargetMouse(Control target, LibreHandle targetHandle, in LibreInputEvent input,
        uint inputVersion, LibreHandle receivingHandle)
    {
        if (GetPortableMouseMessage(input) is not { } message)
            return;

        Drawing.Point location = target.PointToClient(s_portableMousePosition);
        nint keys = 0;
        if (s_portableMouseButtons.HasFlag(MouseButtons.Left)) keys |= (nint)MODIFIERKEYS_FLAGS.MK_LBUTTON;
        if (s_portableMouseButtons.HasFlag(MouseButtons.Right)) keys |= (nint)MODIFIERKEYS_FLAGS.MK_RBUTTON;
        if (s_portableMouseButtons.HasFlag(MouseButtons.Middle)) keys |= (nint)MODIFIERKEYS_FLAGS.MK_MBUTTON;
        if (s_portableModifierKeys.HasFlag(Keys.Shift)) keys |= (nint)MODIFIERKEYS_FLAGS.MK_SHIFT;
        if (s_portableModifierKeys.HasFlag(Keys.Control)) keys |= (nint)MODIFIERKEYS_FLAGS.MK_CONTROL;
        target.SendPortableWindowTargetMessage(message, (WPARAM)(nuint)keys, PARAM.FromLowHigh(location.X, location.Y));

        // The default processing of the release sends this on Windows.
        if (message == PInvokeCore.WM_RBUTTONUP && IsCurrentPortablePointerInput(inputVersion, receivingHandle)
            && IsCurrentPortablePointerTarget(target, targetHandle))
        {
            target.SendPortableWindowTargetMessage(PInvokeCore.WM_CONTEXTMENU, (WPARAM)target.HWND,
                PARAM.FromLowHigh(s_portableMousePosition.X, s_portableMousePosition.Y));
        }
    }

    private static uint? GetPortableMouseMessage(in LibreInputEvent input)
    {
        bool twice = IsNativePointerButton(input, LibreNativePointerKind.Down, out var native) && native.ClickCount == 2;
        return (input.Kind, input.Button) switch
        {
            (LibreInputEventKind.PointerMove, _) => PInvokeCore.WM_MOUSEMOVE,
            (LibreInputEventKind.PointerDown, LibrePointerButton.Primary) => twice ? PInvokeCore.WM_LBUTTONDBLCLK : PInvokeCore.WM_LBUTTONDOWN,
            (LibreInputEventKind.PointerDown, LibrePointerButton.Secondary) => twice ? PInvokeCore.WM_RBUTTONDBLCLK : PInvokeCore.WM_RBUTTONDOWN,
            (LibreInputEventKind.PointerDown, LibrePointerButton.Middle) => PInvokeCore.WM_MBUTTONDOWN,
            (LibreInputEventKind.PointerUp, LibrePointerButton.Primary) => PInvokeCore.WM_LBUTTONUP,
            (LibreInputEventKind.PointerUp, LibrePointerButton.Secondary) => PInvokeCore.WM_RBUTTONUP,
            (LibreInputEventKind.PointerUp, LibrePointerButton.Middle) => PInvokeCore.WM_MBUTTONUP,
            _ => null,
        };
    }
}
#endif
