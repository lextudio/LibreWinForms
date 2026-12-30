// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using LibreWinForms.Platform;
using OpenAvalon.Dialogs.Hosting;
using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

/// <summary>Creates and registers the source-built ProGPU/Silk.NET WinForms backend.</summary>
public static class ProGpuPlatform
{
    /// <summary>Creates the normal source backend with explicit native-dialog admission.</summary>
    public static LibrePlatformServices CreateServices(bool enableNativeModalSessions)
        => CreateServices(
            UnsupportedLibreDesktopCaptureService.Instance,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance,
            enableNativeModalSessions);

    /// <summary>Creates the backend with an explicit immutable DX12 compiler policy.</summary>
    public static LibrePlatformServices CreateServices(bool enableNativeModalSessions, WgpuDx12CompilerOptions? dx12CompilerOptions)
        => CreateServices(
            UnsupportedLibreDesktopCaptureService.Instance,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance,
            enableNativeModalSessions, dx12CompilerOptions);

    public static LibrePlatformServices CreateServices()
        => CreateServices(
            UnsupportedLibreDesktopCaptureService.Instance,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance);

    public static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture)
        => CreateServices(
            desktopCapture,
            UnsupportedLibreNativeFontInteropService.Instance,
            UnsupportedLibreNativeGraphicsInteropService.Instance);

    public static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics)
        => CreateServices(desktopCapture, nativeFonts, nativeGraphics, enableNativeModalSessions: false);

    public static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics,
        bool enableNativeModalSessions)
        => CreateServices(desktopCapture, nativeFonts, nativeGraphics, enableNativeModalSessions, null);

    private static LibrePlatformServices CreateServices(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics,
        bool enableNativeModalSessions,
        WgpuDx12CompilerOptions? dx12CompilerOptions)
    {
        ArgumentNullException.ThrowIfNull(desktopCapture);
        ArgumentNullException.ThrowIfNull(nativeFonts);
        ArgumentNullException.ThrowIfNull(nativeGraphics);
        // Before anything starts GLFW, which reads XMODIFIERS once. A Wayland session gets the windows of ProGPU.Wayland. Where
        // they cannot be used, GLFW's go to Xwayland: on Wayland itself GLFW gives a popup no owner, so no menu would open.
        global::OpenAvalon.Desktop.DesktopGlfwPlatform.ConfigureBeforeFirstGlfwUse(x11Session: true);
        ProGpuDispatcher dispatcher = new();
        ManagedLibreHandleRegistry handles = new();
        ProGpuTimerService timers = new(dispatcher);
        SilkMonitorService monitors = new();
        SilkWindowService windows = new(dispatcher, handles, monitors)
        {
            EnableNativeModalSessions = enableNativeModalSessions,
            Dx12CompilerOptions = dx12CompilerOptions,
        };
        ProGpuDragDropService dragDrop = new(dispatcher, windows);
        ProGpuPaintService painting = new(dispatcher, handles, windows);
        ProGpuPopupSurfaceService popups = new(dispatcher, windows, painting);
        ProGpuTextRendererService textRenderer = new();
        ProGpuClipboardService clipboard = new();
        ILibreFileDialogService fileDialogs = OperatingSystem.IsLinux()
            ? new PreferredLinuxLibreFileDialogService(
                new XdgDesktopPortalLibreFileDialogService(
                    dispatcher,
                    new TmdsXdgFileChooserPortal(),
                    new ProGpuXdgPortalParentWindowProvider(
                        handles,
                        new LibWaylandXdgForeignPortalParentExporter(),
                        ownsWayland: true)),
                new ZenityLibreFileDialogService(dispatcher))
            : OperatingSystem.IsMacOS()
                ? new MacOsAppKitFileDialogService(dispatcher, handles)
                : OperatingSystem.IsWindows()
                    ? new WindowsLibreFileDialogService(dispatcher, handles)
                    : UnsupportedLibreFileDialogService.Instance;
        ProGpuDesktopCaptureService captureBridge = new(desktopCapture);
        ProGpuNativeDrawingInteropService nativeBridge;
        try
        {
            nativeBridge = new ProGpuNativeDrawingInteropService(nativeFonts, nativeGraphics);
        }
        catch
        {
            captureBridge.Dispose();
            if (fileDialogs is IDisposable disposableFileDialogs)
            {
                disposableFileDialogs.Dispose();
            }

            throw;
        }

        ProGpuMessageBoxService messageBoxes = new(
            dispatcher,
            handles,
            windows,
            monitors,
            painting,
            clipboard,
            DefaultLibreSystemSettingsService.Instance,
            timers);
        return new LibrePlatformServices(
            dispatcher,
            timers,
            handles,
            windows,
            monitors,
            painting,
            captureBridge,
            nativeBridge,
            nativeBridge,
            new ProGpuVisualStyleService(),
            DefaultLibreSystemSettingsService.Instance,
            textRenderer,
            DefaultLibrePowerStatusService.Instance,
            messageBoxes,
            new ManagedLibreColorDialogService(
                dispatcher,
                handles,
                windows,
                monitors,
                painting,
                textRenderer,
                messageBoxes.CreateAppearance),
            new ManagedLibreFontDialogService(
                dispatcher,
                handles,
                windows,
                monitors,
                painting,
                textRenderer,
                new ProGpuFontCatalog(),
                messageBoxes.CreateAppearance),
            fileDialogs,
            new DefaultLibreInputLanguageService(CultureInfo.CurrentCulture),
            dragDrop,
            popups,
            clipboard);
    }

    public static void Register() => RegisterServices(CreateServices());

    public static void Register(bool enableNativeModalSessions)
        => RegisterServices(CreateServices(enableNativeModalSessions));

    public static void Register(bool enableNativeModalSessions, WgpuDx12CompilerOptions? dx12CompilerOptions)
        => RegisterServices(CreateServices(enableNativeModalSessions, dx12CompilerOptions));

    public static void Register(ILibreDesktopCaptureService desktopCapture)
        => RegisterServices(CreateServices(desktopCapture));

    public static void Register(
        ILibreDesktopCaptureService desktopCapture,
        ILibreNativeFontInteropService nativeFonts,
        ILibreNativeGraphicsInteropService nativeGraphics)
        => RegisterServices(CreateServices(desktopCapture, nativeFonts, nativeGraphics));

    private static void RegisterServices(LibrePlatformServices services)
    {
        LibrePlatform.Register(services);
        if (services.MessageBoxes is IDialogPresenter presenter) DialogPresenters.Register(presenter);
    }
}
