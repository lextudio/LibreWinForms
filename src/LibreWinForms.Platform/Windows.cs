// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;

namespace LibreWinForms.Platform;

[Flags]
public enum LibreWindowOptions
{
    None = 0,
    Visible = 1,
    Resizable = 2,
    Decorated = 4,
    TopMost = 8,
    ToolWindow = 16,
    Popup = 32,
    InputTransparent = 64,
}

public enum LibreWindowState
{
    Normal,
    Minimized,
    Maximized,
    FullScreen,
}

public enum LibreWindowBorder
{
    Hidden,
    Fixed,
    Resizable,
}

public enum LibreWindowZOrder
{
    Front,
    Back,
}

/// <summary>Identifies a platform-provided mouse cursor without exposing native handles.</summary>
public enum LibreCursorShape
{
    Arrow,
    AppStarting,
    Cross,
    IBeam,
    Wait,
    No,
    SizeAll,
    SizeNESW,
    SizeNS,
    SizeNWSE,
    SizeWE,
    UpArrow,
    Help,
    Hand,
    HSplit,
    VSplit,
    NoMove2D,
    NoMoveHoriz,
    NoMoveVert,
    PanEast,
    PanNE,
    PanNorth,
    PanNW,
    PanSE,
    PanSouth,
    PanSW,
    PanWest,
}

/// <summary>Defines the managed coordinate space exposed by a platform window.</summary>
public enum LibreWindowCoordinateMode
{
    /// <summary>Managed coordinates are 96-DPI logical units and presentation supplies the pixel scale.</summary>
    Logical,

    /// <summary>Managed client coordinates are framebuffer/device pixels and presentation is one-to-one.</summary>
    DevicePixels,
}

/// <summary>Typed creation data for an independent platform window.</summary>
public readonly record struct LibreWindowCreateOptions(
    string Title,
    LibreRectangle Bounds,
    LibreWindowOptions Options,
    LibreHandle Owner,
    LibreWindowCoordinateMode CoordinateMode = LibreWindowCoordinateMode.Logical,
    double InitialDpiScale = 1.0,
    LibreWindowState InitialState = LibreWindowState.Normal,
    bool ShowInTaskbar = true,
    bool CanMinimize = true,
    bool CanMaximize = true,
    LibreSize MinimumSize = default,
    LibreSize MaximumSize = default,
    bool CanClose = true,
    double Opacity = 1d)
{
    /// <summary>Whether device-pixel content follows monitor DPI changes after creation.</summary>
    public bool ScaleOnDpiChange { get; init; } = true;
}

/// <summary>Observable state for a live top-level owner supplied by another desktop stack.</summary>
public readonly record struct LibreExternalWindowOwnerState(bool IsVisible, bool IsEnabled);

/// <summary>
/// Controls typed top-level owners whose process-local handles are not allocated by WinForms.
/// </summary>
public interface ILibreExternalWindowOwnerService
{
    bool IsLive(LibreHandle owner);

    bool TryGetState(LibreHandle owner, out LibreExternalWindowOwnerState state);

    bool TrySetEnabled(LibreHandle owner, bool enabled);

    bool TryActivate(LibreHandle owner);
}

/// <summary>The windows of another framework that runs the loop of a thread, such as WPF.</summary>
public static class LibreHostWindows
{
    [ThreadStatic]
    private static Func<LibreHandle>? s_activeWindow;

    /// <summary>
    /// Set by the host for the calling thread: its active window, or a null handle. It owns a dialog that is shown without
    /// an owner while no form is active.
    /// </summary>
    public static void SetActiveWindowSource(Func<LibreHandle>? source) => s_activeWindow = source;

    private static Func<Action?>? s_disableForms;

    /// <summary>
    /// Set by Windows Forms: disables the forms of the calling thread that are visible and enabled, and returns what enables
    /// them again, or null when there was none.
    /// </summary>
    public static void SetFormsDisabler(Func<Action?>? disableForms) => s_disableForms = disableForms;

    /// <summary>
    /// Called by the host for each modal dialog of its own, on the thread of the dialog and before it is shown, as Win32
    /// disables every window of a thread. The result, if any, is called once the dialog has ended. Unlike a dialog of Windows
    /// Forms it raises no EnterThreadModal. A form that the dialog opens stays usable.
    /// </summary>
    public static Action? DisableForms() => s_disableForms?.Invoke();

    /// <summary>The host's active window on this thread if it is live and visible; else a null handle.</summary>
    public static LibreHandle GetActiveWindow(ILibreExternalWindowOwnerService owners)
    {
        ArgumentNullException.ThrowIfNull(owners);
        LibreHandle window = s_activeWindow?.Invoke() ?? default;
        return !window.IsNull && owners.TryGetState(window, out LibreExternalWindowOwnerState state) && state.IsVisible
            ? window
            : default;
    }
}

public sealed class UnsupportedLibreExternalWindowOwnerService : ILibreExternalWindowOwnerService
{
    public static UnsupportedLibreExternalWindowOwnerService Instance { get; } = new();

    private UnsupportedLibreExternalWindowOwnerService()
    {
    }

    public bool IsLive(LibreHandle owner) => false;

    public bool TryGetState(LibreHandle owner, out LibreExternalWindowOwnerState state)
    {
        state = default;
        return false;
    }

    public bool TrySetEnabled(LibreHandle owner, bool enabled) => false;

    public bool TryActivate(LibreHandle owner) => false;
}

/// <summary>An immutable, tightly packed RGBA8 icon image for a platform window.</summary>
public sealed class LibreWindowIcon
{
    private readonly byte[] _rgbaPixels;

    public LibreWindowIcon(int width, int height, ReadOnlySpan<byte> rgbaPixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        int requiredLength = checked(checked(width * height) * 4);
        if (rgbaPixels.Length != requiredLength)
        {
            throw new ArgumentException(
                $"RGBA8 pixel data must contain exactly {requiredLength} bytes.",
                nameof(rgbaPixels));
        }

        Width = width;
        Height = height;
        _rgbaPixels = rgbaPixels.ToArray();
    }

    public int Width { get; }

    public int Height { get; }

    public int PixelByteLength => _rgbaPixels.Length;

    /// <summary>Copies the immutable RGBA8 snapshot into caller-owned storage.</summary>
    public void CopyPixelsTo(Span<byte> destination)
    {
        if (destination.Length < _rgbaPixels.Length)
        {
            throw new ArgumentException("The destination is smaller than the icon pixel data.", nameof(destination));
        }

        _rgbaPixels.CopyTo(destination);
    }

    /// <summary>
    ///  Returns this image scaled to the given size. The pixels hold straight alpha; they are averaged in
    ///  premultiplied form, so transparent pixels do not bleed their color into the edge of the image.
    /// </summary>
    public LibreWindowIcon Resize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (width == Width && height == Height)
        {
            return this;
        }

        (int Start, float[] Weights)[] columns = CreateWeights(Width, width);
        (int Start, float[] Weights)[] rows = CreateWeights(Height, height);

        Vector4[] scaledRows = new Vector4[checked(width * Height)];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                (int start, float[] weights) = columns[x];
                Vector4 sum = Vector4.Zero;
                for (int i = 0; i < weights.Length; i++)
                {
                    int offset = ((y * Width) + start + i) * 4;
                    float alpha = _rgbaPixels[offset + 3];
                    Vector4 color = new(_rgbaPixels[offset], _rgbaPixels[offset + 1], _rgbaPixels[offset + 2], 1);
                    sum += color * (alpha * weights[i]);
                }

                scaledRows[(y * width) + x] = sum;
            }
        }

        byte[] result = new byte[checked(checked(width * height) * 4)];
        for (int y = 0; y < height; y++)
        {
            (int start, float[] weights) = rows[y];
            for (int x = 0; x < width; x++)
            {
                Vector4 sum = Vector4.Zero;
                for (int i = 0; i < weights.Length; i++)
                {
                    sum += scaledRows[((start + i) * width) + x] * weights[i];
                }

                byte alpha = ToByte(sum.W);
                if (alpha == 0)
                {
                    continue;
                }

                int offset = ((y * width) + x) * 4;
                result[offset] = ToByte(sum.X / sum.W);
                result[offset + 1] = ToByte(sum.Y / sum.W);
                result[offset + 2] = ToByte(sum.Z / sum.W);
                result[offset + 3] = alpha;
            }
        }

        return new LibreWindowIcon(width, height, result);

        static byte ToByte(float value) => (byte)Math.Clamp(MathF.Round(value), 0, 255);
    }

    /// <summary>
    ///  The source pixels and their weights for each target pixel: the covered area when the image shrinks, linear
    ///  interpolation when it grows.
    /// </summary>
    private static (int Start, float[] Weights)[] CreateWeights(int source, int target)
    {
        double scale = (double)source / target;
        (int Start, float[] Weights)[] result = new (int, float[])[target];
        for (int index = 0; index < target; index++)
        {
            // The target pixel in source pixels. A growing image reads one whole pixel around the center.
            double center = (index + 0.5) * scale;
            double half = Math.Max(1, scale) / 2;
            double left = Math.Clamp(center - half, 0, source - 1);
            double right = Math.Clamp(center + half, 1, source);
            int first = (int)left;
            int last = Math.Min(source, (int)Math.Ceiling(right)) - 1;
            float[] weights = new float[last - first + 1];
            double total = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                double weight = Math.Min(right, first + i + 1) - Math.Max(left, first + i);
                weights[i] = (float)weight;
                total += weight;
            }

            for (int i = 0; i < weights.Length; i++)
            {
                weights[i] = (float)(weights[i] / total);
            }

            result[index] = (first, weights);
        }

        return result;
    }
}

/// <summary>Checked conversion between native logical window units and managed coordinates.</summary>
public static class LibreWindowCoordinates
{
    /// <summary>Maps native point vectors without integer rounding or translated positions.</summary>
    public static double GetPointScale(LibreWindowCoordinateMode mode, double dpiScale, double framebufferScale)
        => ResolveManagedScale(mode, dpiScale, framebufferScale);

    /// <summary>Maps native pointer precision directly to the canonical integer point.</summary>
    public static LibrePoint ToManagedPoint(double x, double y,
        LibreWindowCoordinateMode mode, double dpiScale, double framebufferScale)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y))
            throw new ArgumentOutOfRangeException(nameof(x), "Pointer coordinates must be finite.");
        double scale = ResolveManagedScale(mode, dpiScale, framebufferScale);
        return new(checked((int)Math.Round(x * scale, MidpointRounding.AwayFromZero)),
            checked((int)Math.Round(y * scale, MidpointRounding.AwayFromZero)));
    }

    public static LibreRectangle ToManaged(
        LibreRectangle nativeBounds,
        LibreWindowCoordinateMode mode,
        double dpiScale,
        double framebufferScale)
        => Scale(nativeBounds, ResolveManagedScale(mode, dpiScale, framebufferScale));

    public static LibreRectangle ToNative(
        LibreRectangle managedBounds,
        LibreWindowCoordinateMode mode,
        double dpiScale,
        double framebufferScale)
        => Scale(managedBounds, 1.0 / ResolveManagedScale(mode, dpiScale, framebufferScale));

    public static int ToDeviceDpi(double dpiScale)
        => checked((int)Math.Round(96.0 * NormalizeScale(dpiScale), MidpointRounding.AwayFromZero));

    private static LibreRectangle Scale(LibreRectangle bounds, double scale)
        => new(
            ScaleValue(bounds.X, scale),
            ScaleValue(bounds.Y, scale),
            Math.Max(0, ScaleValue(bounds.Width, scale)),
            Math.Max(0, ScaleValue(bounds.Height, scale)));

    private static int ScaleValue(int value, double scale)
        => checked((int)Math.Round(value * scale, MidpointRounding.AwayFromZero));

    private static double ResolveManagedScale(
        LibreWindowCoordinateMode mode,
        double dpiScale,
        double framebufferScale)
    {
        double normalizedDpiScale = NormalizeScale(dpiScale, nameof(dpiScale));
        double normalizedFramebufferScale = NormalizeScale(framebufferScale, nameof(framebufferScale));
        return mode switch
        {
            LibreWindowCoordinateMode.Logical => normalizedFramebufferScale / normalizedDpiScale,
            LibreWindowCoordinateMode.DevicePixels => normalizedFramebufferScale,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown window coordinate mode."),
        };
    }

    private static double NormalizeScale(double scale, string parameterName = "scale")
    {
        if (!double.IsFinite(scale) || scale <= 0.0 || scale > 8.0)
        {
            throw new ArgumentOutOfRangeException(parameterName, scale, "Scale must be finite and in the range (0, 8].");
        }

        return scale;
    }
}

/// <summary>Events raised by a platform window on its dispatcher thread.</summary>
public interface ILibreWindowEvents
{
    /// <summary>Returns <see langword="true"/> to allow the close operation.</summary>
    bool Closing();

    void Closed();

    void BoundsChanged(LibreRectangle bounds);

    /// <summary>Reports a user- or platform-driven top-level window-state transition.</summary>
    void StateChanged(LibreWindowState state);

    /// <summary>
    ///  Reports that the native presentation scale changed. Logical-coordinate windows use
    ///  this only for presentation; device-pixel windows also use it for canonical DPI changes.
    /// </summary>
    void PresentationScaleChanged(double scale);

    void PaintRequested(ILibrePaintFrame frame);

    void Input(in LibreInputEvent inputEvent);
}

/// <summary>A top-level platform window paired with a logical WinForms handle.</summary>
public interface ILibreWindow : IDisposable
{
    LibreHandle Handle { get; }

    /// <summary>The non-null title displayed by the platform window.</summary>
    string Title { get; set; }

    /// <summary>The logical owner used for platform transient-window relationships.</summary>
    LibreHandle Owner { get; set; }

    LibreRectangle Bounds { get; set; }

    LibreWindowState State { get; set; }

    bool Visible { get; }

    /// <summary>
    ///  Gets or sets whether the platform window accepts user input. Modal-loop changes to this
    ///  value do not change the corresponding WinForms <c>Control.Enabled</c> property.
    /// </summary>
    bool Enabled { get; set; }

    /// <summary>Gets or sets whether the platform keeps this top-level window above non-topmost windows.</summary>
    bool TopMost { get; set; }

    /// <summary>Gets or sets the platform-managed top-level border mode.</summary>
    LibreWindowBorder Border { get; set; }

    /// <summary>Gets or sets whether the platform exposes this top-level window in its task switcher.</summary>
    bool ShowInTaskbar { get; set; }

    /// <summary>Gets or sets whether native chrome offers minimize.</summary>
    bool CanMinimize { get; set; }

    /// <summary>Gets or sets whether native chrome offers maximize.</summary>
    bool CanMaximize { get; set; }

    /// <summary>Gets or sets whether native chrome offers close and its system menu.</summary>
    bool CanClose { get; set; }

    /// <summary>Gets or sets whole-window opacity, including platform decorations, from zero to one.</summary>
    double Opacity { get; set; }

    /// <summary>Moves this top-level window to the front or back without changing its bounds.</summary>
    void SetZOrder(LibreWindowZOrder value);

    /// <summary>Applies a platform-provided cursor to this top-level window.</summary>
    void SetCursor(LibreCursorShape shape);

    /// <summary>Shows or hides the pointer while it is over this top-level window.</summary>
    void SetCursorVisible(bool visible);

    /// <summary>
    ///  Atomically replaces the managed-coordinate window-size limits. Zero maximum dimensions
    ///  are unbounded. Implementations convert the values to their native coordinate space.
    /// </summary>
    void SetSizeConstraints(LibreSize minimum, LibreSize maximum);

    LibreWindowCoordinateMode CoordinateMode { get; }

    /// <summary>Ratio from native window screen-coordinate units to framebuffer pixels.</summary>
    double FramebufferScale { get; }

    /// <summary>DPI/content scale used by canonical font, layout, and control autoscaling.</summary>
    double DpiScale { get; }

    /// <summary>
    ///  Replaces the platform icon set with immutable RGBA8 snapshots. An empty list restores
    ///  the platform default. Implementations must consume or copy all data before returning.
    /// </summary>
    void SetIcons(IReadOnlyList<LibreWindowIcon> icons);

    void Show();

    void Hide();

    void Activate();

    /// <summary>
    /// Synchronously processes paint already pending for this window and
    /// returns after the backend presentation attempt completes.
    /// </summary>
    void PresentPendingPaint();

    void Close();
}

/// <summary>A popup window that the system can keep on the screen itself.</summary>
public interface ILibrePopupPlacementWindow
{
    /// <summary>
    ///  Tells what the popup belongs to, in the coordinates of <see cref="ILibreWindow.Bounds"/>, before it is placed. A
    ///  system that keeps the popup on the screen puts it on the other side of that, or moves it.
    /// </summary>
    /// <returns>False where the program has to keep the popup on the screen.</returns>
    bool TrySetPlacementTarget(LibreRectangle target);
}

/// <summary>
///  A top-level window that views of the system can be put into: a web view, a map, a video. This is the one place
///  where a native object leaves the platform layer, because such a view cannot be drawn by WinForms.
/// </summary>
public interface ILibreNativeViewWindow
{
    /// <summary>
    ///  The native object that takes child views: the NSWindow on macOS, whose content view they go into, and the window
    ///  (HWND) on Windows. Zero where the system has no such views, and once the window is gone.
    /// </summary>
    nint NativeViewHost { get; }
}

/// <summary>Finds where a control can put a view of the system.</summary>
public static class LibreNativeViews
{
    /// <summary>The native object that takes child views in a top-level window.</summary>
    /// <param name="windowHandle">The <c>Handle</c> of the form.</param>
    /// <param name="host">See <see cref="ILibreNativeViewWindow.NativeViewHost"/>.</param>
    /// <returns>False where no platform is registered, the handle is no top-level window, or it has no such object.</returns>
    public static bool TryGetHost(nint windowHandle, out nint host)
    {
        host = 0;
        return LibrePlatform.IsRegistered && TryGetHost(LibrePlatform.Current.Handles, windowHandle, out host);
    }

    /// <summary>As <see cref="TryGetHost(nint, out nint)"/>, in the windows of the given registry.</summary>
    public static bool TryGetHost(ILibreHandleRegistry handles, nint windowHandle, out nint host)
    {
        ArgumentNullException.ThrowIfNull(handles);
        host = handles.TryGet(new LibreHandle(windowHandle, LibreHandleKind.Window), out ILibreNativeViewWindow? window)
            ? window.NativeViewHost
            : 0;
        return host != 0;
    }
}

/// <summary>A window service that can name a window to another toolkit of this process.</summary>
public interface ILibreNativeWindowSource
{
    /// <summary>The native identity of a window, for use as the owner of a window of the other toolkit.</summary>
    bool TryGetNativeWindow(LibreHandle window, out object? nativeWindow);
}

/// <summary>Creates top-level windows without exposing Silk.NET or OS-specific handles.</summary>
public interface ILibreWindowService
{
    ILibreWindow Create(in LibreWindowCreateOptions options, ILibreWindowEvents events);
}
