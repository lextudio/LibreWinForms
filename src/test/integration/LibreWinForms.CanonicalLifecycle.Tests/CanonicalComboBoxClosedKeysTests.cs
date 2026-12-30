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
            // The text of a drop-down list is the item itself: Microsoft's never raises TextChanged for it.
            string[] Expected(int index, string text) => style == ComboBoxStyle.DropDownList
                ? [$"commit:{index}", $"selected:{index}"] : [$"commit:{index}", $"text:{text}", $"selected:{index}"];
            order.Should().Equal(Expected(1, "Beta"));
            order.Clear();
            SendDropdownKey(platform, owner, LibreKey.Up);
            SendDropdownKey(platform, owner, LibreKey.Up);
            order.Should().Equal(Expected(0, "Alpha"), "the first item has none before it");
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

    // The expected lines are the log of Microsoft's Windows Forms (.NET 11) for the same steps.
    [Theory]
    [InlineData(ComboBoxStyle.DropDown, "click",
        "commit:1 Alpha open|closed:1 Alpha|text:1 Beta|selected:1 Beta|commit:1 Beta open|closed:1 Beta|selected:1 Beta")]
    [InlineData(ComboBoxStyle.DropDownList, "click",
        "commit:1 Beta open|closed:1 Beta|selected:1 Beta|commit:1 Beta open|closed:1 Beta|selected:1 Beta")]
    [InlineData(ComboBoxStyle.DropDown, "Enter", "text:1 Beta open|selected:1 Beta open|closed:1 Beta")]
    [InlineData(ComboBoxStyle.DropDownList, "Enter", "selected:1 Beta open|commit:1 Beta open|closed:1 Beta")]
    [InlineData(ComboBoxStyle.DropDown, "Escape", "text:1 Beta open|selected:1 Beta open|closed:1 Beta")]
    [InlineData(ComboBoxStyle.DropDownList, "Escape", "selected:1 Beta open|closed:1 Beta")]
    public void ComboBoxOpenListRaisesTheEventsOfMicrosofts(ComboBoxStyle style, string way, string expected)
    {
        RunClosedCombo(style, (platform, owner, combo) =>
        {
            List<string> order = [];
            void Log(string name) => order.Add($"{name}:{combo.SelectedIndex} {combo.Text}{(combo.DroppedDown ? " open" : "")}");
            combo.SelectionChangeCommitted += (_, _) => Log("commit");
            combo.TextChanged += (_, _) => Log("text");
            combo.SelectedIndexChanged += (_, _) => Log("selected");
            combo.DropDownClosed += (_, _) => Log("closed");
            if (way == "click")
            {
                ClickRow();
                ClickRow();
            }
            else
            {
                combo.DroppedDown = true;
                SendDropdownKey(platform, owner, LibreKey.Down);
                SendDropdownKey(platform, owner, Enum.Parse<LibreKey>(way));
            }

            string.Join('|', order).Should().Be(expected);

            void ClickRow()
            {
                combo.DroppedDown = true;
                ToolStripDropDown popup = platform.LastWindowControl.Should().BeAssignableTo<ToolStripDropDown>().Subject;
                ListBox list = popup.Controls.OfType<ListBox>().Should().ContainSingle().Which;
                Rectangle row = list.GetItemRectangle(1);
                Point point = popup.PointToClient(list.PointToScreen(new Point(row.Left + row.Width / 2, row.Top + row.Height / 2)));
                SendEditableComboPointer(platform, popup, point);
            }
        });
    }

    [Theory]
    // Measured with Microsoft's Windows Forms.
    [InlineData("g", LibreKey.F4, "", 2, "Gamma")]
    [InlineData("x", LibreKey.F4, "", -1, "x")]
    [InlineData("g", LibreKey.Down, "commit:2 g|text:2 Gamma|selected:2 Gamma", 2, "Gamma")]
    [InlineData("x", LibreKey.Down, "commit:0 x|text:0 Alpha|selected:0 Alpha", 0, "Alpha")]
    public void ComboBoxTypedTextIsLookedForInTheList(string typed, LibreKey key, string expected, int index, string text)
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            using ComboBox combo = AddEditableCombo(owner);
            combo.FormattingEnabled = true;
            combo.SelectedIndex = 1;
            combo.SelectAll();
            SendDropdownText(platform, owner, typed);
            combo.SelectedIndex.Should().Be(-1);
            List<string> events = [];
            combo.SelectionChangeCommitted += (_, _) => events.Add($"commit:{combo.SelectedIndex} {combo.Text}");
            combo.TextChanged += (_, _) => events.Add($"text:{combo.SelectedIndex} {combo.Text}");
            combo.SelectedIndexChanged += (_, _) => events.Add($"selected:{combo.SelectedIndex} {combo.Text}");

            SendDropdownKey(platform, owner, key);

            string.Join("|", events).Should().Be(expected);
            combo.SelectedIndex.Should().Be(index);
            combo.Text.Should().Be(text);
            GetEditableComboTextBox(combo).Text.Should().Be(text);
            combo.SelectionLength.Should().Be(index < 0 ? 0 : text.Length);
        });
    }

    [Fact]
    public void TheMouseInTheEditOfAComboBoxIsAlsoTheMouseOfTheComboBox()
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            using ComboBox combo = AddEditableCombo(owner);
            TextBox edit = GetEditableComboTextBox(combo);
            Point inCombo = new(edit.Left + 5, edit.Top + 4);
            List<string> events = [];
            combo.MouseDown += (_, e) => events.Add($"down {e.Clicks} {e.Location == inCombo}");
            combo.Click += (_, _) => events.Add("click");
            combo.MouseClick += (_, e) => events.Add($"mouseclick {e.Clicks}");
            combo.MouseUp += (_, e) => events.Add($"up {e.Clicks}");
            combo.DoubleClick += (_, _) => events.Add("double");
            Point point = owner.PointToClient(combo.PointToScreen(inCombo));

            SendEditableComboPointer(platform, owner, point);
            SendEditableComboPointer(platform, owner, point);

            string[] one = ["down 1 True", "click", "mouseclick 1", "up 1"];
            events.Should().Equal([.. one, .. one]);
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
