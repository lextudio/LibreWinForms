// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Windows.Win32;

internal static partial class PInvoke
{
    /// <summary>
    ///  Whether a UI Automation client is subscribed to events.
    /// </summary>
#if LIBREWINFORMS_PORTABLE
    // The windows are not HWNDs, so UI Automation cannot find them on any system.
    public static BOOL UiaClientsAreListening() => false;
#else
    [DllImport("UIAutomationCore.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern BOOL UiaClientsAreListening();
#endif
}
