// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using Silk.NET.Windowing;

namespace LibreWinForms.ProGPU;

/// <summary>
/// Gives the input method of the desktop (<see cref="DesktopTextInput"/>, shared with Windows Presentation Foundation)
/// the <see cref="ILibreTextInputEvents"/> of a Windows Forms window.
/// </summary>
/// <remarks>
/// <para>
/// Caret positions are passed on in GLFW window coordinates, which are what every TextCore adapter takes: points on
/// macOS, surface units on Wayland and pixels on X11, so the scale passed to TextCore is 1.
/// </para>
/// </remarks>
internal sealed class TextCoreTextInput : IDesktopTextInputClient, IDisposable
{
    private readonly ILibreTextInputEvents _events;
    private readonly Action<string> _commit;
    private readonly Func<double> _managedPerNative;
    private DesktopTextInput? _input;

    private TextCoreTextInput(ILibreTextInputEvents events, Action<string> commit, Func<double> managedPerNative)
    {
        _events = events;
        _commit = commit;
        _managedPerNative = managedPerNative;
    }

    /// <summary>True on X11, where the window passes each key to the input method before it handles the key.</summary>
    internal bool ForwardsKeys => _input is { ForwardsKeys: true };

    /// <summary>The input method for a window, or null where TextCore has none for this desktop.</summary>
    /// <param name="managedPerNative">Managed units per native window unit (2 for device pixels on a Retina Mac).</param>
    internal static TextCoreTextInput? TryCreate(IWindow window, ILibreWindowEvents events, Action<string> commit,
        Func<double> managedPerNative)
    {
        if (events is not ILibreTextInputEvents textEvents)
            return null;
        var client = new TextCoreTextInput(textEvents, commit, managedPerNative);
        client._input = DesktopTextInput.TryCreate(window, client);
        return client._input is null ? null : client;
    }

    /// <inheritdoc cref="DesktopTextInput.Attach"/>
    internal void Attach() => _input?.Attach();

    /// <inheritdoc cref="DesktopTextInput.ProcessKey"/>
    internal bool ProcessKey(LibreKey key, bool shift, bool control)
        => _input is { } input && input.ProcessKey(GetVirtualKey(key), shift, control);

    /// <inheritdoc cref="DesktopTextInput.Update"/>
    internal void Update() => _input?.Update();

    double IDesktopTextInputClient.CaretScale => 1;

    bool IDesktopTextInputClient.TryGetCaret(out DesktopTextCaret caret)
    {
        // A password is typed key by key, never composed; read-only or non-text controls take nothing.
        if (!_events.TryGetTextInput(out LibreTextInput input) || input.IsPassword)
        {
            caret = default;
            return false;
        }

        double scale = _managedPerNative();
        if (!double.IsFinite(scale) || scale <= 0)
            scale = 1;
        caret = new DesktopTextCaret(input.Target, input.CaretX / scale, input.CaretY / scale,
            input.CaretWidth / scale, input.CaretHeight / scale);
        return true;
    }

    void IDesktopTextInputClient.SetComposition(string text, int caret) => _events.SetComposition(text, caret);

    void IDesktopTextInputClient.Commit(string text) => _commit(text);

    /// <summary>The Windows virtual key of a key, which is what TextCore takes.</summary>
    internal static int? GetVirtualKey(LibreKey key) => key switch
    {
        >= LibreKey.A and <= LibreKey.Z => 'A' + (key - LibreKey.A),
        >= LibreKey.D0 and <= LibreKey.D9 => '0' + (key - LibreKey.D0),
        LibreKey.Backspace => 0x08,
        LibreKey.Tab => 0x09,
        LibreKey.Enter or LibreKey.NumPadEnter => 0x0D,
        LibreKey.Escape => 0x1B,
        LibreKey.Space => 0x20,
        LibreKey.PageUp => 0x21,
        LibreKey.PageDown => 0x22,
        LibreKey.End => 0x23,
        LibreKey.Home => 0x24,
        LibreKey.Left => 0x25,
        LibreKey.Up => 0x26,
        LibreKey.Right => 0x27,
        LibreKey.Down => 0x28,
        LibreKey.Delete => 0x2E,
        LibreKey.Semicolon => 186,
        LibreKey.Equal => 187,
        LibreKey.Comma => 188,
        LibreKey.Minus => 189,
        LibreKey.Period => 190,
        LibreKey.Slash => 191,
        LibreKey.GraveAccent => 192,
        LibreKey.LeftBracket => 219,
        LibreKey.Backslash => 220,
        LibreKey.RightBracket => 221,
        LibreKey.Apostrophe => 222,
        _ => null,
    };

    public void Dispose()
    {
        _input?.Dispose();
        _input = null;
    }
}
