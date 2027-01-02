// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Platform;

/// <summary>Runs WinForms work and nested loops on the owning UI thread.</summary>
public interface ILibreDispatcher
{
    int ManagedThreadId { get; }

    bool CheckAccess();

    void Post(Action callback);

    void Send(Action callback);

    void PumpOnce();

    void Run(CancellationToken cancellationToken);

    void RunNested(Func<bool> continueCondition, CancellationToken cancellationToken);

    void RequestExit();
}

/// <summary>
/// A dispatcher whose desktop can ask the whole application to quit (macOS: the Dock's Quit, log out,
/// restart and shut down).
/// </summary>
public interface ILibreExitRequestSource
{
    /// <summary>Runs on the dispatcher thread during <see cref="ILibreDispatcher.Run"/>; returns false when a window refused.</summary>
    Func<bool>? ExitRequested { get; set; }
}

/// <summary>A dispatcher whose desktop asks before it ends the session (Linux).</summary>
public interface ILibreSessionEndSource
{
    /// <summary>Runs on the dispatcher thread: with false to ask whether the session may end, which closes nothing, and with
    /// true when it ends. Returns false when a window refused.</summary>
    Func<bool, bool>? SessionEndRequested { get; set; }
}

/// <summary>
/// Resolves the dispatcher scope owned by the calling UI thread. Backends that support only one UI
/// thread can reject additional scopes explicitly; capable backends return an independent loop.
/// </summary>
public interface ILibreThreadDispatcherProvider
{
    ILibreDispatcher GetForCurrentThread();

    void Release(ILibreDispatcher dispatcher);
}

/// <summary>
/// A dispatcher provider whose loop can be driven by the loop of another framework (WPF) on the same thread. Every member is
/// for the calling thread.
/// </summary>
public interface ILibreHostedDispatcherProvider
{
    /// <summary>
    /// Sets what is called, on any thread, when the dispatcher of the calling thread gets something to do while its own loop
    /// does not wait for it; null ends that. It must only arrange for a turn.
    /// </summary>
    /// <param name="turnNeeded">Arranges for a turn.</param>
    /// <param name="runLoop">
    /// Runs the host's loop, on the calling thread, in place of a loop of the dispatcher (a modal dialog, say), so the host's
    /// windows keep working. It asks the condition after each turn it gives, returns true once that is false or its own loop
    /// shuts down, and false without having run when it cannot run a loop now.
    /// </param>
    void SetHost(Action? turnNeeded, Func<Func<bool>, bool>? runLoop = null);

    /// <summary>
    /// Whether the host has to give the dispatcher a turn now. False while the dispatcher's own loop turns; then the host asks
    /// again after <see cref="HostWaitTime"/>, as code called from that loop can run a loop of the host.
    /// </summary>
    bool NeedsHostTurn();

    /// <summary>
    /// The milliseconds after which the host has to ask again if nothing is announced before;
    /// <see cref="Timeout.Infinite"/> when nothing is due.
    /// </summary>
    int HostWaitTime { get; }
}

internal sealed class SingleLibreThreadDispatcherProvider(ILibreDispatcher dispatcher)
    : ILibreThreadDispatcherProvider
{
    public ILibreDispatcher GetForCurrentThread()
    {
        if (!dispatcher.CheckAccess())
        {
            throw new PlatformNotSupportedException(
                "The registered dispatcher does not provide an independent scope for this UI thread.");
        }

        return dispatcher;
    }

    public void Release(ILibreDispatcher releasedDispatcher)
    {
        if (!ReferenceEquals(dispatcher, releasedDispatcher))
        {
            throw new ArgumentException("The dispatcher was not created by this provider.", nameof(releasedDispatcher));
        }
    }
}

/// <summary>Creates timers whose callbacks are delivered by the platform dispatcher.</summary>
public interface ILibreTimerService
{
    IDisposable Start(TimeSpan interval, bool repeating, Action callback);
}
