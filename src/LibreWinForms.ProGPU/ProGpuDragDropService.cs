// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using LeXtudio.UI.Hosting;
using LibreWinForms.Platform;

namespace LibreWinForms.ProGPU;

internal enum ProGpuDragInputKind
{
    Pointer,
    Escape,
}

internal readonly record struct ProGpuDragInput(
    ProGpuDragInputKind Kind,
    LibrePoint ScreenPosition,
    int KeyState);

internal interface IProGpuDragInputSink
{
    bool Input(in ProGpuDragInput input);

    ProGpuDragCancellation? PreparePointerCancellation();
}

internal interface IProGpuDragInputSource
{
    ProGpuDragInput BeginDrag(LibreHandle sourceWindow, IProGpuDragInputSink sink);

    void EndDrag(IProGpuDragInputSink sink);

    /// <summary>Whether the pointer has left the window, so that only the system knows what lies under it.</summary>
    bool IsOutside(LibreHandle sourceWindow, LibrePoint screenPosition) => false;

    /// <summary>Hands the drag to the system. What it says at the end may come before this returns.</summary>
    bool TryHandToSystem(LibreHandle sourceWindow, ClipboardCopy copy, DropEffects allowed, Action<DropEffects> completed) => false;

    /// <summary>Told on the window's thread of what the system drags over a window, and where on the screen.</summary>
    Action<LibreHandle, LibrePoint, DropEventArgs>? ExternalDrop { set { } }
}

/// <summary>
/// Runs a drag operation over the live Silk window inventory. Canonical WinForms remains
/// responsible for logical hit testing and event dispatch. When the pointer leaves the window in
/// which the drag began, the system takes it over, and the windows of this program learn of it as
/// of a drag from another one.
/// </summary>
public sealed class ProGpuDragDropService : ILibreDragDropService
{
    private const int MouseButtonMask = 0x0001 | 0x0002 | 0x0010;
    private const int ControlKey = 0x0008;

    private readonly ProGpuDispatcher _dispatcher;
    private readonly IProGpuDragInputSource _input;
    private readonly Lock _targetsLock = new();
    private readonly HashSet<LibreHandle> _targets = [];
    private ILibreDragDropSession? _session;
    private LibreDragDropRequest? _request;
    private LibreHandle _target;
    private LibreDragDropEffects _effect;
    private LibreDragDropEffects _result;
    private bool _complete;
    private DragInputLease? _inputLease;
    private bool _isExternal;
    private bool _isRefusedBySystem;
    private Func<ILibreDataTransfer, LibreDragDropEffects, LibreHandle, ILibreDragDropSession>? _createExternalSession;
    private readonly ConcurrentDictionary<LibreHandle, ExternalDrop> _externalDrops = new();

    public ProGpuDragDropService(ProGpuDispatcher dispatcher, SilkWindowService windows)
        : this(dispatcher, (IProGpuDragInputSource)windows)
    {
    }

    internal ProGpuDragDropService(ProGpuDispatcher dispatcher, IProGpuDragInputSource input)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _input.ExternalDrop = ReceiveExternalDrop;
    }

    public bool IsSupported => true;

    public void SetTargetEnabled(LibreHandle target, bool enabled)
    {
        if (target.IsNull)
        {
            return;
        }

        lock (_targetsLock)
        {
            if (enabled)
            {
                _targets.Add(target);
            }
            else
            {
                _targets.Remove(target);
            }
        }
    }

    public void SetExternalDropSession(Func<ILibreDataTransfer, LibreDragDropEffects, LibreHandle, ILibreDragDropSession> create)
        => _createExternalSession = create;

    public LibreDragDropEffects DoDragDrop(LibreDragDropRequest request, ILibreDragDropSession session)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(session);
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("A ProGPU drag operation must begin on its owning UI thread.");
        }

        if (_session is not null)
        {
            throw new InvalidOperationException("A ProGPU drag operation is already active on this platform instance.");
        }

        _session = session;
        _request = request;
        _target = default;
        _effect = ChooseEffect(request.AllowedEffects, keyState: 0);
        _result = LibreDragDropEffects.None;
        _complete = false;
        _isExternal = false;
        _isRefusedBySystem = false;

        DragInputLease lease = new(this);
        _inputLease = lease;
        bool registered = false;
        Exception? failure = null;
        try
        {
            ProGpuDragInput initial = _input.BeginDrag(request.SourceWindow, lease);
            registered = true;
            ProcessInput(initial);
            if (!_complete && !_isExternal && (initial.KeyState & MouseButtonMask) == 0)
            {
                Cancel();
            }

            if (!_complete)
            {
                _dispatcher.RunNested(() => !_complete, CancellationToken.None);
            }

            return _result & request.AllowedEffects;
        }
        catch (Exception error)
        {
            failure = error;
            throw;
        }
        finally
        {
            // Revoke callbacks before external teardown, even if registration or
            // source dispatch failed. Old queued input cannot enter a later drag.
            lease.Detach();
            try
            {
                if (registered) _input.EndDrag(lease);
            }
            catch (Exception cleanup) when (failure is not null)
            {
                failure.Data["DragInputRelease"] = cleanup;
            }
            finally
            {
                _inputLease = null;
                _session = null;
                _request = null;
                _target = default;
                _effect = LibreDragDropEffects.None;
                _complete = true;
            }
        }
    }

    private bool ReceiveInput(DragInputLease lease, in ProGpuDragInput input)
    {
        if (!lease.IsAttached)
        {
            return false;
        }

        if (_dispatcher.CheckAccess())
        {
            return ProcessCurrentInput(lease, input);
        }

        ProGpuDragInput captured = input;
        bool handled = false;
        _dispatcher.Send(() => handled = ProcessCurrentInput(lease, captured));
        return handled;
    }

    private bool ProcessCurrentInput(DragInputLease lease, in ProGpuDragInput input)
    {
        if (!ReferenceEquals(_inputLease, lease) || !lease.IsAttached ||
            _session is null || _request is null || _complete)
            return false;
        ProcessInput(input);
        return true;
    }

    private sealed class DragInputLease(ProGpuDragDropService owner) : IProGpuDragInputSink
    {
        private ProGpuDragDropService? _owner = owner;
        private ProGpuDragCancellation? _cancellation;

        internal bool IsAttached => Volatile.Read(ref _owner) is not null;
        internal void Detach()
        {
            Interlocked.Exchange(ref _owner, null);
            _cancellation?.Retire();
            _cancellation = null;
        }

        public bool Input(in ProGpuDragInput input)
            => Volatile.Read(ref _owner)?.ReceiveInput(this, input) == true;

        public ProGpuDragCancellation? PreparePointerCancellation()
        {
            ProGpuDragDropService? owner = Volatile.Read(ref _owner);
            if (owner is null || !owner._dispatcher.CheckAccess()
                || !ReferenceEquals(owner._inputLease, this) || owner._complete || owner._isExternal)
                return null;

            return _cancellation = owner.PrepareCancellation();
        }
    }

    private void ProcessInput(in ProGpuDragInput input)
    {
        // What the window still hears of a drag that the system has is the end of the press.
        if (_complete || _isExternal) return;
        ILibreDragDropSession session = _session!;
        LibreDragDropRequest request = _request!;
        bool escape = input.Kind == ProGpuDragInputKind.Escape;
        LibreDragAction action = session.QueryContinue(input.KeyState, escape);
        if (_complete) return;
        if (action == LibreDragAction.Cancel || escape)
        {
            Cancel();
            return;
        }

        if (action == LibreDragAction.Continue && TryHandToSystem(session, request, input)) return;
        if (_complete) return;
        UpdateTarget(session, request, input.ScreenPosition, input.KeyState);
        if (_complete) return;
        if (action == LibreDragAction.Drop || (input.KeyState & MouseButtonMask) == 0)
        {
            Drop(session, input.ScreenPosition, input.KeyState);
        }
    }

    private bool TryHandToSystem(ILibreDragDropSession session, LibreDragDropRequest request, in ProGpuDragInput input)
    {
        if (_isRefusedBySystem || request.SourceWindow.IsNull || (input.KeyState & MouseButtonMask) == 0
            || !_input.IsOutside(request.SourceWindow, input.ScreenPosition))
        {
            return false;
        }

        LibreHandle previous = _target;
        _target = default;
        _effect = LibreDragDropEffects.None;
        if (!previous.IsNull)
        {
            session.Leave(previous);
            if (_complete) return true;
        }

        DragInputLease? lease = _inputLease;
        _isExternal = true;
        ClipboardCopy copy = ClipboardCopy.Create(request.Data, ProGpuClipboardService.ReadAll(request.Data));
        bool started = _input.TryHandToSystem(
            request.SourceWindow,
            copy,
            (DropEffects)(int)request.AllowedEffects & (DropEffects.Copy | DropEffects.Move | DropEffects.Link),
            effect =>
            {
                if (ReferenceEquals(_inputLease, lease) && !_complete)
                {
                    _result = (LibreDragDropEffects)(int)effect;
                    _complete = true;
                }
            });
        if (!started)
        {
            // Asked once per drag: a system that cannot take it now will not on the next move either.
            _isExternal = false;
            _isRefusedBySystem = true;
        }

        return started;
    }

    /// <summary>One drag of the system over one window.</summary>
    private sealed class ExternalDrop(ILibreDragDropSession session)
    {
        internal ILibreDragDropSession Session { get; } = session;
        internal LibreHandle Target { get; set; }
        internal LibreDragDropEffects Effect { get; set; }
    }

    private void ReceiveExternalDrop(LibreHandle window, LibrePoint position, DropEventArgs e)
    {
        if (e.Step == DropStep.Enter)
        {
            _externalDrops.TryRemove(window, out _);
            if (_createExternalSession is { } create)
            {
                _externalDrops[window] = new(
                    create(ProGpuClipboardService.ToTransfer(e.Data), (LibreDragDropEffects)(int)e.Allowed, window));
            }
        }

        if (!_externalDrops.TryGetValue(window, out ExternalDrop? drop))
        {
            return;
        }

        const int LeftButton = 1;
        ILibreDragDropSession session = drop.Session;
        LibreHandle previous = drop.Target;
        if (e.Step == DropStep.Leave)
        {
            _externalDrops.TryRemove(window, out _);
            if (!previous.IsNull) session.Leave(previous);
            return;
        }

        LibreHandle hit = session.HitTest(position);
        hit = IsEnabledTarget(hit) ? hit : default;
        if (hit != previous)
        {
            drop.Target = default;
            drop.Effect = LibreDragDropEffects.None;
            if (!previous.IsNull) session.Leave(previous);
            if (!hit.IsNull)
            {
                LibreDragTransition entered = session.Enter(hit, LeftButton, position, LibreDragDropEffects.None);
                (drop.Target, drop.Effect) = (entered.Target, entered.Effect);
            }
        }
        else if (!hit.IsNull && e.Step == DropStep.Over)
        {
            drop.Effect = session.Over(hit, LeftButton, position, drop.Effect);
        }

        if (e.Step == DropStep.Drop)
        {
            _externalDrops.TryRemove(window, out _);
            if (!drop.Target.IsNull && drop.Effect != LibreDragDropEffects.None)
            {
                drop.Effect = session.Drop(drop.Target, keyState: 0, position, drop.Effect);
            }
            else if (!drop.Target.IsNull)
            {
                session.Leave(drop.Target);
            }
        }

        e.Effect = (DropEffects)(int)drop.Effect;
    }

    private void UpdateTarget(
        ILibreDragDropSession session,
        LibreDragDropRequest request,
        LibrePoint screenPosition,
        int keyState)
    {
        LibreHandle hit = session.HitTest(screenPosition);
        if (_complete) return;
        if (!IsEnabledTarget(hit))
        {
            hit = default;
        }

        LibreDragDropEffects requestedEffect = ChooseEffect(request.AllowedEffects, keyState);
        if (hit != _target)
        {
            if (!_target.IsNull)
            {
                LibreHandle previous = _target;
                _target = default;
                _effect = LibreDragDropEffects.None;
                session.Leave(previous);
                if (_complete) return;
            }

            _target = default;
            _effect = LibreDragDropEffects.None;
            if (!hit.IsNull)
            {
                LibreDragTransition transition = session.Enter(hit, keyState, screenPosition, requestedEffect);
                if (_complete)
                {
                    // Cancellation can arrive inside DragEnter before it has
                    // returned the canonical accepted target. Retire that exact
                    // returned transition without adopting it or giving feedback.
                    if (IsEnabledTarget(transition.Target))
                        new ProGpuDragCancellation(session, transition.Target).Complete();
                    return;
                }

                if (IsEnabledTarget(transition.Target))
                {
                    _target = transition.Target;
                    _effect = transition.Effect & request.AllowedEffects;
                }
            }
        }
        else if (!_target.IsNull)
        {
            LibreDragDropEffects effect = session.Over(_target, keyState, screenPosition, requestedEffect);
            if (_complete) return;
            _effect = effect & request.AllowedEffects;
        }

        session.GiveFeedback(_effect);
    }

    private void Drop(ILibreDragDropSession session, LibrePoint screenPosition, int keyState)
    {
        // Application callbacks may pump input. Retire this operation before
        // dispatching Drop so reentrant release/Escape cannot finish it again.
        _complete = true;
        if (!_target.IsNull)
        {
            _result = session.Drop(_target, keyState, screenPosition, _effect);
        }
    }

    private void Cancel()
        => PrepareCancellation()?.Complete();

    private ProGpuDragCancellation? PrepareCancellation()
    {
        // Leave has the same reentrancy boundary as Drop, including when the
        // callback throws. DoDragDrop still owns registration cleanup.
        _result = LibreDragDropEffects.None;
        _complete = true;
        LibreHandle target = _target;
        _target = default;
        _effect = LibreDragDropEffects.None;
        return target.IsNull ? null : new ProGpuDragCancellation(_session!, target);
    }

    private bool IsEnabledTarget(LibreHandle target)
    {
        lock (_targetsLock)
        {
            return _targets.Contains(target);
        }
    }

    private static LibreDragDropEffects ChooseEffect(LibreDragDropEffects allowed, int keyState)
    {
        if ((keyState & ControlKey) != 0 && allowed.HasFlag(LibreDragDropEffects.Copy))
        {
            return LibreDragDropEffects.Copy;
        }

        if (allowed.HasFlag(LibreDragDropEffects.Move))
        {
            return LibreDragDropEffects.Move;
        }

        if (allowed.HasFlag(LibreDragDropEffects.Copy))
        {
            return LibreDragDropEffects.Copy;
        }

        return allowed.HasFlag(LibreDragDropEffects.Link)
            ? LibreDragDropEffects.Link
            : LibreDragDropEffects.None;
    }
}
