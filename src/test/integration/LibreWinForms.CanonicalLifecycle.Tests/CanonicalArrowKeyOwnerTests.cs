// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // The native controls answer WM_GETDLGCODE with DLGC_WANTARROWS; the arrows of the others go to the next control.
    [Theory]
    [InlineData("TextBox", true)]
    [InlineData("MultilineTextBox", true)]
    [InlineData("AcceptsTabTextBox", true)]
    [InlineData("MaskedTextBox", true)]
    [InlineData("ListBox", true)]
    [InlineData("CheckedListBox", true)]
    [InlineData("ListView", true)]
    [InlineData("ListViewDetails", true)]
    [InlineData("TreeView", true)]
    [InlineData("DataGridView", true)]
    [InlineData("NumericUpDown", true)]
    [InlineData("DomainUpDown", true)]
    [InlineData("DateTimePicker", true)]
    [InlineData("MonthCalendar", true)]
    [InlineData("TrackBar", true)]
    [InlineData("VerticalTrackBar", true)]
    [InlineData("HScrollBar", true)]
    [InlineData("VScrollBar", true)]
    [InlineData("TabControl", true)]
    [InlineData("ComboBox", true)]
    [InlineData("DropDownList", true)]
    [InlineData("SimpleComboBox", true)]
    [InlineData("PropertyGrid", true)]
    [InlineData("Button", false)]
    [InlineData("CheckBox", false)]
    [InlineData("LinkLabel", false)]
    public void ArrowKeysBelongToTheControlsThatUseThem(string kind, bool keeps)
    {
        List<string> left = [];
        foreach (LibreKey key in new[] { LibreKey.Left, LibreKey.Right, LibreKey.Up, LibreKey.Down, LibreKey.Home, LibreKey.End, LibreKey.PageUp, LibreKey.PageDown })
        {
            RunDropdownKeyboard((platform, owner, _) =>
            {
                owner.ClientSize = new(500, 500);
                using Button before = new() { Text = "Before" };
                using Button after = new() { Text = "After", Top = 400 };
                using Control control = CreateArrowKeyControl(kind);
                control.Top = 40;
                owner.Controls.AddRange([before, control, after]);
                control.Focus();
                control.ContainsFocus.Should().BeTrue();
                bool arrow = key is LibreKey.Left or LibreKey.Right or LibreKey.Up or LibreKey.Down;
                SendDropdownKey(platform, owner, key);
                if (!control.ContainsFocus)
                    left.Add(key.ToString());
                else if (arrow)
                {
                    // At the end of its content the control keeps the key as well.
                    for (int i = 0; i < 8; i++)
                        SendDropdownKey(platform, owner, key);
                    if (!control.ContainsFocus)
                        left.Add($"{key} at the end");
                }
            });
        }

        left.Should().Equal(keeps ? [] : ["Left", "Right", "Up", "Down"]);
    }

    [Theory]
    [InlineData("NumericUpDown")]
    [InlineData("DomainUpDown")]
    [InlineData("UserControl")]
    public void FocusOfAContainerGoesToItsText(string kind)
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            using Button before = new();
            using Control control = kind == "UserControl" ? new UserControl() : CreateArrowKeyControl(kind);
            if (kind == "UserControl")
                control.Controls.Add(new TextBox());
            control.Top = 40;
            owner.Controls.AddRange([before, control]);
            before.Focus();
            for (int i = 0; i < 2; i++)
            {
                control.Focus();
                control.Controls.OfType<TextBox>().Single().Focused.Should().BeTrue();
                owner.ActiveControl.Should().BeSameAs(control);
                SendDropdownKey(platform, owner, LibreKey.Tab);
                before.Focused.Should().BeFalse();
                control.ContainsFocus.Should().BeFalse();
            }
        });
    }

    // A program sets the focus in Shown, when the window can still be waiting to become the active one.
    [Fact]
    public void FocusSetBeforeTheWindowIsActiveStays()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false };
        using TextBox first = new();
        using TextBox second = new() { Top = 40 };
        owner.Controls.AddRange([first, second]);
        owner.Show();
        second.Focus();
        owner.ActiveControl.Should().BeSameAs(second);
        platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
        second.Focused.Should().BeTrue();
        owner.ActiveControl.Should().BeSameAs(second);
    }

    // Tab in the open list keeps the choice made there, closes the list and goes to the next control.
    [Theory]
    [InlineData(ComboBoxStyle.DropDown)]
    [InlineData(ComboBoxStyle.DropDownList)]
    public void TabClosesTheOpenListAndGoesOn(ComboBoxStyle style)
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            using ComboBox combo = new() { DropDownStyle = style };
            combo.Items.AddRange(["Alpha", "Beta", "Gamma"]);
            using Button next = new() { Top = 40 };
            owner.Controls.AddRange([combo, next]);
            combo.SelectedIndex = 0;
            combo.Focus();
            SendDropdownKey(platform, owner, LibreKey.F4);
            SendDropdownKey(platform, owner, LibreKey.Down);
            combo.DroppedDown.Should().BeTrue();
            SendDropdownKey(platform, owner, LibreKey.Tab);
            combo.DroppedDown.Should().BeFalse();
            combo.SelectedIndex.Should().Be(1);
            combo.Text.Should().Be("Beta");
            next.Focused.Should().BeTrue();
            owner.ActiveControl.Should().BeSameAs(next);
        });
    }

    // Tab goes to the next control, Enter and Escape to the buttons of the dialog, unless the control uses them itself.
    [Theory]
    [InlineData("TextBox", true, true, true)]
    [InlineData("MultilineTextBox", true, true, true)]
    [InlineData("MaskedTextBox", true, true, true)]
    [InlineData("ListBox", true, true, true)]
    [InlineData("CheckedListBox", true, true, true)]
    [InlineData("ListView", true, true, true)]
    [InlineData("ListViewDetails", true, true, true)]
    [InlineData("TreeView", true, true, true)]
    [InlineData("NumericUpDown", true, true, true)]
    [InlineData("DomainUpDown", true, true, true)]
    [InlineData("DateTimePicker", true, true, true)]
    [InlineData("MonthCalendar", true, true, true)]
    [InlineData("TrackBar", true, true, true)]
    [InlineData("HScrollBar", true, true, true)]
    [InlineData("TabControl", true, true, true)]
    [InlineData("ComboBox", true, true, true)]
    [InlineData("DropDownList", true, true, true)]
    [InlineData("SimpleComboBox", true, true, true)]
    [InlineData("CheckBox", true, true, true)]
    [InlineData("PropertyGrid", false, true, true)]
    [InlineData("AcceptsTabTextBox", false, false, true)]
    [InlineData("DataGridView", false, false, true)]
    [InlineData("Button", true, false, true)]
    [InlineData("LinkLabel", true, false, true)]
    public void TabEnterAndEscapeReachTheDialog(string kind, bool tab, bool enter, bool escape)
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            owner.ClientSize = new(500, 500);
            using Button before = new() { Text = "OK" };
            using Button after = new() { Text = "Cancel", Top = 400 };
            using Control control = CreateArrowKeyControl(kind);
            if (control is TextBox { AcceptsTab: true } box)
                box.AcceptsReturn = true;
            control.Top = 40;
            owner.Controls.AddRange([before, control, after]);
            owner.AcceptButton = before;
            owner.CancelButton = after;
            List<string> clicks = [];
            before.Click += (_, _) => clicks.Add("OK");
            after.Click += (_, _) => clicks.Add("Cancel");
            control.Focus();
            control.ContainsFocus.Should().BeTrue();
            SendDropdownKey(platform, owner, LibreKey.Enter);
            string.Join(",", clicks).Should().Be(enter ? "OK" : "");
            control.ContainsFocus.Should().BeTrue();
            clicks.Clear();
            SendDropdownKey(platform, owner, LibreKey.Escape);
            string.Join(",", clicks).Should().Be(escape ? "Cancel" : "");
            control.ContainsFocus.Should().BeTrue();
            SendDropdownKey(platform, owner, LibreKey.Tab);
            control.ContainsFocus.Should().Be(!tab);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScrollBarKeysScroll(bool vertical)
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            using ScrollBar bar = vertical ? new VScrollBar() : new HScrollBar();
            bar.Value = 50;
            owner.Controls.Add(bar);
            bar.Focus();
            List<string> events = [];
            bar.Scroll += (_, e) => events.Add($"{e.Type}:{e.NewValue}");
            foreach (LibreKey key in new[] { LibreKey.Left, LibreKey.Right, LibreKey.Up, LibreKey.Down, LibreKey.PageUp, LibreKey.PageDown, LibreKey.Home, LibreKey.End })
                SendDropdownKey(platform, owner, key);
            events.Where(e => !e.StartsWith("EndScroll", StringComparison.Ordinal)).Should().Equal("SmallDecrement:49", "SmallIncrement:50",
                "SmallDecrement:49", "SmallIncrement:50", "LargeDecrement:40", "LargeIncrement:50", "First:0", "Last:91");
            events.Count(e => e.StartsWith("EndScroll", StringComparison.Ordinal)).Should().Be(8);
        });
    }

    [Theory]
    [InlineData(SelectionMode.One)]
    [InlineData(SelectionMode.MultiExtended)]
    public void ListBoxFindsTypedLettersAndTakesLeftAndRightAsUpAndDown(SelectionMode mode)
    {
        RunDropdownKeyboard((platform, owner, _) =>
        {
            using ListBox list = new() { SelectionMode = mode };
            list.Items.AddRange(["Alpha", "Gamma", "Glory", "Omega"]);
            owner.Controls.Add(list);
            list.SelectedIndex = 0;
            list.Focus();
            SendDropdownText(platform, owner, "g");
            list.SelectedIndex.Should().Be(1);
            SendDropdownText(platform, owner, "l");
            list.SelectedIndex.Should().Be(2);
            SendDropdownKey(platform, owner, LibreKey.Right);
            list.SelectedIndex.Should().Be(3);
            SendDropdownKey(platform, owner, LibreKey.Left);
            list.SelectedIndices.Cast<int>().Should().Equal(2);
        });
    }

    private static Control CreateArrowKeyControl(string kind)
    {
        switch (kind)
        {
            case "TextBox": return new TextBox { Text = "abc" };
            case "MultilineTextBox": return new TextBox { Multiline = true, Height = 60, Text = "abc\r\ndef" };
            case "AcceptsTabTextBox": return new TextBox { Multiline = true, AcceptsTab = true, Height = 60, Text = "abc\r\ndef" };
            case "MaskedTextBox": return new MaskedTextBox { Mask = "00/00", Text = "12/3" };
            case "ListBox": return Fill(new ListBox());
            case "CheckedListBox": return Fill(new CheckedListBox());
            case "ListView" or "ListViewDetails":
                ListView view = new() { View = kind == "ListView" ? View.LargeIcon : View.Details };
                view.Columns.Add("Name");
                view.Items.Add("one");
                view.Items.Add("two");
                return view;
            case "TreeView":
                TreeView tree = new();
                tree.Nodes.Add("one").Nodes.Add("deeper");
                tree.Nodes.Add("two");
                return tree;
            case "DataGridView":
                DataGridView grid = new() { Size = new(300, 150) };
                grid.Columns.Add("a", "A");
                grid.Columns.Add("b", "B");
                grid.Rows.Add("1", "2");
                grid.Rows.Add("3", "4");
                return grid;
            case "NumericUpDown": return new NumericUpDown { Value = 5 };
            case "DomainUpDown":
                DomainUpDown domain = new();
                domain.Items.AddRange(new[] { "one", "two", "three" });
                domain.SelectedIndex = 1;
                return domain;
            case "DateTimePicker": return new DateTimePicker();
            case "MonthCalendar": return new MonthCalendar();
            case "TrackBar": return new TrackBar { Value = 5 };
            case "VerticalTrackBar": return new TrackBar { Value = 5, Orientation = Orientation.Vertical };
            case "HScrollBar": return new HScrollBar { TabStop = true, Value = 50 };
            case "VScrollBar": return new VScrollBar { TabStop = true, Value = 50 };
            case "TabControl":
                TabControl tabs = new();
                tabs.TabPages.Add("one");
                tabs.TabPages.Add("two");
                return tabs;
            case "ComboBox" or "DropDownList" or "SimpleComboBox":
                ComboBox combo = new()
                {
                    DropDownStyle = kind == "ComboBox" ? ComboBoxStyle.DropDown : kind == "DropDownList" ? ComboBoxStyle.DropDownList : ComboBoxStyle.Simple
                };
                combo.Items.AddRange(["one", "two", "three"]);
                combo.SelectedIndex = 1;
                return combo;
            case "PropertyGrid": return new PropertyGrid { SelectedObject = new Button(), Size = new(300, 300) };
            case "Button": return new Button { Text = "Button" };
            case "CheckBox": return new CheckBox { Text = "Check" };
            default: return new LinkLabel { Text = "Link" };
        }

        static ListBox Fill(ListBox list)
        {
            list.Items.AddRange(["one", "two", "three"]);
            list.SelectedIndex = 1;
            return list;
        }
    }
}
