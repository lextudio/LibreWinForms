// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.InteropServices;
using LeXtudio.UI.Hosting;
using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using ProGPU.Backend;
using ProGPU.Scene;
using ProGPU.Wayland;
using Silk.NET.Core;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.WebGPU;
using Silk.NET.Windowing;
using DrawingColor = System.Drawing.Color;

namespace LibreWinForms.ProGPU;

public sealed class SilkWindowService : ILibreWindowService, ILibreExternalWindowOwnerService, IProGpuDragInputSource, ILibreNativeWindowSource
{
    /// <summary>
    /// Explicit source ShowDialog admission. Automatic selection remains off
    /// until both source hosts and the final native application path qualify.
    /// Captured when each native window is created; never changes an active loop.
    /// </summary>
    public bool EnableNativeModalSessions { get; init; }

    /// <summary>Explicit compiler choice for newly owned devices. Null retains environment/default policy.</summary>
    public WgpuDx12CompilerOptions? Dx12CompilerOptions { get; init; }

    private readonly ProGpuDispatcher _dispatcher;
    private readonly ILibreHandleRegistry _handles;
    private readonly ILibreMonitorService _monitors;
    private readonly Lock _windowSync = new();
    private readonly HashSet<SilkLibreWindow> _windows = [];
    private readonly ProGpuReversibleDrawingStore _reversibleDrawing = new();
    private readonly ProGpuDragInputRouter _dragInput;

    public SilkWindowService(ProGpuDispatcher dispatcher, ILibreHandleRegistry handles)
        : this(dispatcher, handles, new SilkMonitorService())
    {
    }

    public SilkWindowService(
        ProGpuDispatcher dispatcher,
        ILibreHandleRegistry handles,
        ILibreMonitorService monitors)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _handles = handles ?? throw new ArgumentNullException(nameof(handles));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _dragInput = new(_handles);
    }

    public ILibreWindow Create(in LibreWindowCreateOptions options, ILibreWindowEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        ProGpuDispatcher dispatcher = (ProGpuDispatcher)_dispatcher.GetForCurrentThread();

        if (!options.Owner.IsNull
            && !TryResolveNativeOwner(_handles, options.Owner, out _))
        {
            throw new ArgumentException(
                "The owner must resolve to a live native top-level window.",
                nameof(options));
        }

        SilkLibreWindow window = new(this, dispatcher, _handles, _monitors, options, events);
        IReadOnlyList<ProGpuReversibleDrawingOperation> operations;
        lock (_windowSync)
        {
            _windows.Add(window);
            operations = _reversibleDrawing.Snapshot();
        }

        _dragInput.Register(window);

        try
        {
            if (operations.Count > 0)
            {
                window.UpdateReversibleDrawing(operations);
            }

            return window;
        }
        catch
        {
            window.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads actual native geometry for an existing window owned by this service,
    /// on that window's creating dispatcher thread. Does not create, attach,
    /// activate or change a window. Unsupported, foreign or retired handles return
    /// false with a default snapshot. Native desktop points and backing scale are
    /// returned unchanged; they are not converted to managed source coordinates.
    /// </summary>
    public bool TryGetNativeGeometrySnapshot(LibreHandle handle, out NativeWindowGeometrySnapshot snapshot)
    {
        snapshot = default;
        if (handle.IsNull || handle.Kind != LibreHandleKind.Window
            || !_handles.TryGet(handle, out SilkLibreWindow? window))
        {
            return false;
        }

        lock (_windowSync)
        {
            if (!_windows.Contains(window))
                return false;
        }

        // Do not hold the inventory lock while calling native code, and do not
        // dispatch a foreign-thread request to another window's message pump.
        if (!window.TryGetNativeGeometrySnapshot(this, handle, out NativeWindowGeometrySnapshot current)
            || !_handles.TryGet(handle, out SilkLibreWindow? registered)
            || !ReferenceEquals(registered, window))
        {
            return false;
        }

        lock (_windowSync)
        {
            if (!_windows.Contains(window))
                return false;
        }

        snapshot = current;
        return true;
    }

    internal void ToggleReversibleDrawing(ProGpuReversibleDrawingOperation operation)
    {
        SilkLibreWindow[] windows;
        IReadOnlyList<ProGpuReversibleDrawingOperation> operations;
        lock (_windowSync)
        {
            operations = _reversibleDrawing.Toggle(operation);
            windows = [.. _windows];
        }

        foreach (SilkLibreWindow window in windows)
        {
            UpdateReversibleDrawing(window, operations);
        }
    }

    internal void Unregister(SilkLibreWindow window)
    {
        lock (_windowSync)
        {
            _windows.Remove(window);
        }

        _dragInput.Unregister(window);
    }

    ProGpuDragInput IProGpuDragInputSource.BeginDrag(LibreHandle sourceWindow, IProGpuDragInputSink sink)
        => _dragInput.BeginDrag(sourceWindow, sink);

    void IProGpuDragInputSource.EndDrag(IProGpuDragInputSink sink) => _dragInput.EndDrag(sink);

    bool IProGpuDragInputSource.IsOutside(LibreHandle sourceWindow, LibrePoint screenPosition)
        => _handles.TryGet(sourceWindow, out SilkLibreWindow? window) && window.Bounds is var bounds
            && (screenPosition.X < bounds.X || screenPosition.Y < bounds.Y
                || screenPosition.X >= bounds.X + bounds.Width || screenPosition.Y >= bounds.Y + bounds.Height);

    bool IProGpuDragInputSource.TryHandToSystem(
        LibreHandle sourceWindow, ClipboardCopy copy, DropEffects allowed, Action<DropEffects> completed)
        => _handles.TryGet(sourceWindow, out SilkLibreWindow? window)
            && window.TryStartSystemDrag(copy, allowed, effect =>
            {
                _dragInput.Release(window);
                completed(effect);
            });

    Action<LibreHandle, LibrePoint, SystemDrop>? IProGpuDragInputSource.ExternalDrop { set => ExternalDrop = value; }

    internal Action<LibreHandle, LibrePoint, SystemDrop>? ExternalDrop { get; private set; }

    /// <summary>The last window that got the keyboard while it took input.</summary>
    internal SilkLibreWindow? LastActive { get; set; }

    internal ProGpuDragCancellation? PrepareDragPointerCancellation(SilkLibreWindow window)
        => _dragInput.PreparePointerCancellation(window);

    internal bool RecordDragInput(SilkLibreWindow window, in LibreInputEvent inputEvent)
        => _dragInput.Record(window, inputEvent);

    internal void RefreshReversibleDrawing(SilkLibreWindow window)
    {
        IReadOnlyList<ProGpuReversibleDrawingOperation> operations;
        lock (_windowSync)
        {
            operations = _reversibleDrawing.Snapshot();
        }

        if (operations.Count > 0)
        {
            UpdateReversibleDrawing(window, operations);
        }
    }

    private static void UpdateReversibleDrawing(
        SilkLibreWindow window,
        IReadOnlyList<ProGpuReversibleDrawingOperation> operations)
    {
        if (window.IsDisposed)
        {
            return;
        }

        ProGpuDispatcher dispatcher = window.Dispatcher;
        try
        {
            if (dispatcher.CheckAccess())
            {
                window.UpdateReversibleDrawing(operations);
            }
            else
            {
                dispatcher.Send(() => window.UpdateReversibleDrawing(operations));
            }
        }
        catch (ObjectDisposedException)
        {
            // A window can close between the inventory snapshot and dispatch.
        }
    }

    public bool IsLive(LibreHandle owner)
        => IsExternalOwnerHandle(owner)
            && ExternalWindowOwner.TryResolve(owner.Value, out _);

    public bool TryGetState(LibreHandle owner, out LibreExternalWindowOwnerState state)
    {
        if (IsExternalOwnerHandle(owner)
            && ExternalWindowOwner.TryResolve(owner.Value, out INativeWindowOwner? nativeOwner))
        {
            state = new LibreExternalWindowOwnerState(
                nativeOwner.IsVisible,
                nativeOwner.IsEnabled);
            return true;
        }

        state = default;
        return false;
    }

    public bool TrySetEnabled(LibreHandle owner, bool enabled)
        => IsExternalOwnerHandle(owner)
            && ExternalWindowOwner.TryResolve(owner.Value, out INativeWindowOwner? nativeOwner)
            && nativeOwner.TrySetEnabled(enabled);

    public bool TryActivate(LibreHandle owner)
        => IsExternalOwnerHandle(owner)
            && ExternalWindowOwner.TryResolve(owner.Value, out INativeWindowOwner? nativeOwner)
            && nativeOwner.TryActivate();

    public bool TryGetNativeWindow(LibreHandle window, out object? nativeWindow)
    {
        bool found = TryResolveNativeOwner(_handles, window, out NativeWindowHandle native);
        nativeWindow = found ? native : null;
        return found;
    }

    internal static bool TryResolveNativeOwner(
        ILibreHandleRegistry handles,
        LibreHandle owner,
        out NativeWindowHandle nativeOwner)
    {
        if (handles.TryGet(owner, out SilkLibreWindow? silkOwner))
        {
            nativeOwner = silkOwner.NativeHandle;
            return nativeOwner.IsValid;
        }

        nativeOwner = NativeWindowHandle.Empty;
        return IsExternalOwnerHandle(owner)
            && ExternalWindowOwner.TryResolveNativeHandle(owner.Value, out nativeOwner);
    }

    private static bool IsExternalOwnerHandle(LibreHandle owner)
        => !owner.IsNull && owner.Kind == LibreHandleKind.Window;
}

internal sealed partial class SilkLibreWindow : ILibreWindow, ILibreNativeViewWindow, ILibreModalWindow, ILibrePopupPlacementWindow, IProGpuLoopParticipant, INativePopupAdmissionHost, IDesktopCharacterTarget, IProGpuDragInputWindow, INativePointerTarget, IDialogFrameWindow
{
    private readonly SilkWindowService _service;
    private readonly ProGpuDispatcher _dispatcher;
    private readonly ILibreHandleRegistry _handles;
    private readonly ILibreMonitorService _monitors;
    private readonly ILibreWindowEvents _events;
    private readonly IWindow _window;
    // The same window where it is one of the Wayland compositor and not GLFW's.
    private readonly WaylandWindow? _wayland;
    private readonly bool _usesOwnedCocoaPopup;
    private readonly NativeModalWindowLifetime _modalLifetime;
    private readonly bool _enableNativeModalSessions;
    private string _title;
    private readonly SilkWindowController _controller;
    private readonly NativePopupAdmission? _popupAdmission;
    private readonly LibreWindowCoordinateMode _coordinateMode;
    private readonly bool _scaleOnDpiChange;
    private readonly bool _inputTransparent;
    private readonly ContainerVisual _paintRoot = new();
    private readonly DrawingVisual _fallbackPaintVisual = new();
    private readonly DrawingVisual _transientPaintVisual = new();
    private readonly ContainerVisual _adornerRoot = new();
    private readonly DrawingVisual _reversiblePaintVisual = new();
    private readonly Dictionary<LibreHandle, DrawingVisual> _paintLayers = [];
    private readonly ProGpuAdornerStore _adorners;
    private IInputContext? _input;
    private NativePointerInput? _nativePointerInput;
    private DesktopCharacterSequence? _characters;
    private GlfwCharacterInput? _characterInput;
    private GlfwKeyRepeat? _keyRepeat;
    private GlfwPointerCrossing? _pointerCrossing;
    private TextCoreTextInput? _textCoreInput;
    private SilkWindowAccessibility? _accessibility;
    private WindowsChildFocus? _childFocus;
    // The input method took a key on X11: the text the window makes of it is not typed.
    private bool _isKeyTakenByTextCore;
    private volatile WgpuContext? _wgpuContext;
    private Compositor? _compositor;
    private WgpuContext? _unpublishedContext;
    private Compositor? _unpublishedCompositor;
    private readonly WindowRenderBoundary _renderBoundary;
    private readonly Action _renderFrame;
    private bool _initializingRenderer;
    private bool _paintQueued;
    private float _lastPaintDpi = 96f;
    private float _lastPaintRasterDpiScale = 1f;
    private bool _presentationQueued;
    private LibreRectangle? _dirtyRectangle;
    private LibreHandle _owner;
    private bool _enabled = true;
    private IDisposable? _drops;
    private bool _showInTaskbar;
    private bool _canClose;
    private bool _canMinimize;
    private bool _canMaximize;
    private double _opacity;
    private LibreSize _minimumSize;
    private LibreSize _maximumSize;
    private LibreCursorShape _cursorShape = LibreCursorShape.Arrow;
    private bool _cursorVisible = true;
    private double _reportedDpiScale = 1.0;
    private double _reportedFramebufferScale = 1.0;
    private readonly bool _initializing = true;
    private bool _updatingPresentationGeometry;
    private bool _closed;
    private volatile bool _disposed;

    internal SilkLibreWindow(
        SilkWindowService service,
        ProGpuDispatcher dispatcher,
        ILibreHandleRegistry handles,
        ILibreMonitorService monitors,
        in LibreWindowCreateOptions options,
        ILibreWindowEvents events)
    {
        _service = service;
        _enableNativeModalSessions = service.EnableNativeModalSessions;
        _dispatcher = dispatcher;
        _handles = handles;
        _monitors = monitors;
        _events = events;
        _renderBoundary = new WindowRenderBoundary(DrainRetiredNativeWindow);
        _renderFrame = RenderFrame;
        _adorners = new ProGpuAdornerStore(_adornerRoot);
        _coordinateMode = options.CoordinateMode;
        _scaleOnDpiChange = options.ScaleOnDpiChange;
        _inputTransparent = options.Options.HasFlag(LibreWindowOptions.InputTransparent);
        _usesOwnedCocoaPopup = SourceWindowFactory.UsesOwnedCocoaPopup(OperatingSystem.IsMacOS(), options.Options);
        _title = options.Title;
        ValidateSizeConstraints(options.MinimumSize, options.MaximumSize);
        ValidateOpacity(options.Opacity);
        _paintRoot.AddChild(_fallbackPaintVisual);
        _paintRoot.AddTopmostChild(_transientPaintVisual);
        _paintRoot.AddTopmostChild(_adornerRoot);
        _paintRoot.AddTopmostChild(_reversiblePaintVisual);
        LibreRectangle nativeBounds = LibreWindowCoordinates.ToNative(
            options.Bounds,
            _coordinateMode,
            options.InitialDpiScale,
            options.InitialDpiScale);
        WindowOptions silkOptions = WindowOptions.Default with
        {
            API = GraphicsAPI.None,
            IsVisible = false,
            IsEventDriven = false,
            ShouldSwapAutomatically = false,
            VSync = false,
            FramesPerSecond = 0,
            UpdatesPerSecond = 0,
            Size = new Vector2D<int>(Math.Max(1, nativeBounds.Width), Math.Max(1, nativeBounds.Height)),
            Position = new Vector2D<int>(nativeBounds.X, nativeBounds.Y),
            Title = options.Title,
            WindowState = NativeFullscreen.Resolve(ToSilkWindowState(options.InitialState)),
            TopMost = options.Options.HasFlag(LibreWindowOptions.TopMost),
            WindowBorder = ToSilkWindowBorder(ResolveBorder(options.Options)),
        };

        _wayland = SourceWindowFactory.TryCreateWayland(silkOptions, options.Options.HasFlag(LibreWindowOptions.Popup));
        if (_wayland is not null)
        {
            _wayland.FinishDrawing = FinishDrawing;
            _window = _wayland;
        }
        else
        {
            _window = SourceWindowFactory.Create(_usesOwnedCocoaPopup, silkOptions, dispatcher.Wake);
        }
        _modalLifetime = new(_window, _usesOwnedCocoaPopup, dispatcher.Wake);
        _controller = new SilkWindowController(_window);
        _controller.SetIsPopup(options.Options.HasFlag(LibreWindowOptions.Popup));
        if (options.Options.HasFlag(LibreWindowOptions.Popup))
        {
            _popupAdmission = new NativePopupAdmission(this);
            _controller.SetTopMost(options.Options.HasFlag(LibreWindowOptions.TopMost));
        }

        _showInTaskbar = options.ShowInTaskbar;
        _canClose = options.CanClose;
        _canMinimize = options.CanMinimize;
        _canMaximize = options.CanMaximize;
        _opacity = options.Opacity;
        _minimumSize = options.MinimumSize;
        _maximumSize = options.MaximumSize;
        Handle = handles.Allocate(this, LibreHandleKind.Window);
        AttachEvents();
        try
        {
            _window.Initialize();
            if (_wayland is not null)
            {
                ClipboardHost.UseWayland(new WaylandClipboard());
                _wayland.DragDropReceived += OnWaylandDrop;
            }
            else if (OperatingSystem.IsLinux() && _window.Native?.Wayland is { } wayland)
            {
                // GLFW itself exchanges text only.
                ClipboardHost.UseWaylandDisplay(wayland.Display);
            }
            else if (OperatingSystem.IsLinux() && _window.Native?.X11 is not null)
            {
                ClipboardHost.UseX11Windows();
            }

            if (_wayland is null)
                _drops = DragDropHost.Attach(SystemWindow, dispatcher.Post, OnSystemDrop, _window.Native?.X11?.Display ?? 0);

            ApplyControllerBorder(_usesOwnedCocoaPopup ? LibreWindowBorder.Hidden : ResolveBorder(options.Options));
            if (_usesOwnedCocoaPopup)
                ApplyNativeOption(() => _controller.SetTopMost(silkOptions.TopMost), "topmost level");
            // Ordinary chrome capabilities remain optional. A borderless panel
            // has no close/minimize/maximize buttons or taskbar item to configure.
            _controller.SetCanClose(_canClose);
            _controller.SetCanMinimize(_canMinimize);
            _controller.SetCanMaximize(_canMaximize);
            ApplyWaylandFrame();
            ApplyNativeOption(() => _controller.SetOpacity(_opacity), "opacity");
            _controller.SetShowInTaskbar(_showInTaskbar);
#pragma warning disable SYSLIB5002 // Application.SetColorMode switches the system colors; the title bar goes with them.
            if (!_usesOwnedCocoaPopup && System.Drawing.SystemColors.UseAlternativeColorSet)
                ApplyTheme(dark: true);
#pragma warning restore SYSLIB5002
            _reportedDpiScale = DpiScale;
            _reportedFramebufferScale = FramebufferScale;
            ApplySizeConstraints();
            SetNativeBounds(LibreWindowCoordinates.ToNative(
                options.Bounds,
                _coordinateMode,
                _reportedDpiScale,
                _reportedFramebufferScale));
            _initializing = false;

            Owner = options.Owner;
            _dispatcher.Register(this);
            if (options.Options.HasFlag(LibreWindowOptions.Visible))
            {
                Show();
            }
        }
        catch (Exception failure)
        {
            try { ReleaseNativeWindow(); }
            catch (Exception cleanupFailure) { OwnedPopupConfiguration.AttachCleanup(failure, cleanupFailure, nameof(SilkLibreWindow)); }
            throw;
        }
    }

    public LibreHandle Handle { get; }

    internal NativeWindowHandle NativeHandle => _controller.Handle;

    // A window outside the taskbar is a tool window on Windows, with a small title bar and close button. The owner
    // keeps a dialog out of the taskbar as well, and one without an owner is in it, as a message box of Windows is.
    public void UseDialogFrame(bool dark, (System.Drawing.Color Back, System.Drawing.Color Text)? titleBar)
    {
        VerifyAccess();
        ApplyTheme(dark, titleBar);
        if (OperatingSystem.IsWindows() && _window.Native?.Win32 is { } win32)
        {
            const int ExtendedStyle = -20;
            const nint DialogModalFrame = 0x1;
            const nint ToolWindow = 0x80;
            nint style = GetWindowLongPtr(win32.Hwnd, ExtendedStyle);
            SetWindowLongPtr(win32.Hwnd, ExtendedStyle, (style & ~ToolWindow) | DialogModalFrame);
            // No icon in the title bar, as in the message box of Windows. The modal frame alone hides none that comes from
            // the window class, and the class belongs to all windows. WTA_NONCLIENT; WTNCA_NODRAWICON | WTNCA_NOSYSMENU.
            ThemeAttributeOptions noIcon = new() { Flags = 0x6, Mask = 0x6 };
            _ = SetWindowThemeAttribute(win32.Hwnd, 1, in noIcon, (uint)Marshal.SizeOf<ThemeAttributeOptions>());
            // DWMWA_CAPTION_COLOR and DWMWA_TEXT_COLOR; Windows 10 has neither and keeps its own colors.
            if (titleBar is { } colors)
            {
                int back = System.Drawing.ColorTranslator.ToWin32(colors.Back);
                int text = System.Drawing.ColorTranslator.ToWin32(colors.Text);
                _ = DwmSetWindowAttribute(win32.Hwnd, 35, in back, sizeof(int));
                _ = DwmSetWindowAttribute(win32.Hwnd, 36, in text, sizeof(int));
            }

            // The first picture can take a second or two, and until then the window would be white.
            _cloaked = SetCloak(win32.Hwnd, true);
            // SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED: the system reads the style again.
            SetWindowPos(win32.Hwnd, 0, 0, 0, 0, 0, 0x37);
        }
    }

    private void ApplyTheme(bool dark, (System.Drawing.Color Back, System.Drawing.Color Text)? titleBar = null)
    {
        _controller.SetTheme(dark ? NativeWindowTheme.Dark : NativeWindowTheme.Light);
        // The title bar that is drawn here where the compositor draws none.
        _wayland?.SetTitleBarColors(titleBar is { } colors
            ? new((uint)colors.Back.ToArgb(), (uint)colors.Text.ToArgb())
            : dark ? new(0xff303030, 0xffffffff) : default);
    }

    private void ApplyWaylandFrame() => _wayland?.SetFrameOptions(canResizeBorderless: false, _canMinimize, _canMaximize);

    private bool _cloaked;
    private int _cloakedRetries;

    // DWMWA_CLOAK: the window is there, with the focus and its input, but not on the screen.
    private static bool SetCloak(nint window, bool cloak)
    {
        int value = cloak ? 1 : 0;
        return DwmSetWindowAttribute(window, 13, in value, sizeof(int)) >= 0;
    }

    // The picture is on its way when Present returns. The window comes to the screen when the GPU has drawn it and the
    // system has composed it: the first flush can end a composition that began before.
    private void Uncloak(WgpuContext? presented)
    {
        if (!_cloaked || _window.Native?.Win32 is not { } win32) return;
        _cloaked = false;
        try
        {
            if (presented is not null)
            {
                presented.PollDevice(wait: true);
                _ = DwmFlush();
                _ = DwmFlush();
            }
        }
        finally
        {
            _ = SetCloak(win32.Hwnd, false);
        }
    }

    // A window that waits for an answer must be seen, also when no picture comes.
    private void RetryCloaked()
    {
        if (_cloaked && ++_cloakedRetries > 10) Uncloak(presented: null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ThemeAttributeOptions
    {
        public uint Flags;
        public uint Mask;
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, uint attribute, in int value, uint size);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmFlush();

    [LibraryImport("uxtheme.dll")]
    private static partial int SetWindowThemeAttribute(nint window, int attribute, in ThemeAttributeOptions options, uint size);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    internal ProGpuDispatcher Dispatcher => _dispatcher;

    /// <summary>The window as the system knows it, under Wayland its surface.</summary>
    internal nint SystemWindow => _window.Native switch
    {
        null => 0,
        { Cocoa: { } cocoa } => cocoa,
        { Win32: { } win32 } => win32.Hwnd,
        { Wayland: { } wayland } => wayland.Surface,
        { X11: { } x11 } => (nint)x11.Window,
        _ => 0,
    };

    /// <summary>Hands a drag to the system. What it says at the end may come before this returns.</summary>
    internal bool TryStartSystemDrag(ClipboardCopy copy, DropEffects allowed, Action<DropEffects> completed)
        => _wayland is not null
            ? _wayland.TryStartDrag(copy, (int)allowed, effect => completed((DropEffects)effect))
            : DragDropHost.TryStart(SystemWindow, copy, allowed, _dispatcher.Post, completed);

    private void OnWaylandDrop(WaylandDropEventArgs e)
    {
        SystemDrop drop = new(e.Step, e.Data, e.Allowed);
        OnSystemDrop(drop, e.X, e.Y);
        e.Effect = drop.Effect;
    }

    private void OnSystemDrop(DropEventArgs e)
    {
        SystemDrop drop = new(e.Step, e.Data, e.Allowed);
        OnSystemDrop(drop, e.X, e.Y);
        e.Effect = drop.Effect;
    }

    private void OnSystemDrop(SystemDrop e, double x, double y)
    {
        if (_disposed || !_enabled)
        {
            return;
        }

        LibrePoint inWindow = ToManagedPoint(new Vector2((float)x, (float)y));
        LibreRectangle bounds = Bounds;
        _service.ExternalDrop?.Invoke(Handle, new LibrePoint(bounds.X + inWindow.X, bounds.Y + inWindow.Y), e);
    }

    internal bool IsDisposed => _disposed;

    nint ILibreNativeViewWindow.NativeViewHost =>
        _disposed ? 0
            : OperatingSystem.IsMacOS() ? _window.Native?.Cocoa ?? 0
            : OperatingSystem.IsWindows() ? _window.Native?.Win32?.Hwnd ?? 0
            : 0;

    bool IProGpuDragInputWindow.IsDisposed => _disposed;
    bool IProGpuDragInputWindow.CheckAccess() => _dispatcher.CheckAccess();

    internal bool TryGetNativeGeometrySnapshot(
        SilkWindowService service,
        LibreHandle handle,
        out NativeWindowGeometrySnapshot snapshot)
    {
        snapshot = default;
        if (!CanReadNativeGeometry(service, handle)
            || !_controller.TryGetGeometrySnapshot(out NativeWindowGeometrySnapshot current)
            || !CanReadNativeGeometry(service, handle))
        {
            return false;
        }

        snapshot = current;
        return true;
    }

    private bool CanReadNativeGeometry(SilkWindowService service, LibreHandle handle)
        => ReferenceEquals(_service, service)
            && Handle == handle
            && _dispatcher.CheckAccess()
            && !_initializing
            && !_disposed
            && !_closed;

    public LibreWindowCoordinateMode CoordinateMode => _coordinateMode;

    public string Title
    {
        get => _usesOwnedCocoaPopup ? _title : _window.Title;
        set
        {
            VerifyAccess();
            ArgumentNullException.ThrowIfNull(value);
            if (!_usesOwnedCocoaPopup)
                _window.Title = value;
            _title = value;
        }
    }

    public LibreHandle Owner
    {
        get => _popupAdmission?.Owner ?? _owner;
        set
        {
            VerifyAccess();
            if (value == Handle)
            {
                throw new ArgumentException("A window cannot own itself.", nameof(value));
            }

            if (_popupAdmission is not null)
            {
                _popupAdmission.SetOwner(value);
                return;
            }

            NativeWindowHandle nativeOwner = NativeWindowHandle.Empty;
            if (!value.IsNull)
            {
                if (!SilkWindowService.TryResolveNativeOwner(_handles, value, out nativeOwner))
                {
                    throw new ArgumentException(
                        "The owner must resolve to a live native top-level window.",
                        nameof(value));
                }
            }

            if (_wayland is not null)
                _wayland.SetOwner(_wayland.Connection.FindWindow(nativeOwner.Handle));
            else
                _controller.SetParent(nativeOwner);
            _owner = value;
        }
    }

    public LibreRectangle Bounds
    {
        get => LibreWindowCoordinates.ToManaged(
            new LibreRectangle(_window.Position.X, _window.Position.Y, _window.Size.X, _window.Size.Y),
            _coordinateMode,
            DpiScale,
            FramebufferScale);
        set
        {
            VerifyAccess();
            SetNativeBounds(LibreWindowCoordinates.ToNative(
                value,
                _coordinateMode,
                DpiScale,
                FramebufferScale));
        }
    }

    bool ILibrePopupPlacementWindow.TrySetPlacementTarget(LibreRectangle target)
    {
        VerifyAccess();
        if (_wayland is null || _popupAdmission is null)
            return false;
        LibreRectangle native = LibreWindowCoordinates.ToNative(target, _coordinateMode, DpiScale, FramebufferScale);
        _wayland.SetPlacementTarget(new(native.X, native.Y, native.Width, native.Height));
        return true;
    }

    public LibreWindowState State
    {
        get => FromSilkWindowState(_window.WindowState);
        set
        {
            VerifyAccess();
            _window.WindowState = NativeFullscreen.Resolve(ToSilkWindowState(value));
        }
    }

    public bool Visible => _window.IsVisible;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            VerifyAccess();
            if (_enabled == value)
            {
                return;
            }

            if (!_usesOwnedCocoaPopup)
                _enabled = value;
            ApplyNativeOption(() => _controller.SetEnabled(value), "input permission");
            _enabled = value;
            if (!value)
            {
                DeliverInput(new LibreInputEvent(
                    LibreInputEventKind.FocusLost,
                    Timestamp(),
                    LibreInputModifiers.None,
                    LibreKey.Unknown,
                    null,
                    default,
                    default,
                    LibrePointerButton.None));
            }
        }
    }

    public bool TopMost
    {
        get => _window.TopMost;
        set
        {
            VerifyAccess();
            if (_usesOwnedCocoaPopup)
                ApplyNativeOption(() => _controller.SetTopMost(value), "topmost level");
            else
                _window.TopMost = value;
        }
    }

    public LibreWindowBorder Border
    {
        get => FromSilkWindowBorder(_window.WindowBorder);
        set
        {
            VerifyAccess();
            _window.WindowBorder = ToSilkWindowBorder(value);
            ApplyControllerBorder(value);
        }
    }

    public bool ShowInTaskbar
    {
        get => _showInTaskbar;
        set
        {
            VerifyAccess();
            if (_showInTaskbar == value)
            {
                return;
            }

            _showInTaskbar = value;
            _controller.SetShowInTaskbar(value);
        }
    }

    public bool CanMinimize
    {
        get => _canMinimize;
        set
        {
            VerifyAccess();
            if (_canMinimize == value)
            {
                return;
            }

            _canMinimize = value;
            _controller.SetCanMinimize(value);
            ApplyWaylandFrame();
        }
    }

    public bool CanMaximize
    {
        get => _canMaximize;
        set
        {
            VerifyAccess();
            if (_canMaximize == value)
            {
                return;
            }

            _canMaximize = value;
            _controller.SetCanMaximize(value);
            ApplyWaylandFrame();
        }
    }

    public bool CanClose
    {
        get => _canClose;
        set
        {
            VerifyAccess();
            if (_canClose == value)
            {
                return;
            }

            _canClose = value;
            _controller.SetCanClose(value);
        }
    }

    public double Opacity
    {
        get => _opacity;
        set
        {
            VerifyAccess();
            ValidateOpacity(value);
            if (_opacity == value)
            {
                return;
            }

            if (!_usesOwnedCocoaPopup)
                _opacity = value;
            ApplyNativeOption(() => _controller.SetOpacity(value), "opacity");
            _opacity = value;
        }
    }

    public void SetZOrder(LibreWindowZOrder value)
    {
        VerifyAccess();
        NativeWindowZOrder order = value switch
        {
            LibreWindowZOrder.Front => NativeWindowZOrder.Front,
            LibreWindowZOrder.Back => NativeWindowZOrder.Back,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown window z-order operation."),
        };
        if (_popupAdmission is not null
            && NativePopupAdmission.RequiresNonactivatingFront(NativeHandle.Kind, value))
        {
            // The pinned Win32 SetZOrder omits SWP_NOACTIVATE. Setting the same
            // topmost rank uses its existing nonactivating SetWindowPos path.
            if (!_controller.SetTopMost(TopMost))
                throw new PlatformNotSupportedException("The native host rejected nonactivating popup ordering.");
            return;
        }

        if (_usesOwnedCocoaPopup)
        {
            ApplyNativeOption(() => _controller.SetZOrder(order), "nonactivating ordering");
            return;
        }

        // The compositor opens each popup above those before it, and nothing changes that order.
        if (_popupAdmission is not null && _wayland is not null)
            return;

        bool accepted = _controller.SetZOrder(order);
        if (_popupAdmission is not null && !accepted)
            throw new PlatformNotSupportedException("The native host rejected popup ordering.");
    }

    public void SetCursor(LibreCursorShape shape)
    {
        VerifyAccess();
        _ = ToSilkStandardCursor(shape);
        _cursorShape = shape;
        ApplyCursor();
    }

    public void SetCursorVisible(bool visible)
    {
        VerifyAccess();
        if (_cursorVisible == visible)
        {
            return;
        }

        _cursorVisible = visible;
        ApplyCursor();
    }

    public void SetSizeConstraints(LibreSize minimum, LibreSize maximum)
    {
        VerifyAccess();
        ValidateSizeConstraints(minimum, maximum);
        if (!_usesOwnedCocoaPopup)
        {
            _minimumSize = minimum;
            _maximumSize = maximum;
        }

        ApplySizeConstraints(minimum, maximum);
        _minimumSize = minimum;
        _maximumSize = maximum;
    }

    public double FramebufferScale => _wayland?.Scale ?? DisplayScaleResolver.ResolveWindowFramebufferScale(_window);

    public double DpiScale => _wayland?.Scale ?? DisplayScaleResolver.ResolveWindowDisplayScale(_window, ResolveMonitorDpiScale());

    public void SetIcons(IReadOnlyList<LibreWindowIcon> icons)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(icons);
        if (icons.Count == 0)
        {
            _window.SetWindowIcon(default);
            return;
        }

        RawImage[] rawImages = new RawImage[icons.Count];
        byte[][] pixelBuffers = new byte[icons.Count][];
        for (int index = 0; index < icons.Count; index++)
        {
            LibreWindowIcon icon = icons[index]
                ?? throw new ArgumentException("Window icon collections cannot contain null entries.", nameof(icons));
            byte[] pixels = new byte[icon.PixelByteLength];
            icon.CopyPixelsTo(pixels);
            pixelBuffers[index] = pixels;
            rawImages[index] = new RawImage(icon.Width, icon.Height, pixels);
        }

        _window.SetWindowIcon(rawImages);
        GC.KeepAlive(pixelBuffers);
    }

    public void Show()
    {
        VerifyAccess();
        _modalLifetime.BeforeShow();
        if (_popupAdmission is not null)
        {
            _popupAdmission.Show();
            // As below: what a surface showed is gone once it was hidden.
            if (_wayland is not null)
                RequestPaint(dirtyRectangle: null);
        }
        else
        {
            _window.IsVisible = true;
            // A Wayland compositor maps a surface only once it has a frame, and sends no expose or resize to
            // ask for one: without this first paint the window never appears, never gets the keyboard focus,
            // and so nothing in it ever asks for a paint.
            RequestPaint(dirtyRectangle: null);
        }
    }

    public void Hide()
    {
        VerifyAccess();
        _modalLifetime.Hide();
    }

    public void Activate()
    {
        VerifyAccess();
        if (_popupAdmission is not null)
            throw new InvalidOperationException("A nonactivating popup cannot take native focus.");
        _window.Focus();
    }

    public void Close()
    {
        VerifyAccess();
        _modalLifetime.Close();
    }

    bool ILibreModalWindow.BeginModalDialog()
    {
        VerifyAccess();
        // Wayland: only a window the compositor knows as modal keeps the keyboard when its owner is clicked.
        _wayland?.SetModal();
        if (!_enableNativeModalSessions) return false;
        if (_popupAdmission is not null)
            throw new InvalidOperationException("A nonactivating popup cannot become a modal dialog.");
        _modalLifetime.BeginDialog();
        return true;
    }

    void ILibreModalWindow.ReleaseModalDialog(Action completed)
    {
        // Source cleanup may arrive after logical source disposal. The existing
        // dispatcher retirement still owns this exact native/input/render host.
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("Native modal release belongs to the creating dispatcher.");
        _modalLifetime.ReleaseDialog(completed);
    }

    public void Dispose() => ReleaseNativeWindow();

    void INativePopupAdmissionHost.VerifyAccess() => VerifyAccess();

    // A compositor may close a popup at once, or not answer at all.
    bool INativePopupAdmissionHost.MayStayHidden => _wayland is not null;

    bool INativePopupAdmissionHost.TryResolveOwner(LibreHandle owner, out NativeWindowHandle nativeOwner)
    {
        if (_handles.TryGet(owner, out SilkLibreWindow? silkOwner))
        {
            if (silkOwner.IsDisposed || !silkOwner.Dispatcher.CheckAccess())
            {
                nativeOwner = NativeWindowHandle.Empty;
                return false;
            }

            return SilkWindowService.TryResolveNativeOwner(_handles, owner, out nativeOwner);
        }

        if (!SilkWindowService.TryResolveNativeOwner(_handles, owner, out nativeOwner))
            return false;
        // The external registry proves a live native identity, not its X11
        // display-thread serialization. Do not borrow an unqualified XID.
        if (nativeOwner.Kind == NativeWindowKind.X11)
        {
            nativeOwner = NativeWindowHandle.Empty;
            return false;
        }

        return true;
    }

    bool INativePopupAdmissionHost.PrepareOwner(NativeWindowHandle owner)
        => _wayland is not null ? BindWaylandOwner(owner) : NativePopupWindow.TryPrepareOwner(owner, _window);

    private bool BindWaylandOwner(NativeWindowHandle owner)
        => _wayland!.Connection.FindWindow(owner.Handle) is { } parent && _wayland.SetPopupParent(parent);

    bool INativePopupAdmissionHost.ClearOwner()
        => _wayland is not null ? _wayland.SetPopupParent(null) : _controller.SetParent(NativeWindowHandle.Empty);

    bool INativePopupAdmissionHost.ShowOwned(NativeWindowHandle owner, Action showWithoutActivation)
    {
        if (_wayland is null)
            return NativePopupWindow.TryShowOwned(owner, _window, showWithoutActivation);
        if (!BindWaylandOwner(owner))
            return false;
        showWithoutActivation();
        return true;
    }

    void INativePopupAdmissionHost.ShowWithoutActivation()
    {
        RequireOwnedModalInput();
        EnsureRenderer();
        RequireOwnedModalInput();
        // The actual provider owns nonactivation and callback-safe native identity.
        // An owned panel must never enter the GLFW visibility path. A Wayland popup never takes the focus.
        if (_wayland is not null)
        {
            _wayland.IsVisible = true;
            return;
        }

        NativePopupWindow.ShowWithoutActivation(_window);
    }

    private void RequireOwnedModalInput()
    {
        if (!_usesOwnedCocoaPopup)
            return;

        IInputContext? input = _input;
        NativePointerInput? subscription = _nativePointerInput;
        ApplyNativeOption(
            () => input is INativePointerInputContext
                && subscription is not null && subscription.Owns(input)
                && NativePopupWindow.SupportsModalInput(_window, input)
                && ReferenceEquals(input, _input)
                && ReferenceEquals(subscription, _nativePointerInput),
            "session-owned native pointer input");
    }

    void INativePopupAdmissionHost.Discard() => ReleaseNativeWindow();

    private void ReleaseNativeWindow()
    {
        if (_disposed)
            return;
        VerifyAccess();
        _disposed = true;
        Exception? firstFailure = null;
        void Release(Action release)
        {
            try { release(); }
            catch (Exception failure) { firstFailure ??= failure; }
        }

        // A rejected/partially initialized window must never leave a native
        // surface, character callback or logical handle behind, even if another
        // cleanup operation or a user callback fails.
        Release(() => _service.Unregister(this));
        if (ReferenceEquals(_service.LastActive, this)) _service.LastActive = null;
        Release(() => _dispatcher.Unregister(this));
        Release(() => { _textCoreInput?.Dispose(); _textCoreInput = null; });
        Release(() => { _childFocus?.Dispose(); _childFocus = null; });
        Release(() => { _drops?.Dispose(); _drops = null; });
        if (_wayland is not null) _wayland.DragDropReceived -= OnWaylandDrop;
        // AppKit keeps the elements of the view: they must not ask a window that is gone.
        Release(() => { _accessibility?.Dispose(); _accessibility = null; });
        // Hide without destroying a surface that failed GPU cleanup may still own.
        Release(_modalLifetime.Retire);
        // Logical source teardown is complete, but the native view can still be
        // leased or inside a callback. The dispatcher retains it until the
        // provider confirms retirement, including after an initial failure.
        Release(() => _dispatcher.RetireNativeWindow(_window, ReleaseRenderingResources,
            CanReleaseRenderingResources));
        Release(() => _handles.Release(Handle));
        Release(RaiseClosed);
        if (firstFailure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstFailure).Throw();
    }

    private void ReleaseRenderingResources()
    {
        // Modal/native callback ownership must end before removing its input
        // callbacks or releasing rendering and the view. Keep failed cleanup
        // owners for the same creating-thread queue retry.
        _nativePointerInput?.Dispose();
        _nativePointerInput = null;
        _characterInput?.Dispose();
        _characterInput = null;
        _keyRepeat?.Dispose();
        _keyRepeat = null;
        _pointerCrossing?.Dispose();
        _pointerCrossing = null;
        _input?.Dispose();
        _input = null;
        _controller.Dispose();
        // PaintRequested may retire the window while its Graphics/frame still
        // records into these visuals. Clear only after that scope completes.
        foreach (DrawingVisual visual in _paintLayers.Values)
            visual.Context.Clear();
        _paintLayers.Clear();
        _adorners.Clear();
        _fallbackPaintVisual.Context.Clear();
        _transientPaintVisual.Context.Clear();
        _reversiblePaintVisual.Context.Clear();
        _paintRoot.ClearChildren();

        ReleaseUnpublishedRenderer();
        _keptFrame.Dispose();
        // A failed compositor still owns its device. Retain that exact context
        // rather than destroying a dependency of failed cleanup.
        _compositor?.Dispose();
        _compositor = null;
        _wgpuContext?.Dispose();
        _wgpuContext = null;
    }

    private void ReleaseUnpublishedRenderer()
    {
        _unpublishedCompositor?.Dispose();
        _unpublishedCompositor = null;
        _unpublishedContext?.Dispose();
        _unpublishedContext = null;
    }

    private bool CanReleaseRenderingResources()
        => !_renderBoundary.IsActive && !_initializingRenderer && _modalLifetime.CanRetire();

    private void DrainRetiredNativeWindow()
    {
        if (_disposed)
            _dispatcher.DrainNativeWindowRetirements();
    }

    internal void RequestPaint(LibreRectangle? dirtyRectangle)
    {
        VerifyAccess();
        if (_paintQueued && _dirtyRectangle is { } existing && dirtyRectangle is { } added)
        {
            _dirtyRectangle = Union(existing, added);
        }
        else
        {
            _dirtyRectangle = dirtyRectangle;
        }

        _paintQueued = true;
        _dispatcher.Wake();
    }

    internal void UpdateReversibleDrawing(
        IReadOnlyList<ProGpuReversibleDrawingOperation> operations)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        VerifyAccess();
        _reversiblePaintVisual.Context.Clear();

        LibreRectangle windowBounds = Bounds;
        if (windowBounds.Width > 0 && windowBounds.Height > 0 && operations.Count > 0)
        {
            float dpi = DrawingDpi;
            using Graphics graphics = Graphics.FromProGpuDrawingContext(
                _reversiblePaintVisual.Context,
                new RectangleF(0f, 0f, windowBounds.Width, windowBounds.Height),
                Matrix4x4.Identity, dpi, dpi);
            graphics.SetClip(new RectangleF(0f, 0f, windowBounds.Width, windowBounds.Height));

            foreach (ProGpuReversibleDrawingOperation operation in operations)
            {
                DrawReversibleOperation(graphics, windowBounds, operation);
            }
        }

        _reversiblePaintVisual.Size = new Vector2(windowBounds.Width, windowBounds.Height);
        _reversiblePaintVisual.Invalidate();
        _presentationQueued = true;
        _dispatcher.Wake();
    }

    private static void DrawReversibleOperation(
        Graphics graphics,
        LibreRectangle windowBounds,
        ProGpuReversibleDrawingOperation operation)
    {
        DrawingColor backColor = DrawingColor.FromArgb(operation.BackColor.Value);
        DrawingColor feedbackColor = backColor.GetBrightness() < 0.5f ? DrawingColor.White : DrawingColor.Black;

        switch (operation.Kind)
        {
            case ProGpuReversibleDrawingKind.Frame:
                DrawReversibleFrame(graphics, windowBounds, operation, feedbackColor);
                break;
            case ProGpuReversibleDrawingKind.Line:
                using (Pen pen = new(feedbackColor))
                {
                    graphics.DrawLine(
                        pen,
                        operation.Start.X - windowBounds.X,
                        operation.Start.Y - windowBounds.Y,
                        operation.End.X - windowBounds.X,
                        operation.End.Y - windowBounds.Y);
                }

                break;
            case ProGpuReversibleDrawingKind.FillRectangle:
                if (operation.Rectangle.Width <= 0 || operation.Rectangle.Height <= 0)
                {
                    break;
                }

                using (HatchBrush brush = new(HatchStyle.Percent50, feedbackColor, DrawingColor.Transparent))
                {
                    graphics.FillRectangle(
                        brush,
                        operation.Rectangle.X - windowBounds.X,
                        operation.Rectangle.Y - windowBounds.Y,
                        operation.Rectangle.Width,
                        operation.Rectangle.Height);
                }

                break;
            default:
                throw new InvalidOperationException($"Unknown reversible drawing kind: {operation.Kind}.");
        }
    }

    private static void DrawReversibleFrame(
        Graphics graphics,
        LibreRectangle windowBounds,
        ProGpuReversibleDrawingOperation operation,
        DrawingColor feedbackColor)
    {
        if (operation.Rectangle.Width <= 0 || operation.Rectangle.Height <= 0)
        {
            return;
        }

        float width = operation.FrameStyle == LibreReversibleFrameStyle.Thick ? 2f : 1f;
        using Pen pen = new(feedbackColor, width);
        if (operation.FrameStyle == LibreReversibleFrameStyle.Dashed)
        {
            pen.DashStyle = DashStyle.Dot;
        }

        graphics.DrawRectangle(
            pen,
            operation.Rectangle.X - windowBounds.X,
            operation.Rectangle.Y - windowBounds.Y,
            Math.Max(0, operation.Rectangle.Width - 1),
            Math.Max(0, operation.Rectangle.Height - 1));
    }

    public void PresentPendingPaint()
    {
        VerifyAccess();
        if (_renderBoundary.IsActive)
            return;
        const int maxImmediateAttempts = 3;
        for (int attempt = 0;
             !_disposed && attempt < maxImmediateAttempts && (_paintQueued || _presentationQueued);
             attempt++)
        {
            _window.DoRender();
        }
    }

    private (float LayoutDpi, float RasterScale) DrawingResolution
    {
        get
        {
            double scale = DpiScale;
            return _coordinateMode == LibreWindowCoordinateMode.DevicePixels
                ? (LibreWindowCoordinates.ToDeviceDpi(scale), 1f)
                : (96f, (float)scale);
        }
    }

    private float DrawingDpi => DrawingResolution.LayoutDpi;

    internal Graphics CreateGraphics(
        LibrePoint origin,
        LibreRectangle clipRectangle)
    {
        EnsureRenderer();
        WgpuContext targetContext = _wgpuContext
            ?? throw new InvalidOperationException("The ProGPU window drawing context is not initialized.");
        DrawingContext recording = new();
        int infrastructureCommandCount = 0;
        var resolution = DrawingResolution;
        Graphics graphics = Graphics.FromProGpuDrawingContext(
            recording,
            ToDrawingRectangle(clipRectangle),
            Matrix4x4.CreateTranslation(origin.X, origin.Y, 0f),
            resolution.LayoutDpi, resolution.LayoutDpi, resolution.RasterScale,
            targetContext,
            intention => FlushGraphics(recording, infrastructureCommandCount, intention),
            () => CompleteGraphics(recording, infrastructureCommandCount));
        ApplyLocalClip(graphics, origin, clipRectangle);
        // Disposing Graphics balances the initial clip with one pop command.
        infrastructureCommandCount = checked(recording.Commands.Count + 1);
        return graphics;
    }

    internal Graphics CreateAdornerGraphics(
        LibreAdornerId adorner,
        LibreRectangle bounds,
        LibreRectangle clipRectangle)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (adorner.IsNull)
        {
            throw new ArgumentException("An adorner identity cannot be null.", nameof(adorner));
        }

        if (bounds.Width < 0 || bounds.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), "Adorner dimensions cannot be negative.");
        }

        EnsureRenderer();
        WgpuContext targetContext = _wgpuContext
            ?? throw new InvalidOperationException("The ProGPU window drawing context is not initialized.");
        DrawingContext recording = new();
        var resolution = DrawingResolution;
        Graphics graphics = Graphics.FromProGpuDrawingContext(
            recording,
            new RectangleF(0f, 0f, bounds.Width, bounds.Height),
            Matrix4x4.Identity,
            resolution.LayoutDpi, resolution.LayoutDpi, resolution.RasterScale,
            targetContext,
            completed: () => CompleteAdornerGraphics(adorner, bounds, clipRectangle, recording));
        graphics.SetClip(new RectangleF(
            clipRectangle.X - bounds.X,
            clipRectangle.Y - bounds.Y,
            clipRectangle.Width,
            clipRectangle.Height));
        return graphics;
    }

    internal void RemoveAdorner(LibreAdornerId adorner)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (adorner.IsNull)
        {
            throw new ArgumentException("An adorner identity cannot be null.", nameof(adorner));
        }

        void RemoveOnDispatcher()
        {
            if (!_adorners.Remove(adorner))
            {
                return;
            }

            _presentationQueued = true;
            _dispatcher.Wake();
        }

        if (_dispatcher.CheckAccess())
        {
            RemoveOnDispatcher();
        }
        else
        {
            _dispatcher.Send(RemoveOnDispatcher);
        }
    }

    private void CompleteAdornerGraphics(
        LibreAdornerId adorner,
        LibreRectangle bounds,
        LibreRectangle clipRectangle,
        DrawingContext recording)
    {
        void CommitOnDispatcher()
        {
            try
            {
                if (_disposed)
                {
                    return;
                }

                _adorners.Commit(adorner, bounds, clipRectangle, recording);
                _presentationQueued = true;
                _dispatcher.Wake();
            }
            finally
            {
                recording.Clear();
            }
        }

        if (_dispatcher.CheckAccess())
        {
            CommitOnDispatcher();
            return;
        }

        try
        {
            _dispatcher.Post(CommitOnDispatcher);
        }
        catch (ObjectDisposedException)
        {
            recording.Clear();
        }
        catch
        {
            recording.Clear();
            throw;
        }
    }

    private void FlushGraphics(
        DrawingContext recording,
        int infrastructureCommandCount,
        FlushIntention intention)
    {
        void FlushOnDispatcher()
        {
            if (_disposed || recording.Commands.Count <= infrastructureCommandCount)
            {
                recording.Clear();
            }
            else
            {
                CommitGraphics(recording);
            }

            if (!_disposed && intention == FlushIntention.Sync)
            {
                PresentPendingPaint();
            }
        }

        if (_dispatcher.CheckAccess())
        {
            FlushOnDispatcher();
            return;
        }

        try
        {
            _dispatcher.Send(FlushOnDispatcher);
        }
        catch (ObjectDisposedException)
        {
            recording.Clear();
        }
        catch
        {
            recording.Clear();
            throw;
        }
    }

    internal static Graphics CreateDetachedGraphics(
        LibrePoint origin,
        LibreRectangle clipRectangle)
    {
        DrawingContext recording = new();
        Graphics graphics = Graphics.FromProGpuDrawingContext(
            recording,
            ToDrawingRectangle(clipRectangle),
            Matrix4x4.CreateTranslation(origin.X, origin.Y, 0f),
            () => recording.Clear());
        ApplyLocalClip(graphics, origin, clipRectangle);
        return graphics;
    }

    private void CompleteGraphics(
        DrawingContext recording,
        int infrastructureCommandCount)
    {
        if (_disposed || recording.Commands.Count <= infrastructureCommandCount)
        {
            recording.Clear();
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            CommitGraphics(recording);
            return;
        }

        try
        {
            _dispatcher.Post(() => CommitGraphics(recording));
        }
        catch (ObjectDisposedException)
        {
            recording.Clear();
        }
        catch
        {
            recording.Clear();
            throw;
        }
    }

    private void CommitGraphics(DrawingContext recording)
    {
        try
        {
            if (_disposed)
            {
                return;
            }

            _transientPaintVisual.Context.Append(recording);
            _transientPaintVisual.Invalidate();
            _presentationQueued = true;
            _dispatcher.Wake();
        }
        finally
        {
            recording.Clear();
        }
    }

    private static RectangleF ToDrawingRectangle(LibreRectangle rectangle)
        => new(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);

    private static void ApplyLocalClip(
        Graphics graphics,
        LibrePoint origin,
        LibreRectangle clipRectangle)
        => graphics.SetClip(new RectangleF(
            clipRectangle.X - origin.X,
            clipRectangle.Y - origin.Y,
            clipRectangle.Width,
            clipRectangle.Height));

    void IProGpuLoopParticipant.Pump()
    {
        if (_disposed)
        {
            return;
        }

        _modalLifetime.Pump();
        if (_disposed)
            return;
        _characters?.Flush();
        if (_disposed)
            return;
        _window.DoUpdate();
        if (_disposed)
            return;
        _textCoreInput?.Update();
        if (_disposed)
            return;
        if ((_paintQueued || _presentationQueued) && Visible)
        {
            _window.DoRender();
        }
    }

    int IProGpuLoopParticipant.WaitTime
        => !_disposed && (_paintQueued || _presentationQueued) && Visible ? 0 : int.MaxValue;

    bool IProGpuLoopParticipant.TakesNativeEvents => !_disposed;

    private static LibreWindowBorder ResolveBorder(LibreWindowOptions options)
    {
        if (!options.HasFlag(LibreWindowOptions.Decorated))
        {
            return LibreWindowBorder.Hidden;
        }

        return options.HasFlag(LibreWindowOptions.Resizable)
            ? LibreWindowBorder.Resizable
            : LibreWindowBorder.Fixed;
    }

    private void ApplyControllerBorder(LibreWindowBorder border)
    {
        _controller.SetDecorations(border == LibreWindowBorder.Hidden
            ? NativeWindowDecorations.None
            : NativeWindowDecorations.Full);
        _controller.SetCanResize(border == LibreWindowBorder.Resizable);
    }

    private static WindowBorder ToSilkWindowBorder(LibreWindowBorder border)
        => border switch
        {
            LibreWindowBorder.Hidden => WindowBorder.Hidden,
            LibreWindowBorder.Fixed => WindowBorder.Fixed,
            LibreWindowBorder.Resizable => WindowBorder.Resizable,
            _ => throw new ArgumentOutOfRangeException(nameof(border), border, "Unknown window border mode."),
        };

    private static LibreWindowBorder FromSilkWindowBorder(WindowBorder border)
        => border switch
        {
            WindowBorder.Hidden => LibreWindowBorder.Hidden,
            WindowBorder.Fixed => LibreWindowBorder.Fixed,
            WindowBorder.Resizable => LibreWindowBorder.Resizable,
            _ => throw new ArgumentOutOfRangeException(nameof(border), border, "Unknown Silk.NET window border mode."),
        };

    private static WindowState ToSilkWindowState(LibreWindowState state)
        => state switch
        {
            LibreWindowState.Normal => WindowState.Normal,
            LibreWindowState.Minimized => WindowState.Minimized,
            LibreWindowState.Maximized => WindowState.Maximized,
            LibreWindowState.FullScreen => WindowState.Fullscreen,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown window state."),
        };

    private static LibreWindowState FromSilkWindowState(WindowState state)
        => state switch
        {
            WindowState.Normal => LibreWindowState.Normal,
            WindowState.Minimized => LibreWindowState.Minimized,
            WindowState.Maximized => LibreWindowState.Maximized,
            WindowState.Fullscreen => LibreWindowState.FullScreen,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown Silk.NET window state."),
        };

    private void SetNativeBounds(LibreRectangle bounds)
    {
        ApplyNativeOption(() =>
        {
            // The owned provider reads actual geometry after each mutation and
            // rejects failed/stale native identity; do not publish requested bounds.
            _window.Position = new Vector2D<int>(bounds.X, bounds.Y);
            _window.Size = new Vector2D<int>(Math.Max(1, bounds.Width), Math.Max(1, bounds.Height));
            return true;
        }, "content geometry");
    }

    private void ApplyNativeOption(Func<bool> configure, string option)
    {
        if (_usesOwnedCocoaPopup)
            OwnedPopupConfiguration.Apply(configure,
                () => !_disposed && !_closed && _window.IsInitialized && !_window.IsClosing,
                ReleaseNativeWindow, option);
        else
            _ = configure();
    }

    private double ResolveMonitorDpiScale()
    {
        try
        {
            LibreRectangle nativeBounds = new(
                _window.Position.X,
                _window.Position.Y,
                _window.Size.X,
                _window.Size.Y);
            return _monitors.GetNearest(nativeBounds).DpiScale;
        }
        catch (PlatformNotSupportedException)
        {
            return FramebufferScale;
        }
    }

    private void AttachEvents()
    {
        _window.Load += OnLoad;
        _window.Render += OnRender;
        _window.Resize += _ =>
        {
            PlaceFilledWindow();
            NotifyBoundsChanged();
        };
        _window.FramebufferResize += _ => OnPresentationGeometryChanged();
        _window.Move += _ =>
        {
            if (!NotifyPresentationScaleChanged())
            {
                NotifyBoundsChanged();
            }
        };
        _window.StateChanged += OnStateChanged;
        _window.FocusChanged += OnFocusChanged;
        _window.Closing += OnClosing;
    }

    private void OnFocusChanged(bool focused)
    {
        if (OperatingSystem.IsWindows())
        {
            if (focused)
            {
                _childFocus?.Release();
            }
            else if (!_disposed && _window.Native?.Win32?.Hwnd is { } window && window != 0)
            {
                _childFocus ??= new WindowsChildFocus(window, () => EmitInput(LibreInputEventKind.FocusLost));
                if (_childFocus.TryHold())
                {
                    return; // a view inside the window has the focus: the form is still active
                }
            }
        }

        // Windows does not activate a disabled window. The window managers of Linux do, after a click on the owner of a dialog:
        // the dialog takes the keyboard back.
        if (focused && OperatingSystem.IsLinux())
        {
            if (_enabled)
                _service.LastActive = this;
            else if (_service.LastActive is { _disposed: false, _enabled: true, Visible: true } dialog)
                dialog._window.Focus();
        }

        EmitInput(focused ? LibreInputEventKind.FocusGained : LibreInputEventKind.FocusLost);
    }

    private Vector2D<int>? _placeBeforeFilling;

    /// <summary>
    /// A Wayland window does not learn where it is, but one that fills its screen ends where the screen does. With that place
    /// the menus know how much room there is for them.
    /// </summary>
    private void PlaceFilledWindow()
    {
        if (_wayland is null || _initializing)
            return;
        if (_window.WindowState is not (WindowState.Maximized or WindowState.Fullscreen))
        {
            if (_placeBeforeFilling is { } place && _window.WindowState == WindowState.Normal)
            {
                _placeBeforeFilling = null;
                _window.Position = place;
            }

            return;
        }

        _placeBeforeFilling ??= _window.Position;
        LibreRectangle screen = _monitors.GetNearest(new(_window.Position.X, _window.Position.Y, _window.Size.X, _window.Size.Y)).Bounds;
        _window.Position = new(screen.Right - _window.Size.X, screen.Bottom - _window.Size.Y);
    }

    private void OnStateChanged(WindowState state)
    {
        PlaceFilledWindow();
        if (!_initializing)
        {
            _events.StateChanged(FromSilkWindowState(state));
        }
    }

    private void OnPresentationGeometryChanged()
    {
        if (_initializing)
        {
            return;
        }

        NotifyPresentationScaleChanged();
        RequestPaint(dirtyRectangle: null);
    }

    private void NotifyBoundsChanged()
    {
        if (!_initializing && !_updatingPresentationGeometry)
        {
            _events.BoundsChanged(Bounds);
            _service.RefreshReversibleDrawing(this);
        }
    }

    private bool NotifyPresentationScaleChanged()
    {
        if (_initializing)
        {
            return false;
        }

        double dpiScale = DpiScale;
        double framebufferScale = FramebufferScale;
        bool dpiChanged = Math.Abs(dpiScale - _reportedDpiScale) >= 0.0001;
        bool framebufferChanged = Math.Abs(framebufferScale - _reportedFramebufferScale) >= 0.0001;
        if (!dpiChanged && !framebufferChanged)
        {
            return false;
        }

        double oldDpiScale = _reportedDpiScale;
        double oldFramebufferScale = _reportedFramebufferScale;
        _reportedDpiScale = dpiScale;
        _reportedFramebufferScale = framebufferScale;
        ResizeForPresentationScale(
            oldDpiScale,
            oldFramebufferScale,
            dpiScale,
            framebufferScale,
            dpiChanged);
        ApplySizeConstraints();
        _events.BoundsChanged(Bounds);
        _service.RefreshReversibleDrawing(this);

        if (dpiChanged)
        {
            _events.PresentationScaleChanged(dpiScale);
        }

        return true;
    }

    private void ResizeForPresentationScale(
        double oldDpiScale,
        double oldFramebufferScale,
        double newDpiScale,
        double newFramebufferScale,
        bool dpiChanged)
    {
        bool preserveLogicalSize = _coordinateMode == LibreWindowCoordinateMode.Logical;
        if (!preserveLogicalSize && _scaleOnDpiChange && !dpiChanged)
        {
            return;
        }

        LibreRectangle oldManagedSize = LibreWindowCoordinates.ToManaged(
            new LibreRectangle(0, 0, _window.Size.X, _window.Size.Y),
            _coordinateMode,
            oldDpiScale,
            oldFramebufferScale);
        int desiredWidth = preserveLogicalSize || !_scaleOnDpiChange
            ? oldManagedSize.Width
            : ScaleForDpi(oldManagedSize.Width, newDpiScale, oldDpiScale);
        int desiredHeight = preserveLogicalSize || !_scaleOnDpiChange
            ? oldManagedSize.Height
            : ScaleForDpi(oldManagedSize.Height, newDpiScale, oldDpiScale);
        LibreRectangle nativeSize = LibreWindowCoordinates.ToNative(
            new LibreRectangle(0, 0, desiredWidth, desiredHeight),
            _coordinateMode,
            newDpiScale,
            newFramebufferScale);
        if (_window.Size.X != nativeSize.Width || _window.Size.Y != nativeSize.Height)
        {
            _updatingPresentationGeometry = true;
            try
            {
                ApplyNativeOption(() =>
                {
                    _window.Size = new Vector2D<int>(Math.Max(1, nativeSize.Width), Math.Max(1, nativeSize.Height));
                    return true;
                }, "presentation size");
            }
            finally
            {
                _updatingPresentationGeometry = false;
            }
        }
    }

    private static int ScaleForDpi(int value, double newDpiScale, double oldDpiScale)
        => checked((int)Math.Round(value * newDpiScale / oldDpiScale, MidpointRounding.AwayFromZero));

    private void ApplySizeConstraints()
        => ApplySizeConstraints(_minimumSize, _maximumSize);

    private void ApplySizeConstraints(LibreSize minimum, LibreSize maximum)
    {
        LibreRectangle nativeMinimum = LibreWindowCoordinates.ToNative(
            new LibreRectangle(0, 0, minimum.Width, minimum.Height),
            _coordinateMode,
            _reportedDpiScale,
            _reportedFramebufferScale);
        LibreRectangle nativeMaximum = LibreWindowCoordinates.ToNative(
            new LibreRectangle(0, 0, maximum.Width, maximum.Height),
            _coordinateMode,
            _reportedDpiScale,
            _reportedFramebufferScale);
        _wayland?.SetContentSizeLimits(new(nativeMinimum.Width, nativeMinimum.Height), new(nativeMaximum.Width, nativeMaximum.Height));
        ApplyNativeOption(() => _controller.SetSizeConstraints(
            new NativeWindowSize(nativeMinimum.Width, nativeMinimum.Height),
            new NativeWindowSize(
                maximum.Width == 0 ? int.MaxValue : nativeMaximum.Width,
                maximum.Height == 0 ? int.MaxValue : nativeMaximum.Height)), "content size constraints");
    }

    private static void ValidateSizeConstraints(LibreSize minimum, LibreSize maximum)
    {
        if (minimum.Width < 0 || minimum.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minimum), minimum, "Minimum dimensions cannot be negative.");
        }

        if (maximum.Width < 0 || maximum.Height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximum), maximum, "Maximum dimensions cannot be negative.");
        }
    }

    private static void ValidateOpacity(double value)
    {
        if (!double.IsFinite(value) || value is < 0d or > 1d)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Window opacity must be finite and between zero and one.");
        }
    }

    private void OnLoad()
    {
        ApplyNativeOption(_controller.Attach, "native controller");
        ApplyInputTransparency();
        // A source dropdown can precreate its hidden native handle before
        // assigning its live owner. Defer only its renderer, not native/input
        // setup, so normal display can acquire the owner's device-domain cache.
        if (_popupAdmission is null)
            EnsureRenderer();
        if (_wayland is not null)
            _input = _wayland.Connection.Input.CreateContext(_wayland);
        else
            _input = NativeWindowInput.CreateInput(_window);
        nint characterWindow = _window.Native?.Glfw ?? 0;
        _characters = DesktopCharacterSequence.Current;
        if (_wayland is null && NativePointerInput.RequiresGlfwCharacters(_input, _popupAdmission is not null, characterWindow))
        {
            _characterInput = new GlfwCharacterInput(new GlfwCharacterCallbacks(characterWindow), characterWindow,
                _characters, this, Timestamp);
        }

        if (characterWindow != 0 && _input.Keyboards.Count != 0)
            _keyRepeat = new GlfwKeyRepeat(characterWindow);

        if (_popupAdmission is null)
        {
            // Connected before the window maps: sway tells a text-input only about a surface that gains the focus.
            _textCoreInput = TextCoreTextInput.TryCreate(_window, _events,
                text => EmitInput(LibreInputEventKind.TextInput, text: text),
                () => ((INativePointerTarget)this).NativePointScale);
            _textCoreInput?.Attach();
        }

        _accessibility = SilkWindowAccessibility.TryAttach(NativeHandle, _events,
            () => ((INativePointerTarget)this).NativePointScale);

        ApplyCursor();
        foreach (IKeyboard keyboard in _input.Keyboards)
        {
            keyboard.KeyDown += OnKeyDown;
            keyboard.KeyUp += OnKeyUp;
            if (_wayland is not null)
                keyboard.KeyChar += OnKeyChar;
        }

        if (_input is INativePointerInputContext nativePointer)
        {
            _nativePointerInput = new NativePointerInput(nativePointer, this);
        }
        else
        {
            DesktopButtonTime.Watch(_window);
            foreach (IMouse mouse in _input.Mice)
            {
                mouse.MouseDown += OnMouseDown;
                mouse.MouseUp += OnMouseUp;
                mouse.MouseMove += OnMouseMove;
                mouse.Scroll += OnMouseScroll;
                if (mouse is ILeavingMouse leaving)
                    leaving.Left += OnMouseLeft;
            }

            if (_wayland is null && _window.Native?.Glfw is { } glfwWindow and not 0)
            {
                _pointerCrossing = new GlfwPointerCrossing(glfwWindow, entered =>
                {
                    if (!entered)
                        OnMouseLeft();
                });
            }
        }

        // Factory selection alone is not proof: require the actual owned window,
        // exact attached context and subscribed typed source adapter together.
        // Hidden pre-owner setup is valid; native owner binding/Show stay separate.
        RequireOwnedModalInput();
    }

    internal static WgpuContext CreateRenderContext(WgpuDx12CompilerOptions? requested, WgpuContext? owner)
        => new() { Dx12CompilerOptions = requested ?? owner?.Dx12CompilerOptions ?? WgpuDx12CompilerOptions.FromEnvironment() };

    private void EnsureRenderer()
    {
        VerifyAccess();
        if (_wgpuContext is not null)
            return;
        if (_initializingRenderer)
            throw new InvalidOperationException("Window rendering cannot initialize reentrantly.");
        if (_unpublishedContext is not null || _unpublishedCompositor is not null)
            throw new InvalidOperationException("Dispose the source window after failed renderer cleanup before creating another renderer.");

        _initializingRenderer = true;
        Exception? initializationFailure = null;
        try
        {
            WgpuContext? ownerContext = null;
            // Native ownership and render-device ownership are distinct. Only
            // borrow an actual live same-service, same-dispatcher Silk owner;
            // external native registrations do not expose a rendering device.
            if (_popupAdmission is not null && !Owner.IsNull
                && _handles.TryGet(Owner, out SilkLibreWindow? owner))
            {
                if (!ReferenceEquals(owner._service, _service)
                    || !ReferenceEquals(owner._dispatcher, _dispatcher))
                    throw new InvalidOperationException("A popup render owner must belong to this service and dispatcher.");
                owner.VerifyAccess();
                ownerContext = owner._wgpuContext
                    ?? throw new InvalidOperationException("The popup owner's renderer is not initialized.");
            }

            WgpuContext context = CreateRenderContext(_service.Dx12CompilerOptions, ownerContext);
            context.IsPacedByOwner = WaylandPlatform.PacesFrames(_wayland);
            _unpublishedContext = context;
            if (ownerContext is not null)
            {
                context.InitializeSharedDevice(_window, ownerContext);
            }
            else
            {
                // Preserve standalone rendering for an explicit pre-owner
                // Graphics request or an admitted external native owner.
                context.Initialize(_window);
            }

            KeptWindowFrame.Prepare(context);
            Compositor compositor = new(context, context.SwapChainFormat,
                CompositorOptions.Default with { EnableGpuHitTesting = false, PrimarySampleCount = 1 });
            _unpublishedCompositor = compositor;
            VerifyAccess();
            _compositor = compositor;
            _wgpuContext = context;
            _unpublishedCompositor = null;
            _unpublishedContext = null;
        }
        catch (Exception failure)
        {
            initializationFailure = failure;
            // Failed cleanup remains source-owned for Dispose/dispatcher retry;
            // do not discard an unpublished device or its native surface lease.
            try { ReleaseUnpublishedRenderer(); }
            catch (Exception) { /* Exact unpublished owners remain available for disposal retry. */ }
            throw;
        }
        finally
        {
            _initializingRenderer = false;
            // Explicit pre-owner Graphics/Show initialization may run outside
            // rendering. Its rejected source/native callbacks must unwind too.
            try { DrainRetiredNativeWindow(); }
            catch (Exception) when (initializationFailure is not null)
            {
                // Keep initialization primary; the queue retains failed owners.
            }
        }
    }

    private void ApplyInputTransparency()
    {
        if (!_inputTransparent)
        {
            return;
        }

        if (_wayland is not null)
            _wayland.IsInputTransparent = true;
        else
            NativeWindowInput.SetInputTransparent(_window, true);
    }

    // The compositor may hold the last frame of a window until the graphics card is done with it.
    private void FinishDrawing()
    {
        if (_wgpuContext is { IsDeviceLost: false } context)
            context.WaitIdle();
    }

    private void OnRender(double delta)
    {
        _ = delta;
        if (_disposed)
            return;
        _renderBoundary.Run(_renderFrame);
    }

    private void RenderFrame()
    {
        if (_disposed || (!_paintQueued && !_presentationQueued))
        {
            return;
        }

        EnsureRenderer();
        WgpuContext context = _wgpuContext!;
        Compositor compositor = _compositor!;

        var resolution = DrawingResolution;
        float targetDpi = resolution.LayoutDpi;
        bool dpiChanged = _lastPaintDpi != targetDpi ||
            _lastPaintRasterDpiScale != resolution.RasterScale;
        bool repaint = _paintQueued || dpiChanged;
        _paintQueued = false;
        _presentationQueued = false;
        LibreRectangle surfaceBounds = GetSurfaceBounds();
        if (repaint)
        {
            // A retained command contains its converted glyph size. A different
            // target resolution invalidates every layer, even on a partial paint.
            LibreRectangle dirty = dpiChanged ? surfaceBounds : _dirtyRectangle ?? surfaceBounds;
            _dirtyRectangle = null;
            _transientPaintVisual.Context.Clear();
            using (WgpuContext.PushCurrent(context))
            {
                ProGpuRetainedPaintFrame frame = new(
                    _paintRoot,
                    _fallbackPaintVisual,
                    _transientPaintVisual,
                    _adornerRoot,
                    _reversiblePaintVisual,
                    _paintLayers,
                    surfaceBounds,
                    dirty,
                    targetDpi,
                    resolution.RasterScale);
                Exception? paintFailure = null;
                try
                {
                    _events.PaintRequested(frame);
                }
                catch (Exception failure) { paintFailure = failure; throw; }
                finally
                {
                    try { frame.Complete(); }
                    catch (Exception) when (paintFailure is not null)
                    {
                        // Preserve the application's paint failure. Source
                        // resource cleanup still runs at the outer boundary.
                    }
                }

                if (!OwnsRenderResources(context, compositor))
                    return;
                _lastPaintDpi = targetDpi;
                _lastPaintRasterDpiScale = resolution.RasterScale;
            }
        }

        if (!OwnsRenderResources(context, compositor))
            return;
        // User paint can pump native DPI callbacks. Never present commands
        // prepared for the old target lattice on a newly scaled target.
        if (DrawingResolution != resolution)
        {
            RequestPaint(GetSurfaceBounds());
            return;
        }

        _paintRoot.Size = new Vector2(surfaceBounds.Width, surfaceBounds.Height);
        _adornerRoot.Size = new Vector2(surfaceBounds.Width, surfaceBounds.Height);
        _paintRoot.Invalidate();
        PresentFrame(context, compositor, surfaceBounds, resolution.RasterScale);
    }

    private bool OwnsRenderResources(WgpuContext context, Compositor compositor)
        => !_disposed && ReferenceEquals(_wgpuContext, context) && ReferenceEquals(_compositor, compositor);

    private readonly KeptWindowFrame _keptFrame = new();

    private unsafe void PresentFrame(
        WgpuContext context,
        Compositor compositor,
        LibreRectangle surfaceBounds,
        float dpiScale)
    {
        Vector2D<int> framebufferSize = _window.FramebufferSize;
        uint framebufferWidth = checked((uint)Math.Max(1, framebufferSize.X));
        uint framebufferHeight = checked((uint)Math.Max(1, framebufferSize.Y));
        if (!context.TryReconfigureIfNeeded(framebufferWidth, framebufferHeight) || context.Surface is null)
        {
            RequestPaint(surfaceBounds);
            RetryCloaked();
            return;
        }

        SurfaceTexture surfaceTexture = default;
        context.Api.SurfaceGetCurrentTexture(context.Surface, &surfaceTexture);
        TextureView* targetView = null;
        bool retry = false;
        bool presented = false;
        try
        {
            if (surfaceTexture.Status is SurfaceGetCurrentTextureStatus.Outdated or SurfaceGetCurrentTextureStatus.Lost)
            {
                context.TryConfigureSwapChain(framebufferWidth, framebufferHeight, refreshCapabilities: true);
                RequestPaint(surfaceBounds);
                retry = true;
                return;
            }

            if (surfaceTexture.Status == SurfaceGetCurrentTextureStatus.Timeout)
            {
                RequestPaint(surfaceBounds);
                retry = true;
                return;
            }

            if (surfaceTexture.Status != SurfaceGetCurrentTextureStatus.Success)
            {
                throw new InvalidOperationException($"WebGPU surface acquisition failed: {surfaceTexture.Status}.");
            }

            var viewDescriptor = new TextureViewDescriptor
            {
                Format = context.SwapChainFormat,
                Dimension = TextureViewDimension.Dimension2D,
                BaseMipLevel = 0,
                MipLevelCount = 1,
                BaseArrayLayer = 0,
                ArrayLayerCount = 1,
                Aspect = TextureAspect.All,
            };
            targetView = context.Api.TextureCreateView(surfaceTexture.Texture, &viewDescriptor);
            _keptFrame.Render(context, compositor, framebufferWidth, framebufferHeight, surfaceTexture.Texture, targetView,
                target => compositor.RenderScene(
                    _paintRoot,
                    checked((uint)surfaceBounds.Width),
                    checked((uint)surfaceBounds.Height),
                    framebufferWidth,
                    framebufferHeight,
                    dpiScale,
                    (TextureView*)target));
            _wayland?.OnPresenting();
            context.Api.SurfacePresent(context.Surface);
            presented = true;
        }
        finally
        {
            if (targetView is not null)
            {
                context.Api.TextureViewRelease(targetView);
            }

            if (surfaceTexture.Texture is not null)
            {
                context.Api.TextureRelease(surfaceTexture.Texture);
            }

            if (retry) RetryCloaked();
            else Uncloak(presented ? context : null);
        }
    }

    private void OnClosing()
    {
        if (_disposed)
            return;
        bool accepted = _events.Closing();
        // Source closing callbacks can dispose synchronously even when they
        // return cancellation. Never touch the retired provider in that case.
        if (_disposed)
            return;
        if (!accepted)
        {
            _window.IsClosing = false;
            return;
        }

        Dispose();
    }

    private void OnKeyDown(IKeyboard keyboard, Key key, int scanCode)
    {
        _keyRepeat?.Pressed(keyboard, key, scanCode, OnKeyDown);
        LibreKey libreKey = MapKey(DesktopKeyboard.Translate(keyboard, key, scanCode, _window));
        LibreInputModifiers modifiers = ReadModifiers();
        if (_textCoreInput is { ForwardsKeys: true } textCore)
        {
            // X11 only: the input method sees the key first, and a key it takes is not the window's.
            _characters?.Flush();
            _isKeyTakenByTextCore = textCore.ProcessKey(libreKey,
                (modifiers & LibreInputModifiers.Shift) != 0, (modifiers & LibreInputModifiers.Control) != 0);
            if (_isKeyTakenByTextCore)
                return;
        }

        EmitInput(LibreInputEventKind.KeyDown, key: libreKey, modifiers: modifiers);
        // GLFW reports the character of Alt with a letter itself.
        if (_wayland is not null && !_disposed && DesktopKeyboard.GetAccessKey(
            DesktopKeyboard.Translate(keyboard, key, scanCode, _window), DesktopKeyboard.ReadModifiers(_input, _window)) is char access)
        {
            EmitInput(LibreInputEventKind.SystemTextInput, text: access.ToString(), modifiers: modifiers);
        }
    }

    private void OnKeyChar(IKeyboard keyboard, char character)
    {
        _ = keyboard;
        EmitInput(LibreInputEventKind.TextInput, text: character.ToString(), modifiers: ReadModifiers());
    }

    private void OnKeyUp(IKeyboard keyboard, Key key, int scanCode)
    {
        if (_isKeyTakenByTextCore)
        {
            // The text of a taken key is still queued: drop it before the flag goes.
            _characters?.Flush();
            _isKeyTakenByTextCore = false;
        }

        EmitInput(LibreInputEventKind.KeyUp, key: MapKey(DesktopKeyboard.Translate(keyboard, key, scanCode, _window)),
            modifiers: ReadModifiers());
    }

    private void OnMouseDown(IMouse mouse, MouseButton button)
        => EmitPointer(LibreInputEventKind.PointerDown, mouse.Position, button, ButtonTimestamp(mouse, button, pressed: true));

    private void OnMouseUp(IMouse mouse, MouseButton button)
    {
        long time = ButtonTimestamp(mouse, button, pressed: false);
        WindowsMouseCapture.Release(mouse);
        EmitPointer(LibreInputEventKind.PointerUp, mouse.Position, button, time);
    }

    // Clicks are counted by it; a window that is busy handles them late.
    private long ButtonTimestamp(IMouse mouse, MouseButton button, bool pressed)
        => unchecked((uint)((mouse is ITimedMouse timed ? timed.ButtonTime : DesktopButtonTime.Read(_window, button, pressed)) ?? Environment.TickCount)) * TimeSpan.TicksPerMillisecond;

    private void OnMouseMove(IMouse mouse, Vector2 position)
    {
        _ = mouse;
        EmitPointer(LibreInputEventKind.PointerMove, position, MouseButton.Unknown, Timestamp());
    }

    // Nothing moves over the window any more, so no move ends the hover.
    private void OnMouseLeft() => EmitInput(LibreInputEventKind.PointerLeave);

    private void OnMouseScroll(IMouse mouse, ScrollWheel wheel)
        => DeliverInput(new LibreInputEvent(
            LibreInputEventKind.PointerWheel,
            Timestamp(),
            ReadModifiers(),
            LibreKey.Unknown,
            null,
            ToManagedPoint(mouse.Position),
            new LibrePoint(checked((int)Math.Round(wheel.X * 120)), checked((int)Math.Round(wheel.Y * 120))),
            LibrePointerButton.None));

    private void ApplyCursor()
    {
        if (_input is null)
        {
            return;
        }

        StandardCursor requested = ToSilkStandardCursor(_cursorShape);
        foreach (IMouse mouse in _input.Mice)
        {
            ICursor cursor = mouse.Cursor;
            cursor.CursorMode = _cursorVisible ? CursorMode.Normal : CursorMode.Hidden;
            cursor.Type = CursorType.Standard;
            cursor.StandardCursor = cursor.IsSupported(requested)
                ? requested
                : StandardCursor.Arrow;
        }
    }

    private static StandardCursor ToSilkStandardCursor(LibreCursorShape shape)
        => shape switch
        {
            LibreCursorShape.Arrow => StandardCursor.Arrow,
            LibreCursorShape.IBeam => StandardCursor.IBeam,
            LibreCursorShape.Wait => StandardCursor.Wait,
            LibreCursorShape.Cross => StandardCursor.Crosshair,
            LibreCursorShape.SizeWE or LibreCursorShape.HSplit or LibreCursorShape.NoMoveVert or
                LibreCursorShape.PanEast or LibreCursorShape.PanWest => StandardCursor.HResize,
            LibreCursorShape.SizeNS or LibreCursorShape.VSplit or LibreCursorShape.NoMoveHoriz or
                LibreCursorShape.PanNorth or LibreCursorShape.PanSouth => StandardCursor.VResize,
            LibreCursorShape.SizeAll or LibreCursorShape.NoMove2D => StandardCursor.ResizeAll,
            LibreCursorShape.No => StandardCursor.NotAllowed,
            LibreCursorShape.Hand => StandardCursor.Hand,
            LibreCursorShape.AppStarting => StandardCursor.WaitArrow,
            LibreCursorShape.SizeNWSE or LibreCursorShape.PanNW or LibreCursorShape.PanSE =>
                StandardCursor.NwseResize,
            LibreCursorShape.SizeNESW or LibreCursorShape.PanNE or LibreCursorShape.PanSW =>
                StandardCursor.NeswResize,
            LibreCursorShape.Help => StandardCursor.Hand,
            LibreCursorShape.UpArrow => StandardCursor.Arrow,
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown cursor shape."),
        };

    private void EmitPointer(LibreInputEventKind kind, Vector2 position, MouseButton button, long timestamp)
        => DeliverInput(new LibreInputEvent(
            kind,
            timestamp,
            ReadModifiers(),
            LibreKey.Unknown,
            null,
            ToManagedPoint(position),
            default,
            button switch
            {
                MouseButton.Left => LibrePointerButton.Primary,
                MouseButton.Right => LibrePointerButton.Secondary,
                MouseButton.Middle => LibrePointerButton.Middle,
                MouseButton.Button4 => LibrePointerButton.XButton1,
                MouseButton.Button5 => LibrePointerButton.XButton2,
                _ => LibrePointerButton.None,
            }));

    private void EmitInput(
        LibreInputEventKind kind,
        LibreKey key = LibreKey.Unknown,
        string? text = null,
        LibreInputModifiers modifiers = LibreInputModifiers.None)
        => DeliverInput(new LibreInputEvent(kind, Timestamp(), modifiers, key, text, default, default, LibrePointerButton.None));

    private void DeliverInput(in LibreInputEvent inputEvent)
    {
        if (inputEvent.Kind == LibreInputEventKind.PointerCancel)
        {
            ProGpuDragCancellation? cancellation = _service.PrepareDragPointerCancellation(this);
            LibreInputEvent captured = inputEvent;
            ProGpuDragCancellation.Deliver(
                () => _characters?.Flush(),
                () => { if (!_disposed) _events.Input(captured); },
                cancellation);
            return;
        }

        _characters?.Flush();
        DeliverInputAfterCharacters(inputEvent);
    }

    private void DeliverInputAfterCharacters(in LibreInputEvent inputEvent)
    {
        if (_disposed)
            return;
        if (inputEvent.Kind is LibreInputEventKind.PointerLeave or LibreInputEventKind.PointerCancel)
        {
            // A policy/leave notification is source-state retirement, not a
            // fresh drag sample or keyboard modifier snapshot. Disabled windows
            // must still retire their own state through the same source handle.
            _events.Input(inputEvent);
            return;
        }

        if (_service.RecordDragInput(this, inputEvent))
        {
            return;
        }

        if (_enabled || inputEvent.Kind == LibreInputEventKind.FocusLost)
        {
            _events.Input(inputEvent);
        }
    }

    bool INativePointerTarget.IsCurrent(NativePointerInput subscription)
        => !_disposed && !_initializing && _dispatcher.CheckAccess()
            && ReferenceEquals(_nativePointerInput, subscription) && subscription.Owns(_input)
            && _handles.TryGet(Handle, out SilkLibreWindow? window) && ReferenceEquals(window, this);

    LibrePoint INativePointerTarget.MapPoint(double x, double y)
        => LibreWindowCoordinates.ToManagedPoint(x, y, _coordinateMode, DpiScale, FramebufferScale);

    double INativePointerTarget.NativePointScale
        => LibreWindowCoordinates.GetPointScale(_coordinateMode, DpiScale, FramebufferScale);

    void INativePointerTarget.FlushCharacters() => _characters?.Flush();

    ProGpuDragCancellation? INativePointerTarget.PrepareCancellation()
        => _service.PrepareDragPointerCancellation(this);

    void INativePointerTarget.Input(in LibreInputEvent input) => DeliverInputAfterCharacters(input);

    bool IDesktopCharacterTarget.IsAlive => !_disposed && _enabled;

    void IDesktopCharacterTarget.Input(in DesktopCharacter character)
    {
        // The sequence has already retired its pending generation. Do not
        // recursively flush a character produced by a nested application callback.
        if (_isKeyTakenByTextCore)
            return;
        LibreInputEvent input = new(
            character.IsAccessKey ? LibreInputEventKind.SystemTextInput : LibreInputEventKind.TextInput,
            character.Timestamp, ToLibreModifiers(character.Modifiers), LibreKey.Unknown, character.Text,
            default, default, LibrePointerButton.None);
        if (!_disposed && _enabled && !_service.RecordDragInput(this, input))
            _events.Input(input);
    }

    private LibreInputModifiers ReadModifiers() => ToLibreModifiers(DesktopKeyboard.ReadModifiers(_input, _window));

    private static LibreInputModifiers ToLibreModifiers(DesktopModifiers modifiers) =>
        ((modifiers & DesktopModifiers.Shift) != 0 ? LibreInputModifiers.Shift : 0) |
        ((modifiers & DesktopModifiers.Control) != 0 ? LibreInputModifiers.Control : 0) |
        ((modifiers & DesktopModifiers.Alt) != 0 ? LibreInputModifiers.Alt : 0) |
        ((modifiers & DesktopModifiers.Super) != 0 ? LibreInputModifiers.Meta : 0);

    private static LibreKey MapKey(Key key) => key switch
    {
        Key.Space => LibreKey.Space,
        Key.Apostrophe => LibreKey.Apostrophe,
        Key.Comma => LibreKey.Comma,
        Key.Minus => LibreKey.Minus,
        Key.Period => LibreKey.Period,
        Key.Slash => LibreKey.Slash,
        Key.Number0 => LibreKey.D0,
        Key.Number1 => LibreKey.D1,
        Key.Number2 => LibreKey.D2,
        Key.Number3 => LibreKey.D3,
        Key.Number4 => LibreKey.D4,
        Key.Number5 => LibreKey.D5,
        Key.Number6 => LibreKey.D6,
        Key.Number7 => LibreKey.D7,
        Key.Number8 => LibreKey.D8,
        Key.Number9 => LibreKey.D9,
        Key.Semicolon => LibreKey.Semicolon,
        Key.Equal => LibreKey.Equal,
        Key.A => LibreKey.A,
        Key.B => LibreKey.B,
        Key.C => LibreKey.C,
        Key.D => LibreKey.D,
        Key.E => LibreKey.E,
        Key.F => LibreKey.F,
        Key.G => LibreKey.G,
        Key.H => LibreKey.H,
        Key.I => LibreKey.I,
        Key.J => LibreKey.J,
        Key.K => LibreKey.K,
        Key.L => LibreKey.L,
        Key.M => LibreKey.M,
        Key.N => LibreKey.N,
        Key.O => LibreKey.O,
        Key.P => LibreKey.P,
        Key.Q => LibreKey.Q,
        Key.R => LibreKey.R,
        Key.S => LibreKey.S,
        Key.T => LibreKey.T,
        Key.U => LibreKey.U,
        Key.V => LibreKey.V,
        Key.W => LibreKey.W,
        Key.X => LibreKey.X,
        Key.Y => LibreKey.Y,
        Key.Z => LibreKey.Z,
        Key.LeftBracket => LibreKey.LeftBracket,
        Key.BackSlash => LibreKey.Backslash,
        Key.RightBracket => LibreKey.RightBracket,
        Key.GraveAccent => LibreKey.GraveAccent,
        Key.Escape => LibreKey.Escape,
        Key.Enter => LibreKey.Enter,
        Key.Tab => LibreKey.Tab,
        Key.Backspace => LibreKey.Backspace,
        Key.Insert => LibreKey.Insert,
        Key.Delete => LibreKey.Delete,
        Key.Right => LibreKey.Right,
        Key.Left => LibreKey.Left,
        Key.Down => LibreKey.Down,
        Key.Up => LibreKey.Up,
        Key.PageUp => LibreKey.PageUp,
        Key.PageDown => LibreKey.PageDown,
        Key.Home => LibreKey.Home,
        Key.End => LibreKey.End,
        Key.CapsLock => LibreKey.CapsLock,
        Key.ScrollLock => LibreKey.ScrollLock,
        Key.NumLock => LibreKey.NumLock,
        Key.PrintScreen => LibreKey.PrintScreen,
        Key.Pause => LibreKey.Pause,
        Key.F1 => LibreKey.F1,
        Key.F2 => LibreKey.F2,
        Key.F3 => LibreKey.F3,
        Key.F4 => LibreKey.F4,
        Key.F5 => LibreKey.F5,
        Key.F6 => LibreKey.F6,
        Key.F7 => LibreKey.F7,
        Key.F8 => LibreKey.F8,
        Key.F9 => LibreKey.F9,
        Key.F10 => LibreKey.F10,
        Key.F11 => LibreKey.F11,
        Key.F12 => LibreKey.F12,
        Key.F13 => LibreKey.F13,
        Key.F14 => LibreKey.F14,
        Key.F15 => LibreKey.F15,
        Key.F16 => LibreKey.F16,
        Key.F17 => LibreKey.F17,
        Key.F18 => LibreKey.F18,
        Key.F19 => LibreKey.F19,
        Key.F20 => LibreKey.F20,
        Key.F21 => LibreKey.F21,
        Key.F22 => LibreKey.F22,
        Key.F23 => LibreKey.F23,
        Key.F24 => LibreKey.F24,
        Key.F25 => LibreKey.F25,
        Key.Keypad0 => LibreKey.NumPad0,
        Key.Keypad1 => LibreKey.NumPad1,
        Key.Keypad2 => LibreKey.NumPad2,
        Key.Keypad3 => LibreKey.NumPad3,
        Key.Keypad4 => LibreKey.NumPad4,
        Key.Keypad5 => LibreKey.NumPad5,
        Key.Keypad6 => LibreKey.NumPad6,
        Key.Keypad7 => LibreKey.NumPad7,
        Key.Keypad8 => LibreKey.NumPad8,
        Key.Keypad9 => LibreKey.NumPad9,
        Key.KeypadDecimal => LibreKey.NumPadDecimal,
        Key.KeypadDivide => LibreKey.NumPadDivide,
        Key.KeypadMultiply => LibreKey.NumPadMultiply,
        Key.KeypadSubtract => LibreKey.NumPadSubtract,
        Key.KeypadAdd => LibreKey.NumPadAdd,
        Key.KeypadEnter => LibreKey.NumPadEnter,
        Key.KeypadEqual => LibreKey.NumPadEqual,
        Key.ShiftLeft => LibreKey.LeftShift,
        Key.ControlLeft => LibreKey.LeftControl,
        Key.AltLeft => LibreKey.LeftAlt,
        Key.SuperLeft => LibreKey.LeftMeta,
        Key.ShiftRight => LibreKey.RightShift,
        Key.ControlRight => LibreKey.RightControl,
        Key.AltRight => LibreKey.RightAlt,
        Key.SuperRight => LibreKey.RightMeta,
        Key.Menu => LibreKey.Menu,
        _ => LibreKey.Unknown,
    };

    private LibrePoint ToManagedPoint(Vector2 position)
    {
        LibreRectangle mapped = LibreWindowCoordinates.ToManaged(
            new LibreRectangle(
                checked((int)Math.Round(position.X)),
                checked((int)Math.Round(position.Y)),
                0,
                0),
            _coordinateMode,
            DpiScale,
            FramebufferScale);
        return new(mapped.X, mapped.Y);
    }

    private LibreRectangle GetSurfaceBounds()
    {
        if (_coordinateMode == LibreWindowCoordinateMode.DevicePixels)
        {
            Vector2D<int> framebufferSize = _window.FramebufferSize;
            return new(0, 0, Math.Max(1, framebufferSize.X), Math.Max(1, framebufferSize.Y));
        }

        LibreRectangle logical = LibreWindowCoordinates.ToManaged(
            new LibreRectangle(0, 0, _window.Size.X, _window.Size.Y),
            _coordinateMode,
            DpiScale,
            FramebufferScale);
        return new(0, 0, Math.Max(1, logical.Width), Math.Max(1, logical.Height));
    }

    private static LibreRectangle Union(LibreRectangle left, LibreRectangle right)
    {
        int x = Math.Min(left.X, right.X);
        int y = Math.Min(left.Y, right.Y);
        int rectangleRight = Math.Max(left.Right, right.Right);
        int rectangleBottom = Math.Max(left.Bottom, right.Bottom);
        return new LibreRectangle(x, y, checked(rectangleRight - x), checked(rectangleBottom - y));
    }

    private static long Timestamp()
        => checked((long)(Stopwatch.GetTimestamp() * (TimeSpan.TicksPerSecond / (double)Stopwatch.Frequency)));

    private void RaiseClosed()
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        _events.Closed();
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("The Silk.NET window must be used from its dispatcher thread.");
        }
    }
}
