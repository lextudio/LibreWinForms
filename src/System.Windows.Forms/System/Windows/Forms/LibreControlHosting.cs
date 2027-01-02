// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

/// <summary>What a hosted control tree needs of the window it is in. All places are in the pixels of the tree.</summary>
public interface ILibreControlHost
{
    /// <summary>The place of the tree's origin on the screen.</summary>
    LibrePoint ScreenOrigin { get; }

    /// <summary>The part of the screen a menu at <paramref name="bounds"/> has to stay in; empty when that is not known.</summary>
    LibreRectangle GetWorkArea(LibreRectangle bounds);

    /// <summary>
    /// Creates the window of a menu. The host paints <paramref name="popup"/> with <see cref="LibreControlHosting.Paint"/>,
    /// is told of changes by <see cref="LibreControlHosting.SetInvalidated"/>, and sends input to <paramref name="events"/>.
    /// The window must not take the keyboard focus.
    /// </summary>
    ILibreWindow CreatePopup(Control popup, in LibreWindowCreateOptions options, ILibreWindowEvents events);

    /// <summary>
    /// A control of the tree asked for the keyboard while the tree does not have it. The host takes the focus and sends
    /// <see cref="LibreInputEventKind.FocusGained"/> as it does after a click.
    /// </summary>
    void RequestFocus()
    {
    }
}

/// <summary>
/// The reverse of <see cref="ILibreControlHost"/>: a control that shows the content of another UI framework, as the WPF
/// <c>ElementHost</c> does. The content has no window of its own, so the form's window asks the control on its behalf.
/// </summary>
public interface ILibreContentControl
{
    /// <summary>
    /// The cursor of the content under the pointer, or <see langword="null"/> for that of the control. After a change call
    /// <see cref="LibreControlHosting.RefreshCursor"/>.
    /// </summary>
    Cursor? ContentCursor { get; }

    /// <summary>
    /// Where the text with the keyboard focus takes text, for the input method: the caret in the pixels of the control.
    /// </summary>
    /// <returns><see langword="false"/> when nothing in the content takes text now.</returns>
    bool TryGetTextInput(out object target, out RectangleF caret, out bool isPassword, out bool isMultiline);

    /// <summary>
    /// Shows <paramref name="text"/> at the caret as text the input method is still composing; empty when it has finished.
    /// The final text arrives as ordinary characters.
    /// </summary>
    /// <param name="caret">Where the input method's own caret is in the text, or -1 to show none.</param>
    void SetComposition(string text, int caret);
}

/// <summary>
/// Lets another UI framework host a LibreWinForms control tree that has no window of its own: the host
/// draws the tree into its own surface and forwards input to it. The WPF <c>WindowsFormsHost</c> is the
/// client; controls other than <see cref="Form"/> carry logical handles, so there is no child HWND to parent.
/// </summary>
public static class LibreControlHosting
{
    /// <summary>
    /// Paints <paramref name="root"/> and its descendants with the control's origin at the graphics origin,
    /// restricted to <paramref name="clip"/> (in the control's own coordinates).
    /// </summary>
    public static void Paint(Control root, Graphics graphics, Rectangle clip)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.PaintPortableTreeInto(graphics, clip);
    }

    /// <summary>
    /// Delivers a normalized input event to the tree rooted at <paramref name="root"/>. Positions are in the
    /// root's own coordinates.
    /// </summary>
    /// <returns>
    /// For a key: whether a control used it; the host keeps the others for its own shortcuts. <see langword="true"/> for all
    /// other input.
    /// </returns>
    public static bool DispatchInput(Control root, in LibreInputEvent inputEvent)
    {
        ArgumentNullException.ThrowIfNull(root);
        return root.DispatchPortableInput(inputEvent);
    }

    /// <summary>
    /// Tells the tree rooted at <paramref name="root"/> where it is on the screen and gives it windows for its menus.
    /// <see langword="null"/> takes the host away again and closes the menus that are open.
    /// </summary>
    public static void SetHost(Control root, ILibreControlHost? host)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.SetPortableHost(host);
    }

    /// <summary>
    /// The text with the keyboard focus in the tree rooted at <paramref name="root"/>, for the input method: the host passes it
    /// on and has the composition shown. The caret is in the pixels of the tree.
    /// </summary>
    public static ILibreTextInputEvents CreateTextInput(Control root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return new PortableTextInputTarget(() => root.IsDisposed ? null : root);
    }

    /// <summary>
    /// Closes the menus of the tree rooted at <paramref name="root"/>, as when a form is left: the host's window was left, or
    /// something else in it was clicked.
    /// </summary>
    public static void CloseMenus(Control root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.NotifyPortableHostDeactivated();
    }

    /// <summary>Shows the cursor of <paramref name="control"/> after its <see cref="ILibreContentControl.ContentCursor"/> changed.</summary>
    public static void RefreshCursor(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.RefreshPortableCursor();
    }

    /// <summary>
    /// Calls <paramref name="invalidated"/> each time <paramref name="root"/> or a control in it has to be painted again,
    /// often many times for one change. It must not paint at once. <see langword="null"/> ends the calls.
    /// </summary>
    public static void SetInvalidated(Control root, Action? invalidated)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.SetPortableHostInvalidated(invalidated);
    }
}
#endif
