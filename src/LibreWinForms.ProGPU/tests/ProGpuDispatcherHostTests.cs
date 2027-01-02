// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

/// <summary>What the loop of another framework on the same thread is told, so that it need not poll.</summary>
[Collection(ProGpuDesktopCaptureCollection.Name)]
public class ProGpuDispatcherHostTests
{
    [Fact]
    public void AHostIsAskedForATurnOnlyWhenThereIsWork()
    {
        using ProGpuDispatcher dispatcher = new();
        using ProGpuTimerService timers = new(dispatcher);
        ILibreHostedDispatcherProvider hosted = dispatcher;
        int announced = 0;
        hosted.SetHost(() => announced++);

        hosted.HostWaitTime.Should().Be(Timeout.Infinite);
        hosted.NeedsHostTurn().Should().BeTrue();

        dispatcher.Post(static () => { });
        announced.Should().Be(1);
        hosted.HostWaitTime.Should().BeInRange(0, 16);
        dispatcher.PumpOnce();
        hosted.HostWaitTime.Should().Be(Timeout.Infinite);

        using (timers.Start(TimeSpan.FromSeconds(60), repeating: false, static () => { }))
        {
            announced.Should().BeGreaterThan(1);
            hosted.HostWaitTime.Should().BeInRange(50_000, 60_000);
        }

        hosted.HostWaitTime.Should().Be(Timeout.Infinite);

        // The events of a window are polled for, as before.
        dispatcher.Register(new Window(static () => { }));
        hosted.HostWaitTime.Should().BeInRange(1, 16);

        hosted.SetHost(null);
        announced = 0;
        dispatcher.Post(static () => { });
        announced.Should().Be(0);
    }

    [Fact]
    public void AHostTakesTurnsOnlyWhileTheOwnLoopStandsStill()
    {
        using ProGpuDispatcher dispatcher = new();
        ILibreHostedDispatcherProvider hosted = dispatcher;
        List<bool> needs = [];
        List<int> waits = [];
        void Ask()
        {
            needs.Add(hosted.NeedsHostTurn());
            waits.Add(hosted.HostWaitTime);
        }

        int turns = 0;
        dispatcher.Register(new Window(() =>
        {
            Ask();
            if (++turns == 3)
            {
                // A loop of the host runs inside this turn and asks again.
                Ask();
                dispatcher.RequestExit();
            }
        }));
        dispatcher.Run(TestContext.Current.CancellationToken);

        needs.Should().Equal(false, false, false, true);
        waits[..3].Should().AllSatisfy(wait => wait.Should().BeGreaterThan(100));
        waits[3].Should().Be(16);
    }

    [Fact]
    public void WorkLeftByACancelledLoopIsAnnounced()
    {
        using ProGpuDispatcher dispatcher = new();
        ILibreHostedDispatcherProvider hosted = dispatcher;
        int announced = 0;
        hosted.SetHost(() => announced++);

        dispatcher.RunNested(static () => false, CancellationToken.None);

        announced.Should().Be(1);
    }

    private sealed class Window(Action turn) : IProGpuLoopParticipant
    {
        public bool TakesNativeEvents => true;

        public void Pump() => turn();
    }
}
