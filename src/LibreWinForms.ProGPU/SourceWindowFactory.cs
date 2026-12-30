// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using ProGPU.Backend;
using ProGPU.Wayland;
using Silk.NET.Windowing;

namespace LibreWinForms.ProGPU;

internal static class SourceWindowFactory
{
    internal static bool UsesOwnedCocoaPopup(bool isMacOS, LibreWindowOptions options)
        => isMacOS && options.HasFlag(LibreWindowOptions.Popup);

    /// <summary>A window of the Wayland compositor, or <see langword="null"/> where the process does not use that backend.</summary>
    internal static WaylandWindow? TryCreateWayland(WindowOptions options, bool popup)
        => popup ? WaylandWindow.TryCreatePopup(options) : WaylandWindow.TryCreate(options, popupOwner: null);

    internal static IWindow Create(bool ownedCocoaPopup, WindowOptions options, Action wakeHost)
    {
        EnsureSilkPlatformsRegistered();
        return Create(ownedCocoaPopup, options, wakeHost,
            static options => Silk.NET.Windowing.Window.Create(options),
            static (options, wake) => NativePopupWindow.CreateCocoaPopupWindow(options, wake));
    }

    private static readonly Lock s_silkPlatformsLock = new();
    private static bool s_silkPlatformsRegistered;

    // Silk.NET finds its GLFW windowing and input platforms by loading their assemblies by name and creating the platform
    // by reflection, which NativeAOT cannot do ("Couldn't find a suitable window platform"). Where dynamic code is not
    // supported (NativeAOT) register them explicitly, once, before the first window; elsewhere keep Silk's own discovery,
    // as LibreWPF's window host does (SilkPlatformRegistration). A failed registration is tried again on the next use.
    // SilkMonitorService calls it too: monitors can be queried before the first window.
    internal static void EnsureSilkPlatformsRegistered()
    {
        // Without a RID-specific build, Silk.NET misses GLFW's runtimes/linux-<arch>/native folder on some distributions
        // (Ubuntu) and reports "GlfwPlatform - not applicable". LibreWPF's window host registers the same resolver.
        GlfwLibraryResolver.EnsureRegistered();

        if (System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            return;

        lock (s_silkPlatformsLock)
        {
            if (s_silkPlatformsRegistered)
                return;

            Silk.NET.Windowing.Glfw.GlfwWindowing.RegisterPlatform();
            Silk.NET.Input.Glfw.GlfwInput.RegisterPlatform();
            s_silkPlatformsRegistered = true;
        }
    }

    // Typed factory seam: tests record the actual selected options without
    // creating native windows, input contexts or GPU devices.
    internal static IWindow Create(bool ownedCocoaPopup, WindowOptions options, Action wakeHost,
        Func<WindowOptions, IWindow> ordinaryFactory,
        Func<WindowOptions, Action, IWindow> ownedFactory)
    {
        ArgumentNullException.ThrowIfNull(wakeHost);
        if (!ownedCocoaPopup)
            return ordinaryFactory(options);

        // These fields belong to the source host, not the native popup. Source
        // title metadata stays in SilkLibreWindow; display/owner binding happens
        // only through NativePopupAdmission after hidden creation.
        options = options with
        {
            IsVisible = false,
            Title = string.Empty,
            API = GraphicsAPI.None,
            IsContextControlDisabled = true,
            WindowState = WindowState.Normal,
            WindowBorder = WindowBorder.Hidden,
        };
        return ownedFactory(options, wakeHost);
    }
}
