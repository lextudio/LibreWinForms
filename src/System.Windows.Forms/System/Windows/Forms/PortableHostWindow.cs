// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;

namespace System.Windows.Forms;

/// <summary>A window of the framework that hosts Windows Forms on this thread, as the owner of a dialog.</summary>
internal sealed class PortableHostWindow : IWin32Window
{
    private PortableHostWindow(nint handle) => Handle = handle;

    public nint Handle { get; }

    /// <summary>
    /// The host's active window, which Microsoft's Windows Forms gets from GetActiveWindow: without an owner a dialog could
    /// fall behind the window that it blocks.
    /// </summary>
    internal static IWin32Window? GetActive()
        => LibreHostWindows.GetActiveWindow(LibrePlatform.Current.ExternalWindowOwners) is { IsNull: false } window
            ? new PortableHostWindow(window.Value)
            : null;
}
#endif
