// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using FluentAssertions;
using OpenAvalon.Desktop;
using Silk.NET.GLFW;
using Silk.NET.Input;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public sealed unsafe class GlfwKeyRepeatTests
{
    [Fact]
    public void HeldKeyIsReportedAgainUntilItsRelease()
    {
        GlfwKeyRepeat? repeat = null;
        long now = Stopwatch.Frequency;
        List<string> events = [];
        // What Silk.NET does in its callback: the first press only.
        GlfwCallbacks.KeyCallback silk = (_, _, scanCode, action, _) =>
        {
            if (action == InputAction.Press)
                KeyDown(null!, Key.Left, scanCode);
            else if (action == InputAction.Release)
                events.Add("up");
        };
        GlfwCallbacks.KeyCallback? current = silk;
        using (repeat = new GlfwKeyRepeat(1, callback =>
        {
            GlfwCallbacks.KeyCallback? previous = current;
            current = callback;
            return previous;
        }, () => now))
        {
            Send(InputAction.Press);
            Send(InputAction.Repeat);
            Send(InputAction.Repeat);
            Send(InputAction.Release);
            Send(InputAction.Repeat);
            events.Should().Equal("Left 30", "Left 30", "Left 30", "up");

            // Three that waited while the program was busy are one.
            events.Clear();
            Send(InputAction.Press);
            Send(InputAction.Repeat, 500);
            Send(InputAction.Repeat, 0);
            Send(InputAction.Repeat, 1);
            Send(InputAction.Repeat);
            events.Should().Equal("Left 30", "Left 30", "Left 30");
        }

        current.Should().BeSameAs(silk);

        void Send(InputAction action, int milliseconds = 30)
        {
            now += milliseconds * Stopwatch.Frequency / 1000;
            current!((WindowHandle*)1, Keys.Left, 30, action, 0);
        }

        void KeyDown(IKeyboard keyboard, Key key, int scanCode)
        {
            repeat!.Pressed(keyboard, key, scanCode, KeyDown);
            events.Add($"{key} {scanCode}");
        }
    }
}
