// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Globalization;
using FluentAssertions;
using LibreWinForms.Platform;
using ProGPU.Backend;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public partial class ProGpuMessageBoxServiceTests
{
    [Fact]
    public void Show_CreatesPaintsAndNavigatesRealTypedModalWindow()
    {
        using var host = new MessageBoxHost();
        ProGpuMessageBoxService service = host.CreateService();
        host.EnqueueInput(new LibreInputEvent(
            LibreInputEventKind.KeyDown,
            1,
            LibreInputModifiers.None,
            LibreKey.Left,
            null,
            default,
            default,
            LibrePointerButton.None));
        host.EnqueueInput(new LibreInputEvent(
            LibreInputEventKind.KeyDown,
            2,
            LibreInputModifiers.None,
            LibreKey.Enter,
            null,
            default,
            default,
            LibrePointerButton.None));

        LibreMessageBoxResult result = service.Show(new LibreMessageBoxRequest(
            "Choose one of the available actions.",
            "Question",
            LibreMessageBoxButtons.YesNo,
            LibreMessageBoxIcon.Question,
            LibreMessageBoxDefaultButton.Button1,
            LibreMessageBoxOptions.RightAlign | LibreMessageBoxOptions.RightToLeftReading,
            ShowHelp: false,
            Owner: default));

        result.Should().Be(LibreMessageBoxResult.No);
        host.LastCreateOptions.Title.Should().Be("Question");
        host.LastCreateOptions.Options.Should().HaveFlag(LibreWindowOptions.Decorated);
        host.LastCreateOptions.Options.Should().HaveFlag(LibreWindowOptions.ToolWindow);
        host.LastCreateOptions.ShowInTaskbar.Should().BeFalse();
        host.LastCreateOptions.CanMinimize.Should().BeFalse();
        host.LastCreateOptions.CanMaximize.Should().BeFalse();
        host.LastCreateOptions.CanClose.Should().BeFalse();
        host.LastCreateOptions.MinimumSize.Should().Be(host.LastCreateOptions.MaximumSize);
        host.WindowShown.Should().BeTrue();
        host.WindowActivated.Should().BeTrue();
        host.PaintCount.Should().BeGreaterThan(0);
        host.Handles.Count.Should().Be(0);
    }

    [Fact]
    public void Show_UsesEscapeForCancelAndRejectsCloseWhenButtonsHaveNoCancelResult()
    {
        using var cancelHost = new MessageBoxHost();
        var cancelService = cancelHost.CreateService();
        cancelHost.EnqueueInput(new LibreInputEvent(
            LibreInputEventKind.KeyDown,
            1,
            LibreInputModifiers.None,
            LibreKey.Escape,
            null,
            default,
            default,
            LibrePointerButton.None));

        cancelService.Show(CreateRequest(LibreMessageBoxButtons.OKCancel))
            .Should().Be(LibreMessageBoxResult.Cancel);
        cancelHost.LastCreateOptions.CanClose.Should().BeTrue();

        using var noCancelHost = new MessageBoxHost();
        var noCancelService = noCancelHost.CreateService();
        noCancelHost.EnqueueCloseAttempt();
        noCancelHost.EnqueueInput(new LibreInputEvent(
            LibreInputEventKind.KeyDown,
            2,
            LibreInputModifiers.None,
            LibreKey.Enter,
            null,
            default,
            default,
            LibrePointerButton.None));

        noCancelService.Show(CreateRequest(LibreMessageBoxButtons.YesNo))
            .Should().Be(LibreMessageBoxResult.Yes);
        noCancelHost.CloseWasRejected.Should().BeTrue();
        noCancelHost.LastCreateOptions.CanClose.Should().BeFalse();
    }

    [Fact]
    public void Show_RejectsHelpAndWrongThreadBeforeCreatingWindow()
    {
        using var host = new MessageBoxHost();
        ProGpuMessageBoxService service = host.CreateService();
        LibreMessageBoxRequest helpRequest = CreateRequest(LibreMessageBoxButtons.OK) with { ShowHelp = true };

        Action showHelp = () => service.Show(helpRequest);
        showHelp.Should().Throw<PlatformNotSupportedException>()
            .WithMessage("*local-OS help launcher*");
        host.WindowCreateCount.Should().Be(0);

        host.HasDispatcherAccess = false;
        Action wrongThread = () => service.Show(CreateRequest(LibreMessageBoxButtons.OK));
        wrongThread.Should().Throw<InvalidOperationException>()
            .WithMessage("*owning dispatcher thread*");
        host.WindowCreateCount.Should().Be(0);
    }

    [Fact]
    public void Show_HasTheLanguageOfTheUserAndCopiesItsText()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        using var host = new MessageBoxHost();
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
            host.EnqueueInput(MessageBoxKey(LibreKey.C) with
            {
                Modifiers = OperatingSystem.IsMacOS() ? LibreInputModifiers.Meta : LibreInputModifiers.Control,
            });
            host.EnqueueInput(MessageBoxKey(LibreKey.N));

            // N is the access key of the second button in this language too.
            host.CreateService().Show(CreateRequest(LibreMessageBoxButtons.YesNoCancel)).Should().Be(LibreMessageBoxResult.No);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }

        host.ClipboardText.Should().Contain("caption").And.Contain("message").And.Contain("\u662F   \u5426   ");
    }

    [Fact]
    public void Show_PressesTheButtonUnderThePointer()
    {
        using var host = new MessageBoxHost();
        host.BeforeRunNested = () =>
        {
            // The last button stands in the bottom right corner.
            LibreRectangle bounds = host.LastCreateOptions.Bounds;
            LibreInputEvent down = MessageBoxKey(LibreKey.Unknown) with
            {
                Kind = LibreInputEventKind.PointerDown,
                Button = LibrePointerButton.Primary,
                Position = new(bounds.Width - 50, bounds.Height - 30),
            };
            host.EnqueueInput(down);
            host.EnqueueInput(down with { Kind = LibreInputEventKind.PointerUp });
        };

        host.CreateService().Show(CreateRequest(LibreMessageBoxButtons.AbortRetryIgnore)).Should().Be(LibreMessageBoxResult.Ignore);
    }

    [Theory]
    [InlineData(2d, 2d)] // macOS and iOS: the desktop is measured in points.
    [InlineData(1.5d, 1d)] // Windows: the desktop is measured in pixels.
    public void Show_CentersOnAnOwnerThatIsMeasuredInPixels(double dpiScale, double nativeScale)
    {
        using var host = new MessageBoxHost();
        LibreRectangle screen = new(0, 0, (int)(1200 * dpiScale / nativeScale), (int)(900 * dpiScale / nativeScale));
        host.Monitor = new("primary", screen, screen, dpiScale, true) { NativeCoordinateScale = nativeScale };
        // 600x400 logical units at 500,400: the center is 800,600.
        using ILibreWindow owner = host.Create(new LibreWindowCreateOptions(
            "owner",
            new((int)(500 * dpiScale), (int)(400 * dpiScale), (int)(600 * dpiScale), (int)(400 * dpiScale)),
            LibreWindowOptions.Decorated,
            default,
            LibreWindowCoordinateMode.DevicePixels,
            InitialDpiScale: dpiScale), new SilentWindowEvents());
        LibreRectangle bounds = default;
        host.BeforeRunNested = () =>
        {
            bounds = host.LastCreateOptions.Bounds;
            host.EnqueueInput(MessageBoxKey(LibreKey.Enter));
        };

        host.CreateService().Show(CreateRequest(LibreMessageBoxButtons.OK) with { Owner = owner.Handle });

        (bounds.X + (bounds.Width / 2)).Should().BeCloseTo(800, 1);
        (bounds.Y + (bounds.Height / 2)).Should().BeCloseTo(600, 1);
    }

    private static LibreMessageBoxRequest CreateRequest(LibreMessageBoxButtons buttons)
        => new(
            "message",
            "caption",
            buttons,
            LibreMessageBoxIcon.None,
            LibreMessageBoxDefaultButton.Button1,
            LibreMessageBoxOptions.None,
            ShowHelp: false,
            Owner: default);

    [Fact]
    public void ShowTaskDialog_DrawsThePictureOfTheProgram()
    {
        using var host = new MessageBoxHost { Probe = new Point(32, 32) };
        using Bitmap picture = new(32, 32);
        using (Graphics graphics = Graphics.FromImage(picture)) graphics.Clear(Color.FromArgb(255, 200, 0, 200));
        using MemoryStream stream = new();
        picture.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        using Icon icon = new(stream);
        host.EnqueueInput(new LibreInputEvent(LibreInputEventKind.KeyDown, 1, LibreInputModifiers.None, LibreKey.Enter,
            null, default, default, LibrePointerButton.None));

        int result = host.CreateService().ShowTaskDialog(
            new LibreTaskDialogRequest(
                new LibreTaskDialogPage
                {
                    Caption = "Task",
                    Heading = "Choose what to do with the file",
                    Text = "The file was changed by another program.",
                    Icon = new LibreTaskDialogIcon(LibreTaskDialogIconKind.Picture, icon),
                    Buttons =
                    [
                        new LibreTaskDialogButton(100, "&Load it again", "Your changes are lost", IsCommandLink: true),
                        new LibreTaskDialogButton(101, "&Keep mine", IsCommandLink: true),
                        new LibreTaskDialogButton(2, Text: null),
                    ],
                    DefaultButtonId = 101,
                    HasProgressBar = true,
                    ExpandedInformation = "Details",
                    Footnote = "Footnote",
                    FootnoteIcon = new LibreTaskDialogIcon(LibreTaskDialogIconKind.Shield),
                },
                default,
                CenterOnOwner: true),
            new SilentTaskDialogEvents(),
            static _ => { },
            lifecycle: null);

        result.Should().Be(101);
        host.ProbedColor.Should().Be(Color.FromArgb(255, 200, 0, 200));
        host.Handles.Count.Should().Be(0);
    }

    [Fact]
    public void ShowTaskDialog_TellsAScreenReaderItsPartsAndTakesItsActions()
    {
        using var host = new MessageBoxHost();
        List<(string Id, CocoaAccessibilityNotification Kind)> told = [];
        List<CocoaAccessibilityNode> opened = [];
        host.BeforeRunNested = () =>
        {
            var reader = (ICocoaAccessibilitySource)host.WindowEvents;
            reader.SetNotificationSink((id, kind) => told.Add((id, kind)));
            CocoaAccessibilityNode Get(CocoaAccessibilityRole role, int index = 0)
                => reader.CreateNodes().Where(node => node.Role == role).ElementAt(index);

            Get(CocoaAccessibilityRole.Header).Should().Match<CocoaAccessibilityNode>(node =>
                node.Label == "Choose" && node.HeadingLevel == 1);
            CocoaAccessibilityNode text = Get(CocoaAccessibilityRole.StaticText);
            text.Label.Should().Be("The file was changed.");
            text.Frame.Width.Should().BePositive();
            reader.PerformPress(text.Id).Should().BeFalse();
            CocoaAccessibilityNode load = Get(CocoaAccessibilityRole.Button);
            load.Label.Should().Be("Load it again");
            load.HelpText.Should().Be("Your changes are lost");
            Get(CocoaAccessibilityRole.ProgressBar).Value.Should().Be("0");

            // The check box: a press, its value, a notification and the focus.
            CocoaAccessibilityNode check = Get(CocoaAccessibilityRole.CheckBox);
            check.Value.Should().Be("off");
            long revision = reader.Revision;
            reader.PerformPress(check.Id).Should().BeTrue();
            host.RunPosted();
            Get(CocoaAccessibilityRole.CheckBox).Should().Match<CocoaAccessibilityNode>(node =>
                node.Id == check.Id && node.Value == "on" && node.IsFocused);
            reader.Revision.Should().BeGreaterThan(revision);
            told.Should().Contain((check.Id, CocoaAccessibilityNotification.ValueChanged));
            told.Should().Contain((check.Id, CocoaAccessibilityNotification.FocusedElementChanged));

            // The details add a text; the elements after it keep their identity.
            CocoaAccessibilityNode expander = Get(CocoaAccessibilityRole.DisclosureTriangle);
            expander.IsExpanded.Should().BeFalse();
            reader.TrySetExpanded(expander.Id, expanded: true).Should().BeTrue();
            host.RunPosted();
            reader.TrySetExpanded(expander.Id, expanded: true).Should().BeTrue();
            host.RunPosted();
            opened.AddRange(reader.CreateNodes());
            Get(CocoaAccessibilityRole.DisclosureTriangle).Should().Match<CocoaAccessibilityNode>(node =>
                node.Id == expander.Id && node.IsExpanded == true);
            Get(CocoaAccessibilityRole.CheckBox).Id.Should().Be(check.Id);
            told.Should().Contain(entry => entry.Kind == CocoaAccessibilityNotification.LayoutChanged);

            CocoaAccessibilityNode keep = Get(CocoaAccessibilityRole.Button, 1);
            reader.TryRequestFocus(keep.Id).Should().BeTrue();
            Get(CocoaAccessibilityRole.Button, 1).IsFocused.Should().BeTrue();
            reader.PerformPress(keep.Id).Should().BeTrue();
            host.RunPosted();
            reader.PerformPress(keep.Id).Should().BeFalse("the dialog is over");
        };

        int result = host.CreateService().ShowTaskDialog(
            new LibreTaskDialogRequest(
                new LibreTaskDialogPage
                {
                    Caption = "Task",
                    Heading = "Choose",
                    Text = "The file was changed.",
                    Buttons =
                    [
                        new LibreTaskDialogButton(100, "&Load it again", "Your changes are lost", IsCommandLink: true),
                        new LibreTaskDialogButton(101, "&Keep mine", IsCommandLink: true),
                    ],
                    HasProgressBar = true,
                    VerificationText = "&Do this for all files",
                    ExpandedInformation = "Details",
                },
                default,
                CenterOnOwner: true),
            new SilentTaskDialogEvents(),
            static _ => { },
            lifecycle: null);

        result.Should().Be(101);
        opened.Should().Contain(node => node.Label == "Details");
    }

    private sealed class SilentWindowEvents : ILibreWindowEvents
    {
        public bool Closing() => true;
        public void Closed() { }
        public void BoundsChanged(LibreRectangle bounds) { }
        public void StateChanged(LibreWindowState state) { }
        public void PresentationScaleChanged(double scale) { }
        public void PaintRequested(ILibrePaintFrame frame) { }
        public void Input(in LibreInputEvent inputEvent) { }
    }

    private sealed class SilentTaskDialogEvents : ILibreTaskDialogEvents
    {
        public void Created() { }
        public void Navigated() { }
        public void Destroyed() { }
        public bool ButtonClicked(int id) => true;
        public void RadioButtonClicked(int id) { }
        public void VerificationClicked(bool isChecked) { }
        public void ExpanderClicked(bool isExpanded) { }
        public void LinkClicked(string href) { }
        public void HelpRequested() { }
    }

    private sealed class MessageBoxHost :
        ILibreDispatcher,
        ILibreWindowService,
        ILibreMonitorService,
        ILibrePaintService,
        ILibreClipboardService,
        IDisposable
    {
        private readonly Queue<Action> _nestedActions = new();
        private TestWindow? _window;

        internal ManagedLibreHandleRegistry Handles { get; } = new();

        internal bool HasDispatcherAccess { get; set; } = true;

        internal List<string> Operations { get; } = [];

        internal List<int> DisposeThreadIds { get; } = [];

        internal LibreMonitor Monitor { get; set; } = new("primary", new(0, 0, 1280, 720), new(0, 0, 1280, 680), 1d, true);

        internal bool CreateModalWindow { get; set; }

        internal bool ModalPolicyEnabled { get; set; } = true;

        internal int ModalBeginCount { get; private set; }

        internal int RunNestedCount { get; private set; }

        internal int PostedCallbackCount { get; private set; }

        internal int WindowCloseCount { get; private set; }

        internal int WindowDisposeAttempts { get; private set; }

        internal int WindowDisposeCount { get; private set; }

        internal int RemainingDisposeFailures { get; set; }

        internal Exception DisposeFailure { get; } = new InvalidOperationException("Recorded window disposal failure.");

        internal Action? BeforeRunNested { get; set; }

        internal bool ReturnEarlyFromRunNested { get; set; }

        internal ILibreWindow Window => _window!;

        internal LibreWindowCreateOptions LastCreateOptions { get; private set; }

        internal int WindowCreateCount { get; private set; }

        internal bool WindowShown { get; set; }

        internal bool WindowActivated { get; set; }

        internal bool CloseWasRejected { get; set; }

        internal int PaintCount { get; private set; }

        internal string? ClipboardText { get; private set; }

        public bool IsSupported => true;

        public void Clear() => ClipboardText = null;

        public ILibreDataTransfer? GetData() => null;

        public void SetData(ILibreDataTransfer data, bool persist, int retryTimes, int retryDelay)
            => ClipboardText = (string?)data.GetData("UnicodeText", autoConvert: false);

        public int ManagedThreadId => Environment.CurrentManagedThreadId;

        public bool CheckAccess() => HasDispatcherAccess;

        internal ProGpuMessageBoxService CreateService()
            => new(this, Handles, this, this, this, this, DefaultLibreSystemSettingsService.Instance);

        internal void EnqueueInput(LibreInputEvent inputEvent)
            => _nestedActions.Enqueue(() => _window!.Events.Input(inputEvent));

        internal void EnqueueCloseAttempt()
            => _nestedActions.Enqueue(() => CloseWasRejected = !_window!.TryClose());

        internal ILibreWindowEvents WindowEvents => _window!.Events;

        internal void RunPosted()
        {
            while (_nestedActions.TryDequeue(out Action? action)) action();
        }

        internal void SendInput(LibreInputEvent inputEvent) => _window!.Events.Input(inputEvent);

        public void Post(Action callback)
        {
            PostedCallbackCount++;
            _nestedActions.Enqueue(callback);
        }

        public void Send(Action callback) => callback();

        public void PumpOnce()
        {
            if (_nestedActions.TryDequeue(out Action? action))
            {
                action();
            }
        }

        public void Run(CancellationToken cancellationToken)
            => RunNested(() => true, cancellationToken);

        public void RunNested(Func<bool> continueCondition, CancellationToken cancellationToken)
        {
            Operations.Add("run");
            RunNestedCount++;
            BeforeRunNested?.Invoke();
            if (ReturnEarlyFromRunNested)
            {
                return;
            }

            int iterations = 0;
            while (continueCondition())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!_nestedActions.TryDequeue(out Action? action))
                {
                    throw new InvalidOperationException("The test modal loop ran out of input.");
                }

                action();
                if (++iterations > 16)
                {
                    throw new InvalidOperationException("The test modal loop did not terminate.");
                }
            }
        }

        public void RequestExit()
        {
        }

        public ILibreWindow Create(in LibreWindowCreateOptions options, ILibreWindowEvents events)
        {
            LastCreateOptions = options;
            WindowCreateCount++;
            Operations.Add("create");
            _window = CreateModalWindow
                ? new ModalTestWindow(this, Handles, options, events)
                : new TestWindow(this, Handles, options, events);
            return _window;
        }

        public IReadOnlyList<LibreMonitor> GetMonitors()
            => [Monitor];

        public LibreMonitor GetNearest(LibreRectangle bounds)
        {
            _ = bounds;
            return GetMonitors()[0];
        }

        public Graphics CreateGraphics(LibreHandle target, LibrePoint origin, LibreRectangle clipRectangle)
        {
            _ = target;
            _ = origin;
            _ = clipRectangle;
            throw new NotSupportedException();
        }

        public void Invalidate(LibreHandle target, LibreRectangle dirtyRectangle)
        {
            _ = dirtyRectangle;
            InvalidateAll(target);
        }

        public void InvalidateAll(LibreHandle target)
        {
            target.Should().Be(_window!.Handle);
            using var bitmap = new Bitmap(
                Math.Max(1, LastCreateOptions.Bounds.Width),
                Math.Max(1, LastCreateOptions.Bounds.Height));
            using Graphics graphics = Graphics.FromImage(bitmap);
            _window.Events.PaintRequested(new TestPaintFrame(
                graphics,
                new LibreRectangle(0, 0, bitmap.Width, bitmap.Height)));
            PaintCount++;
            if (Probe is { } probe) ProbedColor = bitmap.GetPixel(probe.X, probe.Y);
        }

        internal Bitmap Paint(Size size)
        {
            Bitmap bitmap = new(size.Width, size.Height);
            using Graphics graphics = Graphics.FromImage(bitmap);
            _window!.Events.PaintRequested(new TestPaintFrame(graphics, new LibreRectangle(0, 0, size.Width, size.Height)));
            return bitmap;
        }

        /// <summary>A point of the contents whose color the test wants to know.</summary>
        internal Point? Probe { get; init; }

        internal Color ProbedColor { get; private set; }

        public void Present(LibreHandle target)
        {
            _ = target;
        }

        public void Dispose()
        {
            _window?.Dispose();
            Handles.Count.Should().Be(0);
        }

        private sealed class TestPaintFrame(Graphics graphics, LibreRectangle bounds) : ILibrePaintFrame
        {
            public Graphics Graphics { get; } = graphics;

            public LibreRectangle SurfaceBounds { get; } = bounds;

            public LibreRectangle DirtyRectangle { get; } = bounds;
        }

        private class TestWindow : ILibreWindow
        {
            private readonly MessageBoxHost _host;
            private readonly ManagedLibreHandleRegistry _handles;
            private bool _disposed;

            internal TestWindow(
                MessageBoxHost host,
                ManagedLibreHandleRegistry handles,
                in LibreWindowCreateOptions options,
                ILibreWindowEvents events)
            {
                _host = host;
                _handles = handles;
                Events = events;
                Title = options.Title;
                Owner = options.Owner;
                Bounds = options.Bounds;
                CoordinateMode = options.CoordinateMode;
                DpiScale = options.InitialDpiScale;
                ShowInTaskbar = options.ShowInTaskbar;
                CanMinimize = options.CanMinimize;
                CanMaximize = options.CanMaximize;
                CanClose = options.CanClose;
                Handle = handles.Allocate(this, LibreHandleKind.Window);
            }

            internal ILibreWindowEvents Events { get; }

            public LibreHandle Handle { get; }

            public string Title { get; set; }

            public LibreHandle Owner { get; set; }

            public LibreRectangle Bounds { get; set; }

            public LibreWindowState State { get; set; }

            public bool Visible { get; private set; }

            public bool Enabled { get; set; } = true;

            public bool TopMost { get; set; }

            public LibreWindowBorder Border { get; set; }

            public bool ShowInTaskbar { get; set; }

            public bool CanMinimize { get; set; }

            public bool CanMaximize { get; set; }

            public bool CanClose { get; set; }

            public double Opacity { get; set; } = 1d;

            public LibreWindowCoordinateMode CoordinateMode { get; }

            public double FramebufferScale => 1d;

            public double DpiScale { get; }

            public void SetZOrder(LibreWindowZOrder value)
            {
                _ = value;
            }

            public void SetCursor(LibreCursorShape shape)
            {
                _ = shape;
            }

            public void SetCursorVisible(bool visible)
            {
                _ = visible;
            }

            public void SetSizeConstraints(LibreSize minimum, LibreSize maximum)
            {
                _ = minimum;
                _ = maximum;
            }

            public void SetIcons(IReadOnlyList<LibreWindowIcon> icons)
            {
                _ = icons;
            }

            public void Show()
            {
                _host.Operations.Add("show");
                Visible = true;
                _host.WindowShown = true;
            }

            public void Hide() => Visible = false;

            public void Activate()
            {
                _host.Operations.Add("activate");
                _host.WindowActivated = true;
            }

            public void PresentPendingPaint()
            {
            }

            public void Close()
            {
                _host.WindowCloseCount++;
                TryClose();
            }

            internal bool TryClose()
            {
                if (!Events.Closing())
                {
                    return false;
                }

                Dispose();
                return true;
            }

            public void Dispose()
            {
                _host.WindowDisposeAttempts++;
                _host.DisposeThreadIds.Add(Environment.CurrentManagedThreadId);
                if (_disposed)
                {
                    return;
                }

                _host.Operations.Add("dispose");
                if (_host.RemainingDisposeFailures > 0)
                {
                    _host.RemainingDisposeFailures--;
                    throw _host.DisposeFailure;
                }

                _disposed = true;
                _host.WindowDisposeCount++;
                Visible = false;
                _handles.Release(Handle);
                Events.Closed();
            }
        }

        private sealed class ModalTestWindow : TestWindow, ILibreModalWindow
        {
            private readonly MessageBoxHost _host;

            internal ModalTestWindow(
                MessageBoxHost host,
                ManagedLibreHandleRegistry handles,
                in LibreWindowCreateOptions options,
                ILibreWindowEvents events)
                : base(host, handles, options, events)
            {
                _host = host;
            }

            public bool BeginModalDialog()
            {
                _host.Operations.Add("window-modal-begin");
                _host.ModalBeginCount++;
                return _host.ModalPolicyEnabled;
            }

            public void ReleaseModalDialog(Action completed) => completed();
        }
    }
}
