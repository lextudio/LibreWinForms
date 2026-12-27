// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
namespace Windows.Win32;

/// <summary>
///  A window target that paints over its control, as a designer does on Windows when it reads WM_PAINT.
/// </summary>
internal interface IPortablePaintTarget
{
    /// <summary>
    ///  Paints after the control and before its children; <paramref name="paint"/> is the PaintEventArgs of the control.
    /// </summary>
    void PaintOver(object paint);
}
#endif
