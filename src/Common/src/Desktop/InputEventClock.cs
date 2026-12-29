// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>Brings the times of a display server into the range of <see cref="Environment.TickCount"/>.</summary>
/// <remarks>
/// An X server and a Wayland compositor count milliseconds in 32 bits from a start of their own. One distance to this
/// process's clock, taken from the first event, is added to all of them: the time between two events stays exactly what
/// the server says, however late they are read, and events without a time of their own can still be compared with them.
/// </remarks>
internal sealed class InputEventClock
{
    // No event waits that long. The clocks went apart, as when only one of them counts while the machine sleeps.
    private const int Limit = 60_000;
    private int? _offset;

    internal static InputEventClock DisplayServer { get; } = new();

    internal int ToTickCount(uint eventTime, int now)
    {
        unchecked
        {
            int time = (int)eventTime;
            if (_offset is not { } offset || time + offset - now is < -Limit or > Limit)
            {
                offset = now - time;
                _offset = offset;
            }

            return time + offset;
        }
    }
}
