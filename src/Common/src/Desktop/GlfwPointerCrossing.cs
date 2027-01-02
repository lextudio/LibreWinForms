// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using Silk.NET.GLFW;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;
/// <summary>Silk.NET does not pass on that the pointer entered or left a GLFW window.</summary>
internal sealed unsafe class GlfwPointerCrossing : IDisposable
{
    private readonly Func<GlfwCallbacks.CursorEnterCallback?, GlfwCallbacks.CursorEnterCallback?> _setCallback;
    private readonly Action<bool> _crossed;
    private readonly GlfwCallbacks.CursorEnterCallback _callback;
    private readonly GlfwCallbacks.CursorEnterCallback? _previous;
    private bool _attached = true;

    internal GlfwPointerCrossing(nint window, Action<bool> crossed)
        : this(callback => GlfwProvider.GLFW.Value.SetCursorEnterCallback((WindowHandle*)window, callback!), crossed)
    {
    }

    internal GlfwPointerCrossing(Func<GlfwCallbacks.CursorEnterCallback?, GlfwCallbacks.CursorEnterCallback?> setCallback,
        Action<bool> crossed)
    {
        _setCallback = setCallback;
        _crossed = crossed;
        _callback = OnCrossed;
        _previous = setCallback(_callback);
    }

    private void OnCrossed(WindowHandle* window, bool entered)
    {
        _previous?.Invoke(window, entered);
        if (_attached) _crossed(entered);
    }

    /// <summary>For a native window that is gone already.</summary>
    internal void Abandon() => _attached = false;

    public void Dispose()
    {
        if (!_attached) return;
        Abandon();
        GlfwCallbacks.CursorEnterCallback? displaced = _setCallback(_previous);
        if (displaced != _callback) _setCallback(displaced);
    }
}
