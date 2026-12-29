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
    [InlineData(ComboBoxStyle.DropDown)]
    [InlineData(ComboBoxStyle.DropDownList)]
    public void ComboBoxClosedKeysChangeTheChoiceAndKeepTheFocus(ComboBoxStyle style)
    {
        RunClosedCombo(style, (platform, owner, combo) =>
        {
            List<string> order = [];
            combo.SelectionChangeCommitted += (_, _) => order.Add($"commit:{combo.SelectedIndex}");
            combo.TextChanged += (_, _) => order.Add($"text:{combo.Text}");
            combo.SelectedIndexChanged += (_, _) => order.Add($"selected:{combo.SelectedIndex}");
            SendDropdownKey(platform, owner, LibreKey.Down);
            order.Should().Equal("commit:1", "text:Beta", "selected:1");
            order.Clear();
            SendDropdownKey(platform, owner, LibreKey.Up);
            SendDropdownKey(platform, owner, LibreKey.Up);
            order.Should().Equal(["commit:0", "text:Alpha", "selected:0"], "the first item has none before it");
            SendDropdownKey(platform, owner, LibreKey.PageDown);
            combo.SelectedIndex.Should().Be(3);
            SendDropdownKey(platform, owner, LibreKey.PageUp);
            combo.SelectedIndex.Should().Be(0);
            combo.SelectedIndex = -1;
            SendDropdownKey(platform, owner, LibreKey.Down);
            combo.Text.Should().Be("Alpha");
            combo.Focused.Should().BeTrue();
            combo.DroppedDown.Should().BeFalse();
        });
    }

    [Fact]
    public void ArrowsStayInTheTextOfAnEditableComboBox()
    {
        RunClosedCombo(ComboBoxStyle.DropDown, (platform, owner, combo) =>
        {
            SendDropdownKey(platform, owner, LibreKey.Left);
            SendDropdownKey(platform, owner, LibreKey.Right);
            combo.Focused.Should().BeTrue();
            combo.SelectedIndex.Should().Be(0);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArrowsStayInATextBox(bool multiline)
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            using Button button = new() { Top = 60 };
            using TextBox box = new() { Multiline = multiline, Top = 100 };
            owner.Controls.AddRange([button, box]);
            box.Focus().Should().BeTrue();
            foreach (LibreKey key in new[] { LibreKey.Left, LibreKey.Right, LibreKey.Up, LibreKey.Down })
            {
                SendDropdownKey(platform, owner, key);
                box.Focused.Should().BeTrue($"{key} belongs to the text");
            }

            button.Focus();
            SendDropdownKey(platform, owner, LibreKey.Down);
            button.Focused.Should().BeFalse("an arrow still goes from a button to the next control");
        });
    }

    [Fact]
    public void ComboBoxClosedListFindsTypedLetters()
    {
        RunClosedCombo(ComboBoxStyle.DropDownList, (platform, owner, combo) =>
        {
            SendDropdownText(platform, owner, "g");
            combo.Text.Should().Be("Gamma");
            SendDropdownText(platform, owner, "g");
            combo.Text.Should().Be("Glory");
            SendDropdownText(platform, owner, "g");
            combo.Text.Should().Be("Gamma");
            SendDropdownText(platform, owner, "l");
            combo.Text.Should().Be("Glory");
            SendDropdownText(platform, owner, "x");
            combo.Text.Should().Be("Glory");
            SendDropdownKey(platform, owner, LibreKey.Home);
            combo.Text.Should().Be("Alpha");
        });
    }

    [Fact]
    public void ComboBoxKeyDownHandlerKeepsAKeyFromTheClosedList()
    {
        RunClosedCombo(ComboBoxStyle.DropDownList, (platform, owner, combo) =>
        {
            combo.KeyDown += (_, e) => e.Handled = true;
            SendDropdownKey(platform, owner, LibreKey.Down);
            combo.SelectedIndex.Should().Be(0);
            combo.Focused.Should().BeTrue();
        });
    }

    private static void RunClosedCombo(ComboBoxStyle style, Action<HeadlessPlatform, Form, ComboBox> test)
        => RunDropdownKeyboard((platform, owner, _) =>
        {
            using ComboBox combo = new() { DropDownStyle = style, Top = 60, Width = 160 };
            combo.Items.AddRange(["Alpha", "Beta", "Gamma", "Glory"]);
            owner.Controls.Add(combo);
            combo.SelectedIndex = 0;
            combo.Focus().Should().BeTrue();
            test(platform, owner, combo);
        });
}
