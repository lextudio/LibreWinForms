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
    [Fact]
    public void ControlHosting_TellsTheHostWhenAControlInItChanges()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(200, 100) };
        using Panel panel = new() { Size = new Size(200, 100) };
        using Label label = new() { Text = "before", Bounds = new Rectangle(10, 10, 80, 20) };
        using Label added = new() { Text = "added", Bounds = new Rectangle(10, 40, 80, 20) };
        panel.Controls.Add(label);
        root.Controls.Add(panel);
        root.CreateControl();
        int calls = 0;
        LibreControlHosting.SetInvalidated(root, () => calls++);

        Changes("text", () => label.Text = "after");
        Changes("color", () => label.BackColor = Color.Red);
        Changes("position", () => label.Left = 30);
        Changes("size", () => label.Width = 90);
        Changes("hide", () => label.Visible = false);
        Changes("show", () => label.Visible = true);
        Changes("add", () => panel.Controls.Add(added));
        Changes("order", () => added.BringToFront());
        Changes("remove", () => panel.Controls.Remove(added));

        LibreControlHosting.SetInvalidated(root, null);
        calls = 0;
        label.Text = "again";
        calls.Should().Be(0);

        void Changes(string what, Action change)
        {
            calls = 0;
            change();
            calls.Should().BePositive(what);
        }
    }

    [Fact]
    public void ControlHosting_TellsTheHostWhichKeysAControlUsed()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(200, 200) };
        using TextBox text = new() { Text = "ab", Bounds = new Rectangle(0, 0, 100, 20) };
        using ListBox list = new() { Bounds = new Rectangle(0, 30, 100, 60) };
        using Button button = new() { Bounds = new Rectangle(0, 100, 100, 20) };
        list.Items.AddRange("one", "two");
        root.Controls.AddRange(text, list, button);
        root.CreateControl();
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.FocusGained, 0, default, default, null, default, default, default));

        text.Focus();
        Uses(LibreKey.Home).Should().BeTrue();
        Uses(LibreKey.Home).Should().BeTrue("it asks for this key, also at the start of the text");
        Uses(LibreKey.A, LibreInputModifiers.Control).Should().BeTrue();
        text.SelectionLength.Should().Be(2);
        Uses(LibreKey.O, LibreInputModifiers.Control).Should().BeFalse();
        Uses(LibreKey.F5).Should().BeFalse();
        Uses(LibreKey.Escape).Should().BeFalse();
        Uses(LibreKey.Enter).Should().BeFalse();
        text.Multiline = true;
        Uses(LibreKey.Enter).Should().BeTrue();

        list.Focus();
        Uses(LibreKey.Down).Should().BeTrue();
        list.SelectedIndex.Should().Be(0);
        Uses(LibreKey.O, LibreInputModifiers.Control).Should().BeFalse();

        button.Focus();
        button.KeyDown += (_, e) => e.Handled = e.KeyCode == Keys.Escape;
        Uses(LibreKey.Escape).Should().BeTrue();
        Uses(LibreKey.F5).Should().BeFalse();

        bool Uses(LibreKey key, LibreInputModifiers modifiers = default)
        {
            bool used = LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyDown, 0, modifiers, key, null, default, default, default));
            LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyUp, 0, modifiers, key, null, default, default, default));
            return used;
        }
    }
}
