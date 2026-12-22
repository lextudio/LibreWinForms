// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace LibreWinForms.ProGPU;

/// <summary>
///  Tells the focus that moves into a view of the system inside the window (a web view, which is a child window on Windows)
///  from the focus that leaves the window. GLFW reports both as lost focus, but the form stays active in the first case, as
///  a form stays active on Windows while a child window has the keyboard. While a child holds the focus, GLFW reports nothing
///  when the user goes to another window, so the change of the foreground window is watched.
/// </summary>
internal sealed unsafe partial class WindowsChildFocus : IDisposable
{
    private const uint EventSystemForeground = 3;

    private static readonly ConcurrentDictionary<nint, WindowsChildFocus> s_watching = new(); // by their hook

    private readonly nint _window;
    private readonly Action _left;
    private nint _hook;

    /// <param name="window">The window (HWND).</param>
    /// <param name="left">Called when the focus went from a child of the window to another window.</param>
    internal WindowsChildFocus(nint window, Action left)
    {
        _window = window;
        _left = left;
    }

    /// <summary>Whether the focus that the window lost went to a child of it: then the loss is reported when it leaves that child for another window.</summary>
    internal bool TryHold()
    {
        if (GetForegroundWindow() != _window)
        {
            Release();
            return false;
        }

        if (_hook == 0)
        {
            _hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, 0, &OnForegroundChanged, 0, 0, 0);
            if (_hook == 0)
            {
                return false;
            }

            s_watching[_hook] = this;
        }

        return true;
    }

    /// <summary>The window has the focus again, or is gone.</summary>
    internal void Release()
    {
        nint hook = _hook;
        _hook = 0;
        if (hook != 0)
        {
            s_watching.TryRemove(hook, out _);
            UnhookWinEvent(hook);
        }
    }

    public void Dispose() => Release();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnForegroundChanged(nint hook, uint eventId, nint foreground, int objectId, int childId, uint thread, uint time)
    {
        // The event comes later than the change: what is in front now decides.
        if (s_watching.TryGetValue(hook, out WindowsChildFocus? focus) && GetForegroundWindow() != focus._window)
        {
            focus.Release();
            focus._left();
        }
    }


    [LibraryImport("user32")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32")]
    private static partial nint SetWinEventHook(uint first, uint last, nint module, delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void> procedure, uint process, uint thread, uint flags);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(nint hook);
}
