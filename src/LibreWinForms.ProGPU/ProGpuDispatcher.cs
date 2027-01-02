// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using LibreWinForms.Platform;
using ProGPU.Backend;
using Silk.NET.Windowing;

namespace LibreWinForms.ProGPU;

internal interface IProGpuLoopParticipant
{
    void Pump();

    /// <summary>How many milliseconds the participant can do without a turn if nothing wakes the loop.</summary>
    int WaitTime => int.MaxValue;

    /// <summary>Whether its turn takes the platform's events of the thread.</summary>
    bool TakesNativeEvents => false;
}

public sealed partial class ProGpuDispatcher : ILibreDispatcher, ILibreThreadDispatcherProvider, ILibreExitRequestSource, ILibreSessionEndSource, ILibreHostedDispatcherProvider, IDisposable
{
    private readonly int _threadId = Environment.CurrentManagedThreadId;
    private readonly ProGpuDispatcher _provider;
    private readonly ConcurrentDictionary<int, ProGpuDispatcher> _threadDispatchers;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly NativeLoopSignal _wake = new();
    private readonly Lock _participantsLock = new();
    private readonly List<IProGpuLoopParticipant> _participants = [];
    private readonly NativeWindowRetirementQueue _nativeRetirements;
    private volatile bool _exitRequested;
    private bool _running;
    private bool _quitHandlerAttached;
    private bool _disposed;

    public ProGpuDispatcher() : this(new NativeWindowRetirementQueue())
    {
    }

    internal ProGpuDispatcher(NativeWindowRetirementQueue nativeRetirements)
    {
        _nativeRetirements = nativeRetirements ?? throw new ArgumentNullException(nameof(nativeRetirements));
        _provider = this;
        _threadDispatchers = new ConcurrentDictionary<int, ProGpuDispatcher>();
        _threadDispatchers.TryAdd(_threadId, this);
    }

    private ProGpuDispatcher(ProGpuDispatcher provider)
    {
        _nativeRetirements = new NativeWindowRetirementQueue();
        _provider = provider;
        _threadDispatchers = provider._threadDispatchers;
    }

    public int ManagedThreadId => _threadId;

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _threadId;

    public ILibreDispatcher GetForCurrentThread()
    {
        ObjectDisposedException.ThrowIf(_provider._disposed, _provider);
        int threadId = Environment.CurrentManagedThreadId;
        return _threadDispatchers.GetOrAdd(
            threadId,
            static (_, provider) => new ProGpuDispatcher(provider),
            _provider);
    }

    public void Release(ILibreDispatcher dispatcher)
    {
        if (dispatcher is not ProGpuDispatcher released
            || !ReferenceEquals(_provider, released._provider))
        {
            throw new ArgumentException("The dispatcher was not created by this provider.", nameof(dispatcher));
        }

        if (ReferenceEquals(released, _provider))
        {
            return;
        }

        // A failed release must leave the dispatcher registered and wakeable.
        released.EnsureNativeRetirementsComplete();
        if (!_threadDispatchers.TryGetValue(released.ManagedThreadId, out ProGpuDispatcher? registered)
            || !ReferenceEquals(registered, released)
            || !_threadDispatchers.TryRemove(released.ManagedThreadId, out registered)
            || !ReferenceEquals(registered, released))
        {
            throw new ArgumentException("The dispatcher is no longer registered with this provider.", nameof(dispatcher));
        }

        released.DisposeScope();
    }

    public void Post(Action callback)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        _work.Enqueue(callback);
        Wake();
    }

    public void Send(Action callback)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(callback);
        if (CheckAccess())
        {
            callback();
            return;
        }

        ExceptionDispatchInfo? error = null;
        using ManualResetEventSlim completed = new();
        Post(() =>
        {
            try
            {
                callback();
            }
            catch (Exception exception)
            {
                error = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                completed.Set();
            }
        });
        completed.Wait();
        error?.Throw();
    }

    public void Run(CancellationToken cancellationToken)
    {
        VerifyAccess();
        _exitRequested = false;
        bool outermost = !_running;
        _running = true;
        try
        {
            RunNested(() => !_exitRequested, cancellationToken);
        }
        finally
        {
            if (outermost)
            {
                _running = false;
                DetachQuitHandler();
            }
        }
    }

    /// <inheritdoc/>
    public Func<bool>? ExitRequested { get; set; }

    /// <inheritdoc/>
    public Func<bool, bool>? SessionEndRequested { get; set; }

    /// <summary>
    /// Only while this dispatcher runs the application: hosted inside WPF, the quit request is WPF's.
    /// Waits for the first window because creating it is what starts AppKit.
    /// </summary>
    private void AttachQuitHandler(bool hasWindow)
    {
        if (_running && hasWindow && !_quitHandlerAttached && ExitRequested is not null)
        {
            _quitHandlerAttached = NativeApplicationQuit.TrySetHandler(RequestApplicationExit, Post);
            if (SessionEndRequested is not null)
            {
                OpenAvalon.Desktop.DesktopSessionEnd.Handler = AskSessionEnd;
                OpenAvalon.Desktop.DesktopSessionEnd.Ending = () => Post(() => SessionEndRequested?.Invoke(true));
            }

            OpenAvalon.Desktop.DesktopSessionEnd.Start();
        }
    }

    private void DetachQuitHandler()
    {
        if (_quitHandlerAttached)
        {
            _quitHandlerAttached = false;
            NativeApplicationQuit.TrySetHandler(null);
            if (SessionEndRequested is not null)
            {
                OpenAvalon.Desktop.DesktopSessionEnd.Handler = null;
                OpenAvalon.Desktop.DesktopSessionEnd.Ending = null;
            }
        }
    }

    private bool AskSessionEnd(Action<bool?> complete)
    {
        if (_disposed)
        {
            return false;
        }

        Post(() =>
        {
            bool mayEnd = false;
            try
            {
                mayEnd = SessionEndRequested?.Invoke(false) ?? true;
            }
            finally
            {
                complete(mayEnd);
            }
        });
        return true;
    }

    internal bool RequestApplicationExit(Action<bool> complete)
    {
        if (_disposed || ExitRequested is not { } exitRequested)
        {
            return false;
        }

        Post(() =>
        {
            bool accepted = false;
            try
            {
                accepted = exitRequested();
            }
            finally
            {
                complete(accepted);
            }
        });
        return true;
    }

    public void RunNested(Func<bool> continueCondition, CancellationToken cancellationToken)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(continueCondition);
        using CancellationTokenRegistration cancellation = cancellationToken.Register(Wake);
        if (RunByHost(continueCondition, cancellationToken))
        {
            return;
        }

        // A host that cannot run a loop now is asked again later, not in every turn.
        long nextHandOver = _provider._hostLoops.ContainsKey(_threadId) ? Environment.TickCount64 + LongestWait : 0;
        // The condition is asked between the turn that can change it and the wait.
        _loopDepth++;
        try
        {
            for (bool hasTurned = false; continueCondition(); hasTurned = true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (hasTurned)
                {
                    // A host set since the loop began (an ElementHost on a form, say) runs the rest of it.
                    if (Environment.TickCount64 >= nextHandOver && _provider._hostLoops.ContainsKey(_threadId))
                    {
                        if (RunByHost(continueCondition, cancellationToken))
                        {
                            return;
                        }

                        nextHandOver = Environment.TickCount64 + LongestWait;
                    }

                    WaitForNextTurn();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                _loopTurn++;
                PumpOnce();
            }
        }
        finally
        {
            _loopDepth--;
            // What this loop waited for and was not announced, and the timers, are the host's from here on.
            AnnounceToHost();
        }
    }

    public void RequestExit()
    {
        _exitRequested = true;
        Wake();
    }

    public void Dispose()
    {
        if (!ReferenceEquals(this, _provider))
        {
            _provider.Release(this);
            return;
        }

        if (_disposed)
        {
            return;
        }

        foreach (ProGpuDispatcher dispatcher in _threadDispatchers.Values)
            dispatcher.EnsureNativeRetirementsComplete();

        _disposed = true;
        foreach (ProGpuDispatcher dispatcher in _threadDispatchers.Values)
        {
            if (!ReferenceEquals(dispatcher, this))
            {
                dispatcher.DisposeScope();
            }
        }

        _threadDispatchers.Clear();
        _exitRequested = true;
        _wake.Set();
        _wake.Dispose();
    }

    internal void Register(IProGpuLoopParticipant participant)
    {
        VerifyAccess();
        lock (_participantsLock)
        {
            _participants.Add(participant);
        }

        AnnounceToHost();
    }

    internal void Unregister(IProGpuLoopParticipant participant)
    {
        lock (_participantsLock)
        {
            _participants.Remove(participant);
        }
    }

    internal void Wake()
    {
        _wake.Set();
        AnnounceToHost();
    }

    /// <summary>The application has ended, or ends: a nested wait without a window of its own has to end too.</summary>
    internal bool IsExitRequested => _exitRequested;

    internal void RetireNativeWindow(IWindow window, Action? releaseRenderingResources = null,
        Func<bool>? canReleaseRenderingResources = null)
    {
        VerifyAccess();
        _nativeRetirements.Retire(window, releaseRenderingResources, canReleaseRenderingResources);
    }

    internal void DrainNativeWindowRetirements()
    {
        VerifyAccess();
        _nativeRetirements.Drain();
    }

    public void PumpOnce()
    {
        VerifyAccess();
        Exception? pumpFailure = null;
        try
        {
            while (_work.TryDequeue(out Action? callback))
            {
                callback();
            }

            IProGpuLoopParticipant[] participants;
            lock (_participantsLock)
            {
                participants = [.. _participants];
            }

            AttachQuitHandler(participants.Length > 0);
            foreach (IProGpuLoopParticipant participant in participants)
            {
                participant.Pump();
            }
        }
        catch (Exception failure)
        {
            pumpFailure = failure;
            throw;
        }
        finally
        {
            // Native polling and its managed callbacks have unwound. Retirement
            // does not poll again and must also run when a source callback fails.
            try { _nativeRetirements.Drain(); }
            catch (Exception cleanup) when (pumpFailure is not null)
            {
                pumpFailure.Data[nameof(NativeWindowRetirementQueue)] = cleanup;
            }
        }
    }

    private void VerifyAccess()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CheckAccess())
        {
            throw new InvalidOperationException("The ProGPU dispatcher must be used from its owning thread.");
        }
    }

    private void DisposeScope()
    {
        if (_disposed)
        {
            return;
        }

        EnsureNativeRetirementsComplete();
        _disposed = true;
        _exitRequested = true;
        _wake.Set();
        _wake.Dispose();
    }

    private void EnsureNativeRetirementsComplete()
    {
        if (CheckAccess())
            _nativeRetirements.Drain();
        if (_nativeRetirements.HasPending)
            throw new InvalidOperationException("Complete native window retirement on its source thread before releasing the dispatcher.");
    }
}
