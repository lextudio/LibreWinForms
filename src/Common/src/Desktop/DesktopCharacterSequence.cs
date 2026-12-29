// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Text;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <param name="Text">One character, which can be two UTF-16 units.</param>
/// <param name="IsAccessKey">Alt was held: it is no text but the letter of a menu or a button, as from WM_SYSCHAR on Windows.</param>
/// <param name="Modifiers">What was held; AltGr and Option can be among it for text as well.</param>
internal readonly record struct DesktopCharacter(string Text, bool IsAccessKey, DesktopModifiers Modifiers, long Timestamp);

internal interface IDesktopCharacterTarget
{
    bool IsAlive { get; }
    void Input(in DesktopCharacter character);
}

/// <summary>
/// Pairs GLFW modified/plain character callbacks without inventing keyboard-layout text. Windows Presentation Foundation and
/// Windows Forms share it: whether a character is text or an access key is decided here only.
/// </summary>
internal sealed class DesktopCharacterSequence
{
    [ThreadStatic]
    private static DesktopCharacterSequence? s_current;

    private Pending? _pending;
    private readonly Queue<(Pending Character, bool IsAccessKey)> _ready = new();

    internal static DesktopCharacterSequence Current => s_current ??= new();

    internal void Modified(IDesktopCharacterTarget target, uint scalar, DesktopModifiers modifiers, long timestamp)
    {
        ValidateScalar(scalar);
        // GLFW calls Modified immediately before Plain, when Plain applies.
        // Never invoke application code between them: a nested event pump must
        // not consume the outer character before its plain callback arrives.
        QueueSystem(_pending);
        _pending = new(target, scalar, modifiers, timestamp);
    }

    internal void Plain(IDesktopCharacterTarget target, uint scalar)
    {
        ValidateScalar(scalar);
        Pending? pending = _pending;
        if (pending is null || !ReferenceEquals(pending.Target, target) || pending.Scalar != scalar)
            throw new InvalidOperationException("The native plain character has no matching modified-character callback.");
        _pending = null;
        _ready.Enqueue((pending, false));
        Drain();
    }

    internal void Flush()
    {
        Pending? pending = _pending;
        _pending = null;
        QueueSystem(pending);
        Drain();
    }

    internal void Cancel(IDesktopCharacterTarget target)
    {
        if (ReferenceEquals(_pending?.Target, target))
            _pending = null;
        // Queued characters also belong to this exact native owner lifetime.
        int remaining = _ready.Count;
        while (remaining-- > 0)
        {
            var ready = _ready.Dequeue();
            if (!ReferenceEquals(ready.Character.Target, target))
                _ready.Enqueue(ready);
        }
    }

    private void QueueSystem(Pending? pending)
    {
        if (pending is not null && (pending.Modifiers & DesktopModifiers.Alt) != 0
            && (pending.Modifiers & (DesktopModifiers.Control | DesktopModifiers.Super)) == 0)
            _ready.Enqueue((pending, true));
    }

    private void Drain()
    {
        // Remove before callbacks. A nested pump may drain subsequent ready
        // characters before its later input without duplicating this event.
        while (_ready.TryDequeue(out var ready))
            Emit(ready.Character, ready.IsAccessKey);
    }

    private static void Emit(Pending pending, bool isAccessKey)
    {
        if (pending.Target.IsAlive)
            pending.Target.Input(new DesktopCharacter(char.ConvertFromUtf32((int)pending.Scalar), isAccessKey,
                pending.Modifiers, pending.Timestamp));
    }

    private static void ValidateScalar(uint scalar)
    {
        if (!Rune.IsValid(scalar))
            throw new ArgumentOutOfRangeException(nameof(scalar));
    }

    private sealed record Pending(IDesktopCharacterTarget Target, uint Scalar, DesktopModifiers Modifiers, long Timestamp);
}
