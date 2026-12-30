// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LeXtudio.UI.Hosting;

namespace LibreWinForms.ProGPU;

/// <summary>A step of a drag that the system carries over a window, whichever way the system tells of it.</summary>
internal sealed class SystemDrop(DropStep step, ClipboardData data, DropEffects allowed)
{
    internal DropStep Step { get; } = step;

    internal ClipboardData Data { get; } = data;

    internal DropEffects Allowed { get; } = allowed;

    /// <summary>The answer of the window.</summary>
    internal DropEffects Effect { get; set; }
}
