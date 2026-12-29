// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using Silk.NET.GLFW;
using Silk.NET.Input;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>
/// Reports a held key again each time the system repeats it, as Windows sends WM_KEYDOWN. Silk.NET passes on only the first
/// press of a GLFW window; without the repeats a held arrow, Backspace or Delete does one step.
/// </summary>
internal sealed unsafe class GlfwKeyRepeat : IDisposable
{
    private readonly Func<GlfwCallbacks.KeyCallback?, GlfwCallbacks.KeyCallback?> _setCallback;
    private readonly nint _window;
    private readonly GlfwCallbacks.KeyCallback _callback;
    private readonly GlfwCallbacks.KeyCallback? _previous;
    private Action? _repeat;
    private int _scanCode;
    private bool _attached = true;

    internal GlfwKeyRepeat(nint window)
        : this(window, callback => GlfwProvider.GLFW.Value.SetKeyCallback((WindowHandle*)window, callback!))
    {
    }

    internal GlfwKeyRepeat(nint window, Func<GlfwCallbacks.KeyCallback?, GlfwCallbacks.KeyCallback?> setCallback)
    {
        _window = window;
        _setCallback = setCallback;
        _callback = OnKey;
        _previous = setCallback(_callback);
    }

    /// <summary>Called for each first press, with the handler that gets its repeats too.</summary>
    internal void Pressed(IKeyboard keyboard, Key key, int scanCode, Action<IKeyboard, Key, int> handler)
    {
        _scanCode = scanCode;
        _repeat = () => handler(keyboard, key, scanCode);
    }

    private void OnKey(WindowHandle* window, Keys key, int scanCode, InputAction action, KeyModifiers modifiers)
    {
        _previous?.Invoke(window, key, scanCode, action, modifiers);
        if (!_attached || (nint)window != _window || scanCode != _scanCode)
            return;
        if (action == InputAction.Release)
            _repeat = null;
        else if (action == InputAction.Repeat)
            _repeat?.Invoke();
    }

    /// <summary>For a native window that is gone already.</summary>
    internal void Abandon()
    {
        _attached = false;
        _repeat = null;
    }

    public void Dispose()
    {
        if (!_attached)
            return;
        Abandon();
        GlfwCallbacks.KeyCallback? displaced = _setCallback(_previous);
        if (displaced != _callback)
            _setCallback(displaced);
    }
}
