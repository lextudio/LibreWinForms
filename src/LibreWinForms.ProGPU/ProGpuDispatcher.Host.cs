// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using LibreWinForms.Platform;

namespace LibreWinForms.ProGPU;

// What a loop of another framework on the same thread (WPF) needs to know to give this dispatcher its turns.
public sealed partial class ProGpuDispatcher
{
    // The events of a window are polled for while the host's loop runs: about one drawn frame.
    private const int HostPollInterval = 16;

    // The shortest time of a timer, as USER_TIMER_MINIMUM.
    private const int ShortestHostWait = 10;

    // By thread and not by dispatcher: the end of the application's loop releases the dispatcher, and the next use of Windows
    // Forms on the thread makes another one. Only the provider's own is used.
    private readonly ConcurrentDictionary<int, Action> _hosts = new();

    private readonly ConcurrentDictionary<int, Func<Func<bool>, bool>> _hostLoops = new();

    // Whether the loop of this dispatcher is in its wait, which every wake-up ends.
    private volatile bool _isWaiting;

    // The next four are used by the thread of the dispatcher only.
    private int _loopDepth;
    private long _loopTurn;
    private long _loopTurnSeenByHost;
    private bool _isLoopStanding;
    private int _hostLoopDepth;

    void ILibreHostedDispatcherProvider.SetHost(Action? turnNeeded, Func<Func<bool>, bool>? runLoop)
    {
        int threadId = Environment.CurrentManagedThreadId;
        if (turnNeeded is null)
        {
            _provider._hosts.TryRemove(threadId, out _);
        }
        else
        {
            _provider._hosts[threadId] = turnNeeded;
        }

        if (turnNeeded is null || runLoop is null)
        {
            _provider._hostLoops.TryRemove(threadId, out _);
        }
        else
        {
            _provider._hostLoops[threadId] = runLoop;
        }
    }

    // A loop of this dispatcher would leave the host's windows without turns, so the host runs it where it can. The host's
    // turns then do what this loop's would, and no loop of this dispatcher stands in between.
    private bool RunByHost(Func<bool> continueCondition, CancellationToken cancellationToken)
    {
        if (!_provider._hostLoops.TryGetValue(_threadId, out Func<Func<bool>, bool>? runLoop))
        {
            return false;
        }

        ExceptionDispatchInfo? failure = null;
        bool Continue()
        {
            if (failure is not null || cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            try
            {
                return continueCondition();
            }
            catch (Exception error)
            {
                // Thrown by RunNested, as by its own loop, and not inside the host's.
                failure = ExceptionDispatchInfo.Capture(error);
                return false;
            }
        }

        int ownLoops = _loopDepth;
        _loopDepth = 0;
        _hostLoopDepth++;
        try
        {
            if (!runLoop(Continue))
            {
                return false;
            }
        }
        finally
        {
            _loopDepth = ownLoops;
            _hostLoopDepth--;
            AnnounceToHost();
        }

        failure?.Throw();
        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    bool ILibreHostedDispatcherProvider.NeedsHostTurn()
        => ((ProGpuDispatcher)GetForCurrentThread()).NeedsHostTurn();

    int ILibreHostedDispatcherProvider.HostWaitTime
        => ((ProGpuDispatcher)GetForCurrentThread()).GetHostWaitTime();

    private void AnnounceToHost()
    {
        if (!_isWaiting && _provider._hosts.TryGetValue(_threadId, out Action? turnNeeded))
        {
            turnNeeded();
        }
    }

    private bool NeedsHostTurn()
    {
        // The same turn as the last time: code called from it runs a loop of the host, and this one stands still.
        bool isTurning = _loopDepth > 0 && _loopTurn != _loopTurnSeenByHost;
        _loopTurnSeenByHost = _loopTurn;
        _isLoopStanding = _loopDepth > 0 && !isTurning;
        return !isTurning;
    }

    private int GetHostWaitTime()
    {
        bool takesEvents = _nativeRetirements.HasPending;
        int next = _work.IsEmpty ? int.MaxValue : 0;
        lock (_participantsLock)
        {
            foreach (IProGpuLoopParticipant participant in _participants)
            {
                takesEvents |= participant.TakesNativeEvents;
                next = Math.Min(next, participant.WaitTime);
            }
        }

        if (_loopDepth > 0)
        {
            // Its own loop does all this. Once it stands still, its windows and timers are the host's.
            return next == 0 || _isLoopStanding ? HostPollInterval : LongestWait;
        }

        if (takesEvents)
        {
            next = Math.Min(next, HostPollInterval);
        }

        if (_hostLoopDepth > 0)
        {
            // What a loop waits for can happen without a wake-up.
            next = Math.Min(next, LongestWait);
        }

        return next == int.MaxValue ? Timeout.Infinite : Math.Max(next, ShortestHostWait);
    }
}
