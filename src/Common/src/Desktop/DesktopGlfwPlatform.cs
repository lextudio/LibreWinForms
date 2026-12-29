// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using ProGPU.Backend;
using Silk.NET.GLFW;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

internal enum LinuxGlfwPlatformPreference
{
    Any,
    Wayland,
    X11
}

/// <summary>
/// Chooses the window system of GLFW on Linux. Windows Presentation Foundation and Windows Forms share it, also in one
/// process, where the first of them decides.
/// </summary>
internal static class DesktopGlfwPlatform
{
    /// <summary>"x11", "wayland" or "wayland-glfw"; the last two leave GLFW on Wayland.</summary>
    internal const string LinuxWindowingEnvironmentVariable = "PROGPU_WPF_LINUX_WINDOWING";
    private const int GlfwPlatformHint = 0x00050003;
    private const int GlfwPlatformWayland = 0x00060003;
    private const int GlfwPlatformX11 = 0x00060004;
    private static readonly object s_gate = new();
    private static bool s_configurationAttempted;

    internal static bool ConfigureBeforeFirstGlfwUse(bool x11Session)
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        DesktopTextInput.PrepareX11BeforeGlfw(x11Session);

        // Before anything below can load GLFW: a RID-less build keeps it under runtimes/linux-<arch>/native,
        // which Silk.NET does not probe on Ubuntu.
        GlfwLibraryResolver.EnsureRegistered();

        LinuxGlfwPlatformPreference preference = ResolvePreference(
            Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"),
            Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"),
            Environment.GetEnvironmentVariable("DISPLAY"),
            Environment.GetEnvironmentVariable(LinuxWindowingEnvironmentVariable));
        if (preference == LinuxGlfwPlatformPreference.Any)
        {
            return false;
        }

        lock (s_gate)
        {
            if (s_configurationAttempted || GlfwProvider.GLFW.IsValueCreated)
            {
                return false;
            }

            s_configurationAttempted = true;
            int platform = preference == LinuxGlfwPlatformPreference.X11
                ? GlfwPlatformX11
                : GlfwPlatformWayland;
            GlfwProvider.UninitializedGLFW.Value.InitHint(
                (InitHint)GlfwPlatformHint,
                platform);
            return true;
        }
    }

    internal static bool IsWaylandSession(string? sessionType, string? waylandDisplay) =>
        string.Equals(sessionType, "wayland", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrWhiteSpace(waylandDisplay);

    /// <summary>What GLFW uses. Only a Wayland session needs a choice; in an X11 session GLFW finds X11 itself.</summary>
    internal static LinuxGlfwPlatformPreference ResolvePreference(
        string? sessionType,
        string? waylandDisplay,
        string? x11Display,
        string? configuredPreference)
    {
        if (string.Equals(configuredPreference, "x11", StringComparison.OrdinalIgnoreCase))
        {
            return LinuxGlfwPlatformPreference.X11;
        }

        if (string.Equals(configuredPreference, "wayland", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(configuredPreference, "wayland-glfw", StringComparison.OrdinalIgnoreCase))
        {
            return LinuxGlfwPlatformPreference.Wayland;
        }

        if (IsWaylandSession(sessionType, waylandDisplay) && !string.IsNullOrWhiteSpace(x11Display))
        {
            // GLFW cannot position Wayland toplevels, gives popups no owner there and does not expose the
            // xdg_toplevel + input serial needed by xdg_toplevel.move. Prefer
            // XWayland when it is available so menus and drop-down lists, WPF DragMove, floating docking
            // windows, native popup ownership, and screen coordinates retain
            // their desktop semantics.
            return LinuxGlfwPlatformPreference.X11;
        }

        return LinuxGlfwPlatformPreference.Any;
    }
}
