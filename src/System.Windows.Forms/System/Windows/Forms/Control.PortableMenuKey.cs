// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;

namespace System.Windows.Forms;

public partial class Control
{
    private Keys _portablePendingMenuKey;
    private LibreHandle _portablePendingMenuWindow;
    private uint _portableMenuInputVersion;
    private LibreInputModifiers _portableMenuKeyModifiers;

    private void TrackPortableMenuKeyInput(in LibreInputEvent input)
    {
        _portableMenuKeyModifiers = input.Modifiers;
        // Cancellation precedes application filters and callbacks. An ignored
        // chord or mouse click must not turn a later Alt release into activation.
        if (input.Kind is LibreInputEventKind.KeyDown or LibreInputEventKind.KeyUp
            or LibreInputEventKind.TextInput or LibreInputEventKind.SystemTextInput or LibreInputEventKind.PointerDown
            or LibreInputEventKind.FocusLost)
        {
            _portableMenuInputVersion++;
            if (input.Kind != LibreInputEventKind.KeyUp
                && (input.Kind != LibreInputEventKind.KeyDown
                    || ToKeys(input.Key) != _portablePendingMenuKey
                    || !IsPortableBareMenuKey(ToKeys(input.Key))))
                _portablePendingMenuKey = Keys.None;
        }
    }

    // DefWindowProc sends WM_CONTEXTMENU for Shift+F10 when it goes down and for the menu key when it is released.
    private bool TryOpenPortableContextMenu(Control target, uint messageId, Keys key, uint inputVersion, uint focusVersion)
    {
        bool opens = key == Keys.F10
            ? messageId == PInvokeCore.WM_KEYDOWN && (_portableMenuKeyModifiers & LibreInputModifiers.Shift) != 0
            : key == Keys.Apps && messageId == PInvokeCore.WM_KEYUP;
        if (!opens || inputVersion != _portableMenuInputVersion || focusVersion != _portableWindowFocusVersion
            || IsDisposed || Disposing || !IsHandleCreated
            || target.IsDisposed || target.Disposing || !target.IsHandleCreated
            || !ReferenceEquals(_portableFocusedControl ?? this, target)
            || ToolStripDropDown.GetPortableKeyboardTarget(this) is not null)
        {
            return false;
        }

        // -1 instead of a place says that it came from the keyboard.
        Message context = Message.Create(target.Handle, (int)PInvokeCore.WM_CONTEXTMENU, target.Handle, -1);
        target.WndProc(ref context);
        return true;
    }

    private bool IsPortableBareMenuKey(Keys key)
        => key == Keys.F10 ? _portableMenuKeyModifiers == LibreInputModifiers.None
            : (key is Keys.LMenu or Keys.RMenu or Keys.Menu)
                && (_portableMenuKeyModifiers & ~LibreInputModifiers.Alt) == LibreInputModifiers.None;
}
#endif
