// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

// The wait of the run loop between two turns. Application.DoEvents takes a turn without it.
public sealed partial class ProGpuDispatcher
{
    private const int ShortWait = 1;

    // While no window takes the platform's events.
    private const int WindowlessWait = 10;

    // An upper bound for what ends without a wake-up.
    private const int LongestWait = 250;

    // One more turn follows each turn that something caused: a window can queue input or work for another one that has had
    // its part of the turn already.
    private bool _isSettled;

    /// <summary>
    /// Waits until an event arrives for this thread, work is posted, or the next timer is due. Where the platform's events
    /// do not end the wait, they are polled for.
    /// </summary>
    private void WaitForNextTurn()
    {
        if (!_work.IsEmpty)
        {
            _isSettled = false;
            return;
        }

        int timeout = _isSettled && !_nativeRetirements.HasPending ? LongestWait : ShortWait;
        bool hasParticipant = false;
        bool takesEvents = false;
        lock (_participantsLock)
        {
            foreach (IProGpuLoopParticipant participant in _participants)
            {
                hasParticipant = true;
                takesEvents |= participant.TakesNativeEvents;
                // At least the short wait, as a window that cannot draw now asks again and again.
                timeout = Math.Min(timeout, Math.Max(ShortWait, participant.WaitTime));
            }
        }

        bool wasShort = timeout <= ShortWait;
        bool isWoken;
        _isWaiting = true;
        // On macOS a wake-up from another thread would need an event of its own, which this loop does not post yet.
        if (takesEvents && OperatingSystem.IsWindows())
        {
            isWoken = _wake.WaitForEvents(TimeSpan.FromMilliseconds(timeout));
        }
        else
        {
            isWoken = _wake.Wait(TimeSpan.FromMilliseconds(Math.Min(timeout, hasParticipant ? ShortWait : WindowlessWait)));
        }

        _isWaiting = false;
        // Before the turn, so a wake-up during it ends the next wait.
        _wake.Reset();
        _isSettled = !isWoken && wasShort;
    }
}
