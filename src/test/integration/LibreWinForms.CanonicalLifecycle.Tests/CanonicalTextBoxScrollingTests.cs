// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // A log: read-only, without the focus, filled by AppendText.
    [Fact]
    public void PortableMultilineTextBoxScrolls()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using TextBox other = new() { Bounds = new Rectangle(10, 10, 100, 24) };
        using TextBox log = new() { Bounds = new Rectangle(20, 50, 200, 100), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
        form.Controls.Add(other);
        form.Controls.Add(log);
        form.ActiveControl = other;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        PaintPortableFrames(platform, form);
        log.Text = "first";
        PaintPortableFrames(platform, form);
        int top = Top();
        log.Text = string.Empty;

        for (int i = 0; i < 40; i++)
            log.AppendText($"line {i}{Environment.NewLine}");
        PaintPortableFrames(platform, form);
        log.Focused.Should().BeFalse();
        int bottom = Top();
        bottom.Should().BeLessThan(top - 200, "the box shows the new line");

        void Pointer(LibreInputEventKind kind, int x, int y, LibrePointerButton button = LibrePointerButton.None, int wheel = 0)
        {
            platform.SendInput(kind, position: new(log.Left + 2 + x, log.Top + 2 + y), delta: new(0, wheel), button: button);
            PaintPortableFrames(platform, form);
        }

        Pointer(LibreInputEventKind.PointerWheel, 50, 40, wheel: 120);
        int wheeled = Top();
        wheeled.Should().BeGreaterThan(bottom, "the wheel scrolls up");

        // The bar lies at the right: its upper arrow, the space above the thumb, then the thumb.
        int bar = log.ClientSize.Width - 6;
        Pointer(LibreInputEventKind.PointerDown, bar, 4, LibrePointerButton.Primary);
        Pointer(LibreInputEventKind.PointerUp, bar, 4, LibrePointerButton.Primary);
        int arrow = Top();
        arrow.Should().BeGreaterThan(wheeled);
        Pointer(LibreInputEventKind.PointerDown, bar, 20, LibrePointerButton.Primary);
        Pointer(LibreInputEventKind.PointerUp, bar, 20, LibrePointerButton.Primary);
        Top().Should().BeGreaterThan(arrow + 40, "a page is more than two lines");

        // Less text than was scrolled, and a new text, which starts at its first line.
        log.AppendText("end");
        PaintPortableFrames(platform, form);
        log.Text = string.Join(Environment.NewLine, Enumerable.Range(0, 30));
        PaintPortableFrames(platform, form);
        Top().Should().Be(top);

        // The usual way to show the end, also without the focus.
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
        PaintPortableFrames(platform, form);
        int end = Top();
        end.Should().BeLessThan(top - 100);

        log.Focus();
        PaintPortableFrames(platform, form);
        platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.PageUp);
        platform.SendInput(LibreInputEventKind.KeyUp, key: LibreKey.PageUp);
        PaintPortableFrames(platform, form);
        Top().Should().BeGreaterThan(end + 40);

        // A selection set by the program leaves the text where it is.
        int before = Top();
        log.SelectionStart = 0;
        PaintPortableFrames(platform, form);
        Top().Should().Be(before);
        log.ScrollToCaret();
        PaintPortableFrames(platform, form);
        Top().Should().Be(top);

        int Top() => log.GetPositionFromCharIndex(0).Y;
    }
}
