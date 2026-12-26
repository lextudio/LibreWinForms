// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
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
}
