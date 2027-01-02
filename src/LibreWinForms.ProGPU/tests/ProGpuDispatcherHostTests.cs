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

    [Fact]
    public void AHostRunsTheNestedLoopAndItsTurnsAreTheOnlyOnes()
    {
        using ProGpuDispatcher dispatcher = new();
        ILibreHostedDispatcherProvider hosted = dispatcher;
        bool open = true;
        int turns = 0;
        hosted.SetHost(static () => { }, shouldContinue =>
        {
            while (shouldContinue())
            {
                // No loop of the dispatcher stands in between, and what the loop waits for is asked for again.
                hosted.NeedsHostTurn().Should().BeTrue();
                hosted.HostWaitTime.Should().BeInRange(1, 250);
                open = ++turns < 2;
            }

            return true;
        });

        dispatcher.RunNested(() => open, TestContext.Current.CancellationToken);

        turns.Should().Be(2);
        hosted.HostWaitTime.Should().Be(Timeout.Infinite);
    }

    [Fact]
    public void ALoopTheHostCannotRunIsRunByTheDispatcher()
    {
        using ProGpuDispatcher dispatcher = new();
        ILibreHostedDispatcherProvider hosted = dispatcher;
        bool ran = false;
        hosted.SetHost(static () => { }, static _ => false);
        dispatcher.Post(() => ran = true);

        dispatcher.RunNested(() => !ran, TestContext.Current.CancellationToken);

        ran.Should().BeTrue();
    }

    [Fact]
    public void WhatEndsALoopOfTheHostIsThrownByTheLoop()
    {
        using ProGpuDispatcher dispatcher = new();
        ILibreHostedDispatcherProvider hosted = dispatcher;
        hosted.SetHost(static () => { }, static shouldContinue =>
        {
            shouldContinue().Should().BeFalse();
            return true;
        });

        Action failing = () => dispatcher.RunNested(static () => throw new InvalidDataException(), CancellationToken.None);
        failing.Should().Throw<InvalidDataException>();

        Action cancelled = () => dispatcher.RunNested(static () => true, new CancellationToken(canceled: true));
        cancelled.Should().Throw<OperationCanceledException>();
    }

    [Fact]
    public void AHostSetWhileALoopRunsTakesTheRestOfIt()
    {
        using ProGpuDispatcher dispatcher = new();
        ILibreHostedDispatcherProvider hosted = dispatcher;
        bool open = true;
        int hostRuns = 0;
        dispatcher.Post(() => hosted.SetHost(static () => { }, shouldContinue =>
        {
            hostRuns++;
            shouldContinue().Should().BeTrue();
            open = false;
            shouldContinue().Should().BeFalse();
            return true;
        }));

        dispatcher.RunNested(() => open, TestContext.Current.CancellationToken);

        hostRuns.Should().Be(1);
    }

    private sealed class Window(Action turn) : IProGpuLoopParticipant
    {
        public bool TakesNativeEvents => true;

        public void Pump() => turn();
    }
}
