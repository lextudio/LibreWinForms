// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Runtime.InteropServices;
using Silk.NET.Input;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>Gives the mouse back when the last button goes up.</summary>
/// <remarks>
/// GLFW captures the mouse for its window while a button is down, and lets go only after the program has handled the release.
/// A click that opens a dialog does not return until the dialog is closed: until then the first click on the title bar of the
/// dialog went to the window that still held the mouse.
/// </remarks>
internal static class WindowsMouseCapture
{
    /// <summary>Call it when a button of a GLFW window goes up, before the program is told.</summary>
    internal static void Release(IMouse mouse)
    {
        if (!OperatingSystem.IsWindows())
            return;
        foreach (MouseButton button in mouse.SupportedButtons)
        {
            if (mouse.IsButtonPressed(button))
                return;
        }

        ReleaseCapture();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ReleaseCapture();
}
