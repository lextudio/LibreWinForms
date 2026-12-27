// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using LibreWinForms.Platform;
using OpenAvalon.Dialogs;
using OpenAvalon.Dialogs.Hosting;
using ProGPU.SystemDrawing;

namespace LibreWinForms.ProGPU;

/// <summary>
///  Shows message boxes with ProGPU.Dialogs, which has their contents, behavior and drawing. This class gives them a window
///  of the platform, the nested loop of the dispatcher and the end of the source modal frame.
/// </summary>
public sealed partial class ProGpuMessageBoxService : ILibreModalMessageBoxService
{
    private readonly ILibreDispatcher _dispatcher;
    private readonly ILibreHandleRegistry _handles;
    private readonly ILibreWindowService _windows;
    private readonly ILibreMonitorService _monitors;
    private readonly ILibrePaintService _painting;
    private readonly ILibreClipboardService _clipboard;
    private readonly ILibreSystemSettingsService _settings;
    private readonly ILibreTimerService? _timers;
    private readonly HashSet<Host> _hosts = [];
    private readonly HashSet<Host> _pendingRetirements = [];
    private bool _drainingRetirements;
    private bool _retryPosted;

    public ProGpuMessageBoxService(
        ILibreDispatcher dispatcher,
        ILibreHandleRegistry handles,
        ILibreWindowService windows,
        ILibreMonitorService monitors,
        ILibrePaintService painting,
        ILibreClipboardService clipboard,
        ILibreSystemSettingsService settings,
        ILibreTimerService? timers = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _handles = handles ?? throw new ArgumentNullException(nameof(handles));
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
        _monitors = monitors ?? throw new ArgumentNullException(nameof(monitors));
        _painting = painting ?? throw new ArgumentNullException(nameof(painting));
        _clipboard = clipboard ?? throw new ArgumentNullException(nameof(clipboard));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _timers = timers;
    }

    public LibreMessageBoxResult Show(in LibreMessageBoxRequest request)
    {
        VerifyRequest(request);
        LibreMessageBoxRequest copy = request;
        return Run(lifecycle: null, host => Show(copy, host));
    }

    public LibreMessageBoxResult Show(in LibreMessageBoxRequest request, ILibreMessageBoxModalLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        VerifyRequest(request);
        LibreMessageBoxRequest copy = request;
        return Run(lifecycle, host => Show(copy, host));
    }

    /// <summary>Shows a dialog in a window of its own, which goes away as <paramref name="lifecycle"/> says.</summary>
    private T Run<T>(ILibreMessageBoxModalLifecycle? lifecycle, Func<Host, T> show)
    {
        if (lifecycle is null)
        {
            Host single = new(this, lifecycle: null);
            try
            {
                return show(single);
            }
            finally
            {
                single.Retire();
            }
        }

        DrainRetirements(scheduleRetry: true);
        Host host = new(this, lifecycle);
        _hosts.Add(host); // Own before registration, Show, or native Begin can reenter.
        try
        {
            lifecycle.AfterSourceRelease(() => Retire(host));
        }
        catch
        {
            // No window or native session exists yet. Preserve the registration error.
            try { Retire(host); }
            catch { }
            throw;
        }

        // The source caller owns release even when creation, native Begin or pumping fails.
        return show(host);
    }

    private LibreMessageBoxResult Show(in LibreMessageBoxRequest request, Host host)
    {
        DialogPage page = MessageBoxPage.Create(
            request.Text,
            request.Caption,
            // Both have the order and the numbers of Windows.
            (MessageBoxButtonSet)request.Buttons,
            request.Icon switch
            {
                LibreMessageBoxIcon.Error => DialogIcon.Error,
                LibreMessageBoxIcon.Question => DialogIcon.Question,
                LibreMessageBoxIcon.Warning => DialogIcon.Warning,
                LibreMessageBoxIcon.Information => DialogIcon.Information,
                _ => DialogIcon.None,
            },
            (int)request.DefaultButton,
            showHelp: false,
            request.Options.HasFlag(LibreMessageBoxOptions.RightToLeftReading),
            request.Options.HasFlag(LibreMessageBoxOptions.RightAlign));
        DialogButton? answer = Dialog.ShowModal(
            host, page, CreateTheme(), request.Owner, DialogStrings.ForCulture(CultureInfo.CurrentUICulture));
        return answer?.Command switch
        {
            DialogCommand.OK => LibreMessageBoxResult.OK,
            DialogCommand.Cancel => LibreMessageBoxResult.Cancel,
            DialogCommand.Abort => LibreMessageBoxResult.Abort,
            DialogCommand.Retry => LibreMessageBoxResult.Retry,
            DialogCommand.Ignore => LibreMessageBoxResult.Ignore,
            DialogCommand.Yes => LibreMessageBoxResult.Yes,
            DialogCommand.No => LibreMessageBoxResult.No,
            DialogCommand.TryAgain => LibreMessageBoxResult.TryAgain,
            DialogCommand.Continue => LibreMessageBoxResult.Continue,
            // The dispatcher ended its loop for shutdown, or the window went away by itself.
            _ => GetCloseResult(request.Buttons),
        };
    }

    /// <summary>The font of message boxes, and light or dark as the system colors of the program are.</summary>
    internal DialogTheme CreateTheme()
    {
        using Font font = SystemFonts.MessageBoxFont;
        var typeface = DrawingGlyphs.GetTypeface(font);
        DialogTheme theme = _settings.HighContrast
            ? DialogTheme.CreateHighContrast(
                typeface,
                PortableSystemColor.ToVector(SystemColors.Window),
                PortableSystemColor.ToVector(SystemColors.WindowText),
                PortableSystemColor.ToVector(SystemColors.Highlight),
                PortableSystemColor.ToVector(SystemColors.HighlightText),
                PortableSystemColor.ToVector(SystemColors.GrayText),
                PortableSystemColor.ToVector(SystemColors.HotTrack))
            : PortableSystemColor.Resolve(SystemColors.Control).GetBrightness() < 0.5f
                ? DialogTheme.CreateDark(typeface)
                : DialogTheme.CreateLight(typeface);
        // The window has logical units, 96 for an inch.
        return theme with { FontSize = font.SizeInPoints * 96f / 72f };
    }

    /// <summary>The color and the font dialog look like the message box.</summary>
    internal LibreDialogAppearance CreateAppearance()
    {
        DialogTheme theme = CreateTheme();
        DialogStrings strings = DialogStrings.ForCulture(CultureInfo.CurrentUICulture);
        using Font font = SystemFonts.MessageBoxFont;
        return new LibreDialogAppearance
        {
            Font = new Font(font.FontFamily, theme.FontSize, font.Style, GraphicsUnit.Pixel),
            Window = Host.ToColor(theme.Window),
            CommandArea = Host.ToColor(theme.CommandArea),
            Separator = Host.ToColor(theme.Separator),
            Text = Host.ToColor(theme.Text),
            Button = Host.ToColor(theme.Button),
            ButtonHover = Host.ToColor(theme.ButtonHover),
            ButtonPressed = Host.ToColor(theme.ButtonPressed),
            ButtonBorder = Host.ToColor(theme.ButtonBorder),
            Accent = Host.ToColor(theme.Accent),
            AccentText = Host.ToColor(theme.AccentText),
            Focus = Host.ToColor(theme.Focus),
            ScrollThumb = Host.ToColor(theme.ScrollThumb),
            IsHighContrast = theme.IsHighContrast,
            OK = strings.GetCommandText(DialogCommand.OK),
            Cancel = strings.GetCommandText(DialogCommand.Cancel),
            Help = strings.GetCommandText(DialogCommand.Help),
            PrepareWindow = window => UseDialogFrame(window, theme),
        };
    }

    private static void UseDialogFrame(ILibreWindow window, DialogTheme theme)
    {
        Vector4 background = theme.Window;
        (window as IDialogFrameWindow)?.UseDialogFrame(
            dark: background.X + background.Y + background.Z < 1.5f,
            // The title bar goes on in the color of the contents. A contrast theme has its own.
            theme.IsHighContrast ? null : (Host.ToColor(background), Host.ToColor(theme.Text)));
    }

    private static LibreMessageBoxResult GetCloseResult(LibreMessageBoxButtons buttons) => buttons switch
    {
        LibreMessageBoxButtons.OK => LibreMessageBoxResult.OK,
        LibreMessageBoxButtons.AbortRetryIgnore or LibreMessageBoxButtons.YesNo => LibreMessageBoxResult.None,
        _ => LibreMessageBoxResult.Cancel,
    };

    private void VerifyRequest(in LibreMessageBoxRequest request)
    {
        VerifyAccess();
        Validate(request);
        if (request.ShowHelp)
        {
            throw new PlatformNotSupportedException(
                "Portable message-box help requires a registered local-OS help launcher.");
        }
    }

    private void VerifyAccess()
    {
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("Message boxes must be shown on the owning dispatcher thread.");
        }
    }

    private void Retire(Host host)
    {
        VerifyAccess();
        if (!_hosts.Contains(host)) return;
        _pendingRetirements.Add(host);
        DrainRetirements(scheduleRetry: true);
    }

    private void DrainRetirements(bool scheduleRetry)
    {
        VerifyAccess();
        if (_drainingRetirements || _pendingRetirements.Count == 0) return;
        _drainingRetirements = true;
        ExceptionDispatchInfo? first = null;
        try
        {
            // Callbacks may add another generation. Try each original entry once.
            foreach (Host host in _pendingRetirements.ToArray())
            {
                try
                {
                    host.Retire();
                    _pendingRetirements.Remove(host);
                    _hosts.Remove(host);
                }
                catch (Exception failure)
                {
                    first ??= ExceptionDispatchInfo.Capture(failure);
                }
            }
        }
        finally
        {
            _drainingRetirements = false;
        }

        if (scheduleRetry && _pendingRetirements.Count != 0 && !_retryPosted)
        {
            _retryPosted = true;
            try
            {
                _dispatcher.Post(() =>
                {
                    _retryPosted = false;
                    // A persistent failure stays owned; do not create an endless post loop.
                    DrainRetirements(scheduleRetry: false);
                });
            }
            catch (Exception failure)
            {
                _retryPosted = false;
                first ??= ExceptionDispatchInfo.Capture(failure);
            }
        }

        first?.Throw();
    }

    private static void Validate(in LibreMessageBoxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request.Text);
        ArgumentNullException.ThrowIfNull(request.Caption);
        if (!Enum.IsDefined(request.Buttons))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Buttons, "Unknown message-box button set.");
        }

        if (!Enum.IsDefined(request.Icon))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Icon, "Unknown message-box icon.");
        }

        if (!Enum.IsDefined(request.DefaultButton))
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.DefaultButton, "Unknown default button.");
        }

        const LibreMessageBoxOptions supported = LibreMessageBoxOptions.DefaultDesktopOnly
            | LibreMessageBoxOptions.RightAlign
            | LibreMessageBoxOptions.RightToLeftReading
            | LibreMessageBoxOptions.ServiceNotification;
        if ((request.Options & ~supported) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Options, "Unknown message-box option.");
        }
    }

    /// <summary>One message box: its window, which lives until <see cref="Retire"/>.</summary>
    private sealed partial class Host(ProGpuMessageBoxService service, ILibreMessageBoxModalLifecycle? lifecycle)
        : IDialogHost, IDialogWindow, ILibreWindowEvents
    {
        private const int ScreenMargin = 40;
        private IDialogWindowEvents? _events;
        private ILibreWindow? _window;
        private LibreRectangle _anchor;
        private LibreRectangle _workArea;
        private LibreHandle _owner;
        private bool _retiring;
        private IDisposable? _animation;
        private long _animationTime;

        /// <summary>Otherwise the dialog is in the center of the screen.</summary>
        internal bool CenterOnOwner { get; set; } = true;

        internal LibreHandle Handle => _window?.Handle ?? default;

        private DialogSession Session => _events!.Session;

        public IDialogWindow Create(object? owner, IDialogWindowEvents events)
        {
            _events = events;
            _owner = owner is LibreHandle handle ? handle : default;
            service._handles.TryGet(_owner, out ILibreWindow? ownerWindow);
            (_anchor, _workArea) = LibreDialogPlacement.Resolve(service._monitors, ownerWindow, CenterOnOwner);
            return this;
        }

        public Vector2 MaximumSize => new(
            Math.Max(1, _workArea.Width - ScreenMargin), Math.Max(1, _workArea.Height - ScreenMargin));

        public void Update(DialogWindowRequest request)
        {
            int width = (int)MathF.Ceiling(request.Size.X);
            int height = (int)MathF.Ceiling(request.Size.Y);
            int x = _anchor.X + ((_anchor.Width - width) / 2);
            int y = _anchor.Y + ((_anchor.Height - height) / 2);
            x = Math.Clamp(x, _workArea.X, Math.Max(_workArea.X, _workArea.Right - width));
            y = Math.Clamp(y, _workArea.Y, Math.Max(_workArea.Y, _workArea.Bottom - height));
            LibreRectangle bounds = new(x, y, width, height);
            LibreSize size = new(width, height);
            if (_window is { } shown)
            {
                if (shown.Title != request.Caption) shown.Title = request.Caption;
                if (shown.CanClose != request.CanClose) shown.CanClose = request.CanClose;
                if (shown.CanMinimize != request.CanMinimize) shown.CanMinimize = request.CanMinimize;
                shown.SetSizeConstraints(size, size);
                shown.Bounds = bounds;
                return;
            }

            LibreWindowCreateOptions options = new(
                request.Caption,
                bounds,
                // A tool window cannot be minimized.
                request.CanMinimize ? LibreWindowOptions.Decorated : LibreWindowOptions.Decorated | LibreWindowOptions.ToolWindow,
                _owner,
                LibreWindowCoordinateMode.Logical,
                InitialDpiScale: 1d,
                InitialState: LibreWindowState.Normal,
                ShowInTaskbar: false,
                CanMinimize: request.CanMinimize,
                CanMaximize: false,
                MinimumSize: size,
                MaximumSize: size,
                CanClose: request.CanClose);
            ILibreWindow window = _window = service._windows.Create(options, this);
            UseDialogFrame(window, Session.Theme);
            // Each call can bring input that ends the dialog.
            if (Session.IsOpen) window.Show();
            if (Session.IsOpen) service._painting.InvalidateAll(window.Handle);
            if (Session.IsOpen) window.Activate();
        }

        public void RunModal(IDialogWindow window, Func<bool> isOpen)
        {
            lifecycle?.Begin(_window as ILibreModalWindow);
            if (isOpen())
            {
                service._dispatcher.RunNested(isOpen, CancellationToken.None);
            }
        }

        /// <summary>
        ///  The dialog is over: nothing reaches it any more. Its window stays until the source frame has been released, or,
        ///  without a frame, until the service retires it.
        /// </summary>
        public void Close() => StopAnimation();

        public void Retire()
        {
            if (_retiring) throw new InvalidOperationException("Message-box retirement cannot reenter.");
            if (_window is not { } window) return;
            _retiring = true;
            try
            {
                window.Dispose();
                _window = null;
            }
            finally
            {
                _retiring = false;
            }
        }

        public bool SetClipboardText(string text)
        {
            if (!service._clipboard.IsSupported) return false;
            try
            {
                service._clipboard.SetData(new TextTransfer(text), persist: true, retryTimes: 10, retryDelay: 100);
                return true;
            }
            catch (Exception failure) when (failure is ExternalException or InvalidOperationException or PlatformNotSupportedException)
            {
                // Another program can hold the clipboard; that is no reason to end the message box.
                return false;
            }
        }

        public void Beep(DialogIconKind icon)
        {
            if (OperatingSystem.IsWindows())
            {
                MessageBeep(icon switch
                {
                    DialogIconKind.Error => 0x10,
                    DialogIconKind.Question => 0x20,
                    DialogIconKind.Warning => 0x30,
                    DialogIconKind.Information => 0x40,
                    _ => 0u,
                });
            }
        }

        public void Invalidate()
        {
            if (_window is { } window)
            {
                service._painting.InvalidateAll(window.Handle);
            }

            if (!Session.IsAnimating)
            {
                StopAnimation();
            }
            else if (_animation is null && service._timers is { } timers)
            {
                _animationTime = Stopwatch.GetTimestamp();
                _animation = timers.Start(TimeSpan.FromMilliseconds(16), repeating: true, () =>
                {
                    long now = Stopwatch.GetTimestamp();
                    TimeSpan elapsed = Stopwatch.GetElapsedTime(_animationTime, now);
                    _animationTime = now;
                    Session.Advance(elapsed);
                });
            }
        }

        private void StopAnimation()
        {
            _animation?.Dispose();
            _animation = null;
        }

        // With a source frame the exact native window stays until the frame has been released, so its own close is refused
        // although the answer has been taken.
        bool ILibreWindowEvents.Closing()
            => (!Session.IsOpen || _events!.Closing()) && lifecycle is null;

        void ILibreWindowEvents.Closed() => _events!.Closed();

        void ILibreWindowEvents.BoundsChanged(LibreRectangle bounds) => InvalidateOpen();

        void ILibreWindowEvents.StateChanged(LibreWindowState state)
        {
        }

        void ILibreWindowEvents.PresentationScaleChanged(double scale) => InvalidateOpen();

        void ILibreWindowEvents.PaintRequested(ILibrePaintFrame frame)
        {
            // A window that the system made larger has no edge of another color.
            using SolidBrush background = new(ToColor(Session.Theme.CommandArea));
            frame.Graphics.FillRectangle(background, 0, 0, frame.SurfaceBounds.Width, frame.SurfaceBounds.Height);
            _events!.Draw(frame.Graphics.DrawingContext);
        }

        void ILibreWindowEvents.Input(in LibreInputEvent inputEvent)
        {
            DialogSession session = Session;
            if (!session.IsOpen) return;
            Vector2 point = new(inputEvent.Position.X, inputEvent.Position.Y);
            switch (inputEvent.Kind)
            {
                case LibreInputEventKind.KeyDown:
                    KeyDown(session, inputEvent.Key, inputEvent.Modifiers);
                    break;
                case LibreInputEventKind.KeyUp when inputEvent.Key == LibreKey.Space:
                    session.KeyUp(DialogKey.Space);
                    break;
                // Letters outside the Latin alphabet have no key of their own.
                case LibreInputEventKind.TextInput when inputEvent.Text is [> '\u007F' and var character]:
                    session.CharacterDown(character, ToModifiers(inputEvent.Modifiers));
                    break;
                case LibreInputEventKind.PointerDown when inputEvent.Button == LibrePointerButton.Primary:
                    session.PointerDown(point);
                    break;
                case LibreInputEventKind.PointerUp when inputEvent.Button == LibrePointerButton.Primary:
                    session.PointerUp(point);
                    break;
                case LibreInputEventKind.PointerMove:
                    session.PointerMove(point);
                    break;
                case LibreInputEventKind.PointerLeave:
                    session.PointerLeave();
                    break;
                case LibreInputEventKind.PointerCancel:
                case LibreInputEventKind.FocusLost:
                    session.CancelInput();
                    break;
                case LibreInputEventKind.PointerWheel:
                    session.Wheel(inputEvent.Delta.Y / -120f);
                    break;
                case LibreInputEventKind.PointerScroll when inputEvent.NativeScroll is { } scroll:
                    // Three lines of about 16 points are one step of a wheel.
                    session.Wheel((float)(scroll.Unit == LibreNativeScrollUnit.Points ? scroll.Y / -48 : -scroll.Y));
                    break;
            }
        }

        private void KeyDown(DialogSession session, LibreKey key, LibreInputModifiers modifiers)
        {
            LibreInputModifiers command = OperatingSystem.IsMacOS() ? LibreInputModifiers.Meta : LibreInputModifiers.Control;
            if ((key == LibreKey.C && modifiers == command)
                || (key == LibreKey.Insert && modifiers == LibreInputModifiers.Control))
            {
                _events!.Copy();
                return;
            }

            DialogKey? dialogKey = key switch
            {
                LibreKey.Enter or LibreKey.NumPadEnter => DialogKey.Enter,
                LibreKey.Space => DialogKey.Space,
                LibreKey.Escape => DialogKey.Escape,
                LibreKey.Tab => DialogKey.Tab,
                LibreKey.Left => DialogKey.Left,
                LibreKey.Right => DialogKey.Right,
                LibreKey.Up => DialogKey.Up,
                LibreKey.Down => DialogKey.Down,
                LibreKey.Home => DialogKey.Home,
                LibreKey.End => DialogKey.End,
                LibreKey.PageUp => DialogKey.PageUp,
                LibreKey.PageDown => DialogKey.PageDown,
                LibreKey.F1 => DialogKey.F1,
                _ => null,
            };
            if (dialogKey is { } known)
            {
                session.KeyDown(known, ToModifiers(modifiers));
            }
            else if (key is >= LibreKey.A and <= LibreKey.Z)
            {
                session.CharacterDown((char)('A' + (key - LibreKey.A)), ToModifiers(modifiers));
            }
        }

        private static DialogModifiers ToModifiers(LibreInputModifiers modifiers)
            => (modifiers.HasFlag(LibreInputModifiers.Shift) ? DialogModifiers.Shift : 0)
                | (modifiers.HasFlag(LibreInputModifiers.Control) ? DialogModifiers.Control : 0)
                | (modifiers.HasFlag(LibreInputModifiers.Alt) ? DialogModifiers.Alt : 0)
                | (modifiers.HasFlag(LibreInputModifiers.Meta) ? DialogModifiers.Command : 0);

        internal static Color ToColor(Vector4 color)
            => Color.FromArgb((int)(color.W * 255f + 0.5f), (int)(color.X * 255f + 0.5f), (int)(color.Y * 255f + 0.5f), (int)(color.Z * 255f + 0.5f));

        private void InvalidateOpen()
        {
            if (Session.IsOpen) Invalidate();
        }

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool MessageBeep(uint type);
    }

    private sealed class TextTransfer(string text) : ILibreDataTransfer
    {
        private static readonly string[] s_formats = ["UnicodeText", "Text"];

        public IReadOnlyList<string> Formats => s_formats;

        public bool Contains(string format, bool autoConvert) => s_formats.Contains(format);

        public object? GetData(string format, bool autoConvert) => Contains(format, autoConvert) ? text : null;
    }
}

/// <summary>A window that can have the frame of a dialog.</summary>
internal interface IDialogFrameWindow
{
    /// <summary>
    ///  Gives the window the frame of a dialog: a title bar that is light or dark as its contents, and on Windows the
    ///  usual close button and, where <paramref name="titleBar"/> is given, its colors. Call it before the window is shown.
    /// </summary>
    void UseDialogFrame(bool dark, (Color Back, Color Text)? titleBar);
}
