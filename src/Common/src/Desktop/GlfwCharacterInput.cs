// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using Silk.NET.GLFW;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

internal interface IGlfwCharacterCallbacks
{
    GlfwCallbacks.CharCallback? SetPlain(GlfwCallbacks.CharCallback? callback);
    GlfwCallbacks.CharModsCallback? SetModified(GlfwCallbacks.CharModsCallback? callback);
}

internal sealed unsafe class GlfwCharacterCallbacks(nint window) : IGlfwCharacterCallbacks
{
    public GlfwCallbacks.CharCallback? SetPlain(GlfwCallbacks.CharCallback? callback)
        => GlfwProvider.GLFW.Value.SetCharCallback((WindowHandle*)window, callback!);
    public GlfwCallbacks.CharModsCallback? SetModified(GlfwCallbacks.CharModsCallback? callback)
        => GlfwProvider.GLFW.Value.SetCharModsCallback((WindowHandle*)window, callback!);
}

/// <summary>Owns the character slots of one live, serialized GLFW window.</summary>
internal sealed unsafe class GlfwCharacterInput : IDisposable
{
    private readonly IGlfwCharacterCallbacks _callbacks;
    private readonly nint _window;
    private readonly DesktopCharacterSequence _sequence;
    private readonly IDesktopCharacterTarget _target;
    private readonly Func<long> _timestamp;
    private readonly GlfwCallbacks.CharCallback _plain;
    private readonly GlfwCallbacks.CharModsCallback _modified;
    private readonly GlfwCallbacks.CharCallback? _previousPlain;
    private bool _attached;

    internal GlfwCharacterInput(IGlfwCharacterCallbacks callbacks, nint window,
        DesktopCharacterSequence sequence, IDesktopCharacterTarget target, Func<long> timestamp)
    {
        if (window == 0)
            throw new ArgumentException("A live GLFW window is required.", nameof(window));
        _callbacks = callbacks;
        _window = window;
        _sequence = sequence;
        _target = target;
        _timestamp = timestamp;
        _plain = OnPlain;
        _modified = OnModified;
        GlfwCallbacks.CharModsCallback? previousModified = callbacks.SetModified(_modified);
        if (previousModified is not null)
        {
            callbacks.SetModified(previousModified);
            throw new InvalidOperationException("The native modified-character slot is already owned.");
        }

        try
        {
            _previousPlain = callbacks.SetPlain(_plain);
            _attached = true;
        }
        catch (Exception failure)
        {
            try { callbacks.SetModified(null); }
            catch (Exception cleanupFailure) { failure.Data[nameof(GlfwCharacterInput)] = cleanupFailure; }
            throw;
        }
    }

    private void OnModified(WindowHandle* window, uint scalar, KeyModifiers modifiers)
    {
        if (_attached && (nint)window == _window && _target.IsAlive)
            _sequence.Modified(_target, scalar, ConvertModifiers(modifiers), _timestamp());
    }

    private void OnPlain(WindowHandle* window, uint scalar)
    {
        if (!_attached || (nint)window != _window || !_target.IsAlive)
            return;
        _sequence.Plain(_target, scalar);
        // Keep Silk's ordinary character subscribers without using its lossy
        // uint-to-char conversion as the source of our own text input.
        if (_attached && _target.IsAlive)
            _previousPlain?.Invoke(window, scalar);
    }

    internal static DesktopModifiers ConvertModifiers(KeyModifiers modifiers)
    {
        DesktopModifiers result = DesktopModifiers.None;
        if ((modifiers & KeyModifiers.Shift) != 0) result |= DesktopModifiers.Shift;
        if ((modifiers & KeyModifiers.Control) != 0) result |= DesktopModifiers.Control;
        if ((modifiers & KeyModifiers.Alt) != 0) result |= DesktopModifiers.Alt;
        if ((modifiers & KeyModifiers.Super) != 0) result |= DesktopModifiers.Super;
        return result;
    }

    /// <summary>For a native window that is gone already: its character slots went with it.</summary>
    internal void Abandon()
    {
        _attached = false;
        _sequence.Cancel(_target);
    }

    public void Dispose()
    {
        if (!_attached)
            return;
        _attached = false;
        _sequence.Cancel(_target);
        Exception? failure = null;
        try
        {
            GlfwCallbacks.CharCallback? displaced = _callbacks.SetPlain(_previousPlain);
            if (displaced != _plain)
                _callbacks.SetPlain(displaced);
        }
        catch (Exception error) { failure = error; }
        try
        {
            GlfwCallbacks.CharModsCallback? displaced = _callbacks.SetModified(null);
            if (displaced != _modified)
                _callbacks.SetModified(displaced);
        }
        catch (Exception error) { failure ??= error; }
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
