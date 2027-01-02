// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The windows of other frameworks in this process that can own a form or dialog: those registered with
/// <see cref="NativeWindowOwnerRegistry"/> and, on Windows, every top-level window, as for Microsoft's Windows Forms. WPF with
/// the native Windows renderer has such windows and registers none.
/// </summary>
internal static partial class ExternalWindowOwner
{
    internal static bool TryResolve(nint handle, [NotNullWhen(true)] out INativeWindowOwner? owner)
    {
        if (NativeWindowOwnerRegistry.TryResolve(handle, out owner))
        {
            return true;
        }

        owner = OperatingSystem.IsWindows() && Win32Window.IsOwnTopLevel(handle) ? new Win32Window(handle) : null;
        return owner is not null;
    }

    internal static bool TryResolveNativeHandle(nint handle, out NativeWindowHandle nativeHandle)
    {
        if (NativeWindowOwnerRegistry.TryResolveNativeHandle(handle, out nativeHandle))
        {
            return true;
        }

        if (!OperatingSystem.IsWindows() || !Win32Window.IsOwnTopLevel(handle))
        {
            return false;
        }

        nativeHandle = new Win32Window(handle).NativeHandle;
        return true;
    }

    private sealed partial class Win32Window(nint handle) : INativeWindowOwner
    {
        private const uint GaRoot = 2;

        public NativeWindowHandle NativeHandle => new(NativeWindowKind.Win32, handle, 0, "HWND");

        public bool IsAlive => IsOwnTopLevel(handle);

        public bool IsVisible => IsWindowVisible(handle);

        public bool IsEnabled => IsWindowEnabled(handle);

        // A handle of Windows Forms here is only a number, which can be that of a window of another process.
        internal static bool IsOwnTopLevel(nint window)
            => window != 0
                && GetWindowThreadProcessId(window, out uint process) != 0
                && process == (uint)Environment.ProcessId
                && GetAncestor(window, GaRoot) == window;

        public bool TrySetEnabled(bool enabled)
        {
            if (!IsAlive)
            {
                return false;
            }

            EnableWindow(handle, enabled);
            return true;
        }

        public bool TryActivate() => IsAlive && SetForegroundWindow(handle);

        [LibraryImport("user32.dll")]
        private static partial uint GetWindowThreadProcessId(nint window, out uint process);

        [LibraryImport("user32.dll")]
        private static partial nint GetAncestor(nint window, uint flags);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool IsWindowVisible(nint window);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool IsWindowEnabled(nint window);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enable);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetForegroundWindow(nint window);
    }
}
