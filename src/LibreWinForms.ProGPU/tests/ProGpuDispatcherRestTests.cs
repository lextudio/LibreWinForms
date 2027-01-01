// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using FluentAssertions;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

/// <summary>A loop with nothing to do rests, and everything that gives it work ends the rest.</summary>
[Collection(ProGpuDesktopCaptureCollection.Name)]
public class ProGpuDispatcherRestTests
{
    [Fact]
    public void Run_RestsWhileNothingHappens()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The other systems still poll for their events.");
        using ProGpuDispatcher dispatcher = new();
        using ProGpuTimerService timers = new(dispatcher);
        TurnCounter window = new();
        dispatcher.Register(window);
        using IDisposable end = timers.Start(TimeSpan.FromMilliseconds(500), repeating: false, dispatcher.RequestExit);

        dispatcher.Run(TestContext.Current.CancellationToken);

        window.Turns.Should().BeLessThan(60, "a loop that polls every millisecond makes hundreds of turns in this time");
    }

    [Fact]
    public void Run_KeepsTheTimeOfATimer()
    {
        using ProGpuDispatcher dispatcher = new();
        using ProGpuTimerService timers = new(dispatcher);
        dispatcher.Register(new TurnCounter());
        long start = Stopwatch.GetTimestamp();
        using IDisposable end = timers.Start(TimeSpan.FromMilliseconds(40), repeating: false, dispatcher.RequestExit);

        dispatcher.Run(TestContext.Current.CancellationToken);

        Stopwatch.GetElapsedTime(start).Should().BeLessThan(TimeSpan.FromMilliseconds(140));
    }

    [Fact]
    public async Task Run_EndsTheRestForPostedWork()
    {
        using ProGpuDispatcher dispatcher = new();
        dispatcher.Register(new TurnCounter());
        TimeSpan late = TimeSpan.MaxValue;
        Task worker = Task.Run(() =>
        {
            Thread.Sleep(100);
            long posted = Stopwatch.GetTimestamp();
            dispatcher.Post(() =>
            {
                late = Stopwatch.GetElapsedTime(posted);
                dispatcher.RequestExit();
            });
        }, TestContext.Current.CancellationToken);

        dispatcher.Run(TestContext.Current.CancellationToken);
        await worker;

        late.Should().BeLessThan(TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public void PumpOnce_ReturnsAtOnce()
    {
        using ProGpuDispatcher dispatcher = new();
        dispatcher.Register(new TurnCounter());
        dispatcher.PumpOnce();
        long start = Stopwatch.GetTimestamp();

        // Application.DoEvents: as in the original, it does what is there and does not wait for more.
        for (int i = 0; i < 200; i++)
        {
            dispatcher.PumpOnce();
        }

        Stopwatch.GetElapsedTime(start).Should().BeLessThan(TimeSpan.FromMilliseconds(100));
    }

    private sealed class TurnCounter : IProGpuLoopParticipant
    {
        public int Turns { get; private set; }

        // As a window: only then does the loop wait for the platform's messages.
        public bool TakesNativeEvents => true;

        public void Pump() => Turns++;
    }
}
