// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Theory]
    [InlineData(LibreKey.F10, false)]
    [InlineData(LibreKey.Menu, false)]
    [InlineData(LibreKey.Menu, true)]
    public void ContextMenuKeyOpensTheMenuOfTheFocusedControlOrItsParent(LibreKey key, bool parentHasTheMenu)
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            using ContextMenuStrip menu = new();
            menu.Items.Add("Open");
            using Button button = new();
            owner.Controls.Add(button);
            button.Focus().Should().BeTrue();
            (parentHasTheMenu ? (Control)owner : button).ContextMenuStrip = menu;
            LibreInputModifiers modifiers = key == LibreKey.F10 ? LibreInputModifiers.Shift : LibreInputModifiers.None;

            SendMenuKey(platform, owner, key, down: true, modifiers);
            menu.Visible.Should().Be(key == LibreKey.F10, "Windows opens it when F10 goes down and when the menu key is released");
            SendMenuKey(platform, owner, key, down: false, modifiers);
            menu.Visible.Should().BeTrue();
            menu.SourceControl.Should().BeSameAs(parentHasTheMenu ? owner : button);
            menu.Close();
        });
    }

    [Fact]
    public void ContextMenuKeyOpensTheMenuOfATextBoxUnlessAHandlerUsedTheKey()
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            using ContextMenuStrip menu = new();
            menu.Items.Add("Open");
            editor.ContextMenuStrip = menu;
            KeyEventHandler use = (_, e) => e.Handled = true;
            editor.KeyDown += use;
            SendMenuKey(platform, owner, LibreKey.F10, down: true, LibreInputModifiers.Shift);
            SendMenuKey(platform, owner, LibreKey.F10, down: false, LibreInputModifiers.Shift);
            menu.Visible.Should().BeFalse();

            editor.KeyDown -= use;
            SendMenuKey(platform, owner, LibreKey.F10, down: true, LibreInputModifiers.Shift);
            menu.Visible.Should().BeTrue();
            menu.SourceControl.Should().BeSameAs(editor);
            menu.Close();
        });
    }
}