// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Runtime.InteropServices;
using Silk.NET.Windowing;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>Whether the right Alt key is AltGr in the current X11 keyboard layout.</summary>
/// <remarks>GLFW names the key after its place, so AltGr and the right Alt key of a US keyboard look the same.</remarks>
internal static class X11AltGr
{
    private const string X11Library = "libX11.so.6";
    private const uint UseCoreKeyboard = 0x100;
    private const nuint Level3Shift = 0xfe03; // XK_ISO_Level3_Shift
    private static bool s_unavailable;
    private static int s_keyCode;

    /// <summary>Asks for the key that GLFW just reported as the right Alt key.</summary>
    internal static bool IsRightAlt(IView? window, int keyCode)
    {
        // GLFW gives the same name to more than one key code, so only the event tells which one the keyboard has.
        s_keyCode = keyCode;
        return IsRightAlt(window);
    }

    /// <summary>Asks for the right Alt key that was pressed last.</summary>
    internal static bool IsRightAlt(IView? window)
    {
        if (s_unavailable || !OperatingSystem.IsLinux() || window is not { Native.X11: { } x11 } ||
            x11.Display == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return s_keyCode is > 0 and <= byte.MaxValue &&
                XkbGetState(x11.Display, UseCoreKeyboard, out XkbState state) == 0 &&
                XkbKeycodeToKeysym(x11.Display, (byte)s_keyCode, state.Group, 0) == Level3Shift;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            s_unavailable = true;
            return false;
        }
    }

    // XkbStateRec; only the group in use is read.
    [StructLayout(LayoutKind.Sequential)]
    private struct XkbState
    {
        public byte Group, LockedGroup;
        public ushort BaseGroup, LatchedGroup;
        public byte Mods, BaseMods, LatchedMods, LockedMods, CompatState, GrabMods, CompatGrabMods, LookupMods, CompatLookupMods;
        public ushort PtrButtons;
    }

    [DllImport(X11Library)]
    private static extern int XkbGetState(IntPtr display, uint deviceSpec, out XkbState state);

    [DllImport(X11Library)]
    private static extern nuint XkbKeycodeToKeysym(IntPtr display, byte keyCode, int group, int level);
}
