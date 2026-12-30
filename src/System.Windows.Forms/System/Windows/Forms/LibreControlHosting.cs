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
    /// Closes the menus of the tree rooted at <paramref name="root"/>, as when a form is left: the host's window was left, or
    /// something else in it was clicked.
    /// </summary>
    public static void CloseMenus(Control root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.NotifyPortableHostDeactivated();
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
