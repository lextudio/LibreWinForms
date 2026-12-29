// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Runtime.InteropServices;
using Silk.NET.Input;
using Silk.NET.Windowing;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>When the system saw the mouse button that a GLFW window reports.</summary>
/// <remarks>A click counts as part of a double click by the time it took place: it may be handled much later.</remarks>
internal static class DesktopButtonTime
{
    /// <summary>Call once for a window before its first input.</summary>
    internal static void Watch(IView? view) => X11ButtonTimes.Watch(view);

    /// <summary>
    /// The time in the range of <see cref="Environment.TickCount"/>, or null where GLFW hides it: on Wayland, and for
    /// a release on X11, which GLFW also makes up when the focus is lost. Call once for each event, while it is raised.
    /// </summary>
    internal static int? Read(IView view, MouseButton button, bool pressed) =>
        OperatingSystem.IsWindows() ? GetMessageTime() :
        pressed ? X11ButtonTimes.Take(view, button) : null;

    // The time of the message that GLFW is handling.
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetMessageTime();
}
