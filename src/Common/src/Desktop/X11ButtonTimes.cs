// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using ProGPU.Wayland;
using Silk.NET.Input;
using Silk.NET.Windowing;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>When the X server saw a mouse button go down.</summary>
/// <remarks>
/// GLFW takes the events from Xlib and reports a press without its time. Xlib lets a program put its own step into
/// the reading of events from the connection (XESetWireToEvent): the step here calls Xlib's and notes the time.
/// </remarks>
internal static unsafe class X11ButtonTimes
{
    private const string X11Library = "libX11.so.6";
    private const int ButtonPress = 4;
    private static readonly ButtonPressTimes s_presses = new();
    private static nint s_original;

    internal static void Watch(IView? view)
    {
        if (!OperatingSystem.IsLinux() || view?.Native?.X11 is not { } x11 || x11.Display == 0)
        {
            return;
        }

        try
        {
            delegate* unmanaged[Cdecl]<nint, XButtonEvent*, nint, int> read = &Read;
            nint previous = XESetWireToEvent(x11.Display, ButtonPress, (nint)read);
            if (previous != (nint)read)
            {
                Volatile.Write(ref s_original, previous);
            }
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException)
        {
            // Presses then count with the time at which they are handled.
        }
    }

    internal static int? Take(IView view, MouseButton button)
    {
        if (!OperatingSystem.IsLinux() || view.Native?.X11 is not { } x11)
        {
            return null;
        }

        // The buttons 4 to 7 of X are the wheel.
        uint number = button switch
        {
            MouseButton.Left => 1,
            MouseButton.Middle => 2,
            MouseButton.Right => 3,
            MouseButton.Button4 => 8,
            MouseButton.Button5 => 9,
            _ => 0,
        };
        return number == 0 ? null : s_presses.Take((nuint)x11.Window, number);
    }

    // Runs inside Xlib, which holds the lock of the display: nothing here may call Xlib again or throw.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Read(nint display, XButtonEvent* target, nint wire)
    {
        nint original;
        while ((original = Volatile.Read(ref s_original)) == 0)
        {
            // Another thread reads between the two lines of Watch.
            Thread.SpinWait(1);
        }

        int isEvent = ((delegate* unmanaged[Cdecl]<nint, XButtonEvent*, nint, int>)original)(display, target, wire);
        if (isEvent != 0 && target->Button is (>= 1 and <= 3) or 8 or 9)
        {
            s_presses.Add(target->Window, target->Button,
                InputEventClock.DisplayServer.ToTickCount(unchecked((uint)target->Time), Environment.TickCount));
        }

        return isEvent;
    }

    // Xlib.h, XButtonEvent.
    [StructLayout(LayoutKind.Sequential)]
    private struct XButtonEvent
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public nuint Window;
        public nuint Root;
        public nuint Subwindow;
        public nuint Time;
        public int X, Y, XRoot, YRoot;
        public uint State;
        public uint Button;
        public int SameScreen;
    }

    [DllImport(X11Library)]
    private static extern nint XESetWireToEvent(nint display, int eventNumber, nint procedure);
}
