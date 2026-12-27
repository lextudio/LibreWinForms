// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace Windows.Win32;

/// <summary>
///  A window over others that sees their mouse messages first, as the designer's adorner window does on Windows with a
///  WH_MOUSE hook and its answer to WM_NCHITTEST.
/// </summary>
internal interface IPortableMouseOverlay
{
    /// <summary>
    ///  The overlays with a handle on this thread; a thread hook does not see the input of other threads either.
    /// </summary>
    [ThreadStatic]
    private static List<IPortableMouseOverlay>? s_active;

    static List<IPortableMouseOverlay> Active => s_active ??= [];

    /// <summary>
    ///  Whether the mouse goes to the window below at this place in client coordinates (HTTRANSPARENT).
    /// </summary>
    bool IsTransparentAt(Point clientPoint);

    /// <summary>
    ///  Offers a mouse message for <paramref name="target"/>, a control; <see langword="true"/> keeps it from the control.
    /// </summary>
    bool FilterMouse(object target, uint message, Point screenPoint);
}
#endif
