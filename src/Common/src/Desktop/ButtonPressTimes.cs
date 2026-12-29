// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System.Collections.Generic;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>The times of presses that were read from the display server and not raised yet, in their order.</summary>
internal sealed class ButtonPressTimes
{
    // More never wait for one window; presses of windows without an input context would stay forever.
    private const int Capacity = 32;
    private readonly List<(nuint Window, uint Button, int Time)> _presses = new();

    internal void Add(nuint window, uint button, int time)
    {
        lock (_presses)
        {
            if (_presses.Count == Capacity)
            {
                _presses.RemoveAt(0);
            }

            _presses.Add((window, button, time));
        }
    }

    internal int? Take(nuint window, uint button)
    {
        lock (_presses)
        {
            int index = _presses.FindIndex(press => press.Window == window && press.Button == button);
            if (index < 0)
            {
                return null;
            }

            int time = _presses[index].Time;
            _presses.RemoveAt(index);
            return time;
        }
    }
}
