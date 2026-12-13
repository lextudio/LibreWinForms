// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // A window that goes away while a button is held never sees the release: the press must not outlive it.
    [Fact]
    public void PortableClosingWindowReleasesTheButtonItHeld()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        Form form = new() { ShowIcon = false, ClientSize = new(200, 100) };
        form.Show();
        platform.SendInput(LibreInputEventKind.PointerDown, position: new LibrePoint(50, 50), button: LibrePointerButton.Primary);
        Control.MouseButtons.Should().Be(MouseButtons.Left);

        form.Dispose();

        Control.MouseButtons.Should().Be(MouseButtons.None);
    }

    [Fact]
    public void PortableHidingWindowReleasesTheButtonAndCaptureItHeld()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ShowIcon = false, ClientSize = new(200, 100) };
        using Panel panel = new() { Bounds = new(0, 0, 200, 100) };
        int captureChanges = 0;
        panel.MouseCaptureChanged += (_, _) => captureChanges++;
        form.Controls.Add(panel);
        form.Show();
        platform.SendInput(LibreInputEventKind.PointerDown, position: new LibrePoint(50, 50), button: LibrePointerButton.Primary);
        panel.Capture.Should().BeTrue();

        form.Hide();

        Control.MouseButtons.Should().Be(MouseButtons.None);
        panel.Capture.Should().BeFalse();
        captureChanges.Should().Be(1);
    }

    // Losing the focus already clears the modifiers; a window that received keys without it must clear them too.
    [Fact]
    public void PortableClosingWindowForgetsTheModifiersItReceived()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        Form form = new() { ShowIcon = false };
        form.Show();
        platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Shift, key: LibreKey.LeftShift);
        Control.ModifierKeys.Should().Be(Keys.Shift);

        form.Dispose();

        Control.ModifierKeys.Should().Be(Keys.None);
    }

    [Fact]
    public void PortableClosingAnotherWindowKeepsTheButtonHeldHere()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ShowIcon = false, ClientSize = new(200, 100) };
        Form other = new() { ShowIcon = false };
        form.Show();
        other.Show();
        platform.SendControlInput(form, Pointer(LibreInputEventKind.PointerDown));
        Control.MouseButtons.Should().Be(MouseButtons.Left);

        other.Dispose();

        Control.MouseButtons.Should().Be(MouseButtons.Left);
        platform.SendControlInput(form, Pointer(LibreInputEventKind.PointerUp));
        Control.MouseButtons.Should().Be(MouseButtons.None);

        static LibreInputEvent Pointer(LibreInputEventKind kind)
            => new(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null, new LibrePoint(50, 50), default, LibrePointerButton.Primary);
    }
}
