// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Runtime.InteropServices;
using LeXtudio.UI.Text.Core;
using Silk.NET.Windowing;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>What has the keyboard focus in a window and takes text, and where its caret is.</summary>
/// <param name="Target">The element or control; another one ends the composition of the last.</param>
/// <param name="X">In GLFW window coordinates, as the other three.</param>
internal readonly record struct DesktopTextCaret(
    object Target, double X, double Y, double Width, double Height, CoreTextInputScope Scope = CoreTextInputScope.Default);

/// <summary>The window a <see cref="DesktopTextInput"/> works for: Windows Presentation Foundation's or Windows Forms'.</summary>
internal interface IDesktopTextInputClient
{
    /// <summary>The scale TextCore gets with the caret; 1 where the caret is already in the units of the desktop.</summary>
    double CaretScale { get; }

    /// <returns>False when nothing with the keyboard focus composes text, such as a password box.</returns>
    bool TryGetCaret(out DesktopTextCaret caret);

    /// <summary>Shows text that is still being composed; empty, with a caret of -1, when that has finished.</summary>
    void SetComposition(string text, int caret);

    /// <summary>Types the final text.</summary>
    void Commit(string text);
}

/// <summary>
/// The input method of the desktop (macOS text input, IMM on Windows, IBus on X11, text-input-v3 on Wayland) for one native window,
/// through TextCore. Windows Presentation Foundation and Windows Forms share it.
/// </summary>
/// <remarks>
/// <para>
/// TextCore edits a document; here the document is only the text being composed, so it is empty between
/// compositions and the window's own text never has to be copied out.
/// </para>
/// </remarks>
internal sealed class DesktopTextInput : IDisposable
{
    private readonly IWindow _window;
    private readonly IDesktopTextInputClient _client;
    private readonly bool _forwardsKeys;
    private CoreTextEditContext? _context;
    private DesktopTextCaret? _sent;
    private bool _attachFailed;
    // An editor that edits its whole document through the window's context, and how it learns that this is over.
    private object? _borrower;
    private Action? _loanEnded;

    // The composition, which is the whole of TextCore's document.
    private string _text = string.Empty;
    private int _caret;
    // The context that handles a key now. What it types can take the focus away, which drops the context.
    private CoreTextEditContext? _keyContext;
    private bool _isComposing;
    // Where the caret was when the composition began: the input method puts its candidates there.
    private DesktopTextCaret? _compositionAnchor;

    private DesktopTextInput(IWindow window, IDesktopTextInputClient client, bool forwardsKeys)
    {
        _window = window;
        _client = client;
        _forwardsKeys = forwardsKeys;
    }

    /// <summary>True on X11, where the window passes each key to the input method before it handles the key.</summary>
    internal bool ForwardsKeys => _forwardsKeys && _context is not null;

    /// <summary>The input method for a window, or null where TextCore has none for this desktop.</summary>
    internal static DesktopTextInput? TryCreate(IWindow window, IDesktopTextInputClient client)
    {
        bool x11 = OperatingSystem.IsLinux() && window.Native?.Wayland is null && window.Native?.X11 is not null;
        bool win32 = OperatingSystem.IsWindows() && window.Native?.Win32 is not null;
        if (!win32 && !OperatingSystem.IsMacOS() && !(OperatingSystem.IsLinux() && (window.Native?.Wayland is not null || x11)))
            return null;
        return new DesktopTextInput(window, client, x11);
    }

    /// <summary>
    /// On X11 GLFW would pass keys to the input method over XIM, which shows no composition in the window and puts the
    /// candidates anywhere, and Xlib waits without a limit, the user interface with it, when the input method ends just
    /// then. TextCore reaches the input method over IBus (IBus itself, or Fcitx 5's IBus frontend), so GLFW is told to
    /// open no XIM before it starts. Dead keys and the compose key are Xlib's own and stay.
    /// </summary>
    internal static void PrepareX11BeforeGlfw(bool x11Session)
    {
        if (!OperatingSystem.IsLinux() || !x11Session)
            return;

        // GLFW reads the variable from the C environment, which Environment.SetEnvironmentVariable does not change.
        _ = setenv("XMODIFIERS", "@im=none", 1);
    }

    [DllImport("libc", EntryPoint = "setenv")]
    private static extern int setenv(string name, string value, int overwrite);

    /// <summary>Connects to the input method now rather than when text first takes the keyboard focus.</summary>
    internal void Attach() => EnsureContext();

    /// <summary>Passes a key to the input method before the window handles it (X11 only).</summary>
    /// <returns>True when the input method took the key: the window must ignore it and the text it makes.</returns>
    internal bool ProcessKey(int? windowsVirtualKey, bool shift, bool control)
    {
        if (!ForwardsKeys || (_sent is null && _borrower is null) || windowsVirtualKey is not { } virtualKey)
            return false;

        CoreTextEditContext context = _context!;
        _keyContext = context;
        try
        {
            return context.ProcessKeyEvent(virtualKey, shift, control);
        }
        finally
        {
            _keyContext = null;
            if (!ReferenceEquals(context, _context))
                context.Dispose();
        }
    }

    /// <summary>Tells the input method what has the keyboard focus and where its caret is.</summary>
    internal void Update()
    {
        if (_borrower is not null)
            return;

        if (!_client.TryGetCaret(out DesktopTextCaret caret))
        {
            if (_sent is not null)
            {
                _sent = null;
                EndComposition(commit: false);
                _context?.NotifyFocusLeave();
                LeaveWin32Window();
            }

            return;
        }

        caret = caret with
        {
            X = Math.Floor(caret.X),
            Y = Math.Floor(caret.Y),
            Width = Math.Max(1, Math.Ceiling(caret.Width)),
            Height = Math.Max(1, Math.Ceiling(caret.Height)),
        };
        if (_sent == caret || !EnsureContext())
            return;

        CoreTextEditContext context = _context!;
        bool newTarget = _sent is not { } sent || !ReferenceEquals(sent.Target, caret.Target);
        if (newTarget && _sent is not null)
        {
            EndComposition(commit: false);
            context.NotifyFocusLeave();
            CancelWin32Composition();
        }

        _sent = caret;
        context.InputScope = caret.Scope;
        if (newTarget)
        {
            // IBus forgets a caret it was told before the focus came.
            context.NotifySelectionChanged(new CoreTextRange { StartCaretPosition = 0, EndCaretPosition = 0 });
            context.NotifyFocusEnter();
        }

        NotifyCaret();
    }

    /// <summary>
    /// Lends the window's context to an editor that has the keyboard focus and edits its own document through it. Until the
    /// loan ends this class neither listens to the context nor tells it anything.
    /// </summary>
    /// <remarks>
    /// For Wayland, where a second context for the same window gets the same text, and the one that is disabled last
    /// disables the other as well, and for X11, where only this class gets the keys to pass to the input method.
    /// On X11 each loan has a context of its own: an input method that loses the focus while it composes answers with the
    /// next key, and would then replace text at a place in the document of another editor.
    /// </remarks>
    /// <param name="borrower">The editor; the loan of another one ends.</param>
    /// <param name="loanEnded">Called once, however the loan ends: the editor takes its handlers off there.</param>
    /// <returns>The attached context, or null where there is none to lend.</returns>
    internal CoreTextEditContext? Lend(object borrower, Action loanEnded)
    {
        if (_window.Native?.Wayland is null && !_forwardsKeys)
            return null;
        if (ReferenceEquals(_borrower, borrower))
            return _context;

        EndLoan();
        if (_sent is not null)
        {
            _sent = null;
            EndComposition(commit: false);
            _context?.NotifyFocusLeave();
        }

        if (_forwardsKeys)
        {
            DropContext();
            _attachFailed = false;
        }

        if (!EnsureContext())
            return null;

        CoreTextEditContext context = _context!;
        Listen(context, listen: false);
        _borrower = borrower;
        _loanEnded = loanEnded;
        return context;
    }

    /// <summary>Ends the loan of this editor. Does nothing when the context is lent to another one or to none.</summary>
    internal void TakeBack(object borrower)
    {
        if (ReferenceEquals(_borrower, borrower))
            EndLoan();
    }

    private void EndLoan()
    {
        if (_borrower is null)
            return;

        // The editor still listens, so that what it is composing ends there.
        CoreTextEditContext context = _context!;
        Action? loanEnded = _loanEnded;
        _borrower = null;
        _loanEnded = null;
        context.NotifyFocusLeave();
        loanEnded?.Invoke();

        if (_forwardsKeys)
        {
            DropContext();
            return;
        }

        context.IsReadOnly = false;
        context.IsInputActive = null;
        ResetText();
        Listen(context, listen: true);
    }

    /// <summary>The input method works for another window of the program.</summary>
    /// <remarks>
    /// Each window has its own text-input object, and a Wayland compositor sends what the input method composes and
    /// commits to all of them: a second open window would type the text once more.
    /// </remarks>
    private bool IsForAnotherWindow => _sent is null && _window.Native?.Wayland is not null;

    private DesktopTextCaret? Anchor => (_isComposing ? _compositionAnchor : null) ?? _sent;

    private void NotifyCaret()
    {
        if (Anchor is not { } caret)
            return;

        if (OperatingSystem.IsWindows())
        {
            // There TextCore takes units of 1/96 inch whatever the scale, and puts the candidates at the top of the caret,
            // over the text being composed.
            double units = _client.CaretScale * 96 / Math.Max(96, GetDpiForWindow(Win32Window));
            _context?.NotifyCaretRectChanged(caret.X * units, (caret.Y + caret.Height) * units, caret.Width * units, 0, 1);
            return;
        }

        _context?.NotifyCaretRectChanged(caret.X, caret.Y, caret.Width, caret.Height, _client.CaretScale);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    private bool EnsureContext()
    {
        if (_context is not null)
            return true;
        if (_attachFailed)
            return false;

        var context = CoreTextServicesManager.GetForCurrentView().CreateEditContext();
        Listen(context, listen: true);

        Silk.NET.Core.Contexts.INativeWindow? native = _window.Native;
        bool attached = OperatingSystem.IsMacOS()
            ? native?.Cocoa is { } cocoa && cocoa != 0 && context.AttachToWindowHandle(cocoa)
            : OperatingSystem.IsWindows()
                ? native?.Win32 is { } win32 && context.AttachToWindowHandle(win32.Hwnd)
            : native?.Wayland is { } wayland
                ? context.AttachToWaylandSurface(wayland.Display, wayland.Surface)
                : native?.X11 is { } x11 && context.AttachToWindowHandle((nint)x11.Window, x11.Display);
        if (!attached)
        {
            // Nothing to type into here (no input method, or none this desktop offers): keys go to the window as before.
            _attachFailed = true;
            context.Dispose();
            return false;
        }

        _context = context;
        if (OperatingSystem.IsWindows())
            _win32Procedure = GetWindowProcedure();
        return true;
    }

    // TextCore takes the messages of the input method from the window for as long as it is attached, also those for an
    // editor that handles them itself, which the window would pass on.
    private nint _win32Procedure;

    private nint Win32Window => _window.Native?.Win32?.Hwnd ?? 0;

    private nint GetWindowProcedure() => nint.Size == 8 ? GetWindowLongPtrW(Win32Window, -4) : GetWindowLongW(Win32Window, -4);

    private void LeaveWin32Window()
    {
        if (!OperatingSystem.IsWindows() || _context is null)
            return;

        CancelWin32Composition();
        // Something that took the messages later would lose them with TextCore.
        if (_win32Procedure == GetWindowProcedure())
            DropContext();
    }

    // The system goes on composing when only the focus inside the window moves, and would type into the next text.
    private void CancelWin32Composition()
    {
        if (!OperatingSystem.IsWindows())
            return;

        nint window = Win32Window;
        nint inputContext = ImmGetContext(window);
        if (inputContext != 0)
        {
            const int CompositionString = 0x15, Cancel = 4;
            _ = ImmNotifyIME(inputContext, CompositionString, Cancel, 0);
            _ = ImmReleaseContext(window, inputContext);
        }
    }

    [DllImport("user32.dll")]
    private static extern nint GetWindowLongPtrW(nint window, int index);

    [DllImport("user32.dll")]
    private static extern int GetWindowLongW(nint window, int index);

    [DllImport("imm32.dll")]
    private static extern nint ImmGetContext(nint window);

    [DllImport("imm32.dll")]
    private static extern int ImmReleaseContext(nint window, nint inputContext);

    [DllImport("imm32.dll")]
    private static extern int ImmNotifyIME(nint inputContext, int action, int index, int value);

    private void Listen(CoreTextEditContext context, bool listen)
    {
        if (listen)
        {
            context.TextRequested += OnTextRequested;
            context.SelectionRequested += OnSelectionRequested;
            context.CompositionStarted += OnCompositionStarted;
            context.CompositionCompleted += OnCompositionCompleted;
            context.TextUpdating += OnTextUpdating;
            context.LayoutRequested += OnLayoutRequested;
            context.FocusRemoved += OnFocusRemoved;
        }
        else
        {
            context.TextRequested -= OnTextRequested;
            context.SelectionRequested -= OnSelectionRequested;
            context.CompositionStarted -= OnCompositionStarted;
            context.CompositionCompleted -= OnCompositionCompleted;
            context.TextUpdating -= OnTextUpdating;
            context.LayoutRequested -= OnLayoutRequested;
            context.FocusRemoved -= OnFocusRemoved;
        }
    }

    private void OnTextRequested(CoreTextEditContext sender, CoreTextTextRequestedEventArgs e) => e.Request.Text = _text;

    private void OnSelectionRequested(CoreTextEditContext sender, CoreTextSelectionRequestedEventArgs e)
    {
        e.Request.StartCaretPosition = _caret;
        e.Request.EndCaretPosition = _caret;
    }

    private void OnCompositionStarted(CoreTextEditContext sender, CoreTextCompositionStartedEventArgs e)
    {
        if (IsForAnotherWindow)
            return;
        _isComposing = true;
        _compositionAnchor = _sent;
        NotifyCaret();
    }

    private void OnCompositionCompleted(CoreTextEditContext sender, CoreTextCompositionCompletedEventArgs e) =>
        EndComposition(commit: true);

    private void OnTextUpdating(CoreTextEditContext sender, CoreTextTextUpdatingEventArgs e) => UpdateText(
        e.Range.StartCaretPosition, e.Range.EndCaretPosition, e.NewText, e.NewSelection.EndCaretPosition);

    private void OnFocusRemoved(CoreTextEditContext sender, object e) => EndComposition(commit: false);

    internal void UpdateText(int start, int end, string newText, int caret)
    {
        if (IsForAnotherWindow)
        {
            ResetText();
            return;
        }

        start = Math.Clamp(start, 0, _text.Length);
        end = Math.Clamp(end, start, _text.Length);
        _text = string.Concat(_text.AsSpan(0, start), newText, _text.AsSpan(end));
        _caret = Math.Clamp(caret, 0, _text.Length);
        if (_isComposing)
        {
            _client.SetComposition(_text, _caret);
            return;
        }

        // Text without a composition, such as a key the input method lets through: it is final at once.
        string text = _text;
        ResetText();
        if (text.Length > 0)
            _client.Commit(text);
    }

    // The bridge keeps only what is being composed. Once that is handed over, the input method must count from an
    // empty text again: an adapter left at the end of the old text would place the next composition past it.
    private void ResetText()
    {
        _text = string.Empty;
        _caret = 0;
        _context?.NotifySelectionChanged(new CoreTextRange { StartCaretPosition = 0, EndCaretPosition = 0 });
    }

    private void EndComposition(bool commit)
    {
        string text = _text;
        bool wasComposing = _isComposing;
        ResetText();
        _isComposing = false;
        _compositionAnchor = null;
        if (wasComposing)
        {
            // The final text replaces what was composed, so that goes first.
            _client.SetComposition(string.Empty, -1);
        }

        if (commit && text.Length > 0)
            _client.Commit(text);
    }

    private void OnLayoutRequested(CoreTextEditContext sender, CoreTextLayoutRequestedEventArgs e)
    {
        // Screen coordinates of the caret where the composition began: the window knows no layout of the composed text.
        if (Anchor is not { } caret)
            return;

        var bounds = e.Request.LayoutBounds;
        var origin = _window.Position;
        bounds.TextBounds = new CoreTextRect
        {
            X = origin.X + caret.X, Y = origin.Y + caret.Y, Width = caret.Width, Height = caret.Height,
        };
    }

    public void Dispose()
    {
        EndLoan();
        _sent = null;
        DropContext();
    }

    private void DropContext()
    {
        if (!ReferenceEquals(_context, _keyContext))
            _context?.Dispose();
        _context = null;
        _text = string.Empty;
        _caret = 0;
    }
}
