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
    [InlineData("mouse", "MenuActivate,Opening,Opened,Closed,MenuDeactivate")]
    [InlineData("key", "Opening,MenuActivate,Opened,Closed,MenuDeactivate")]
    [InlineData("program", "Opening,MenuActivate,Opened,Closed,MenuDeactivate")]
    public void MenuStripRaisesMenuActivateBeforeItsMenuIsOpenAndMenuDeactivateOnceAtTheEnd(string way, string expected)
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            editor.Top = 60;
            using MenuStrip bar = new();
            ToolStripMenuItem item = new("&Menu");
            item.DropDownItems.Add("Command");
            bar.Items.Add(item);
            owner.Controls.Add(bar);
            owner.MainMenuStrip = bar;
            List<string> events = [];
            bool cancel = false;
            bar.MenuActivate += (_, _) => events.Add("MenuActivate");
            bar.MenuDeactivate += (_, _) => events.Add("MenuDeactivate");
            item.DropDown.Opening += (_, e) => { events.Add("Opening"); e.Cancel = cancel; };
            item.DropDown.Opened += (_, _) => events.Add("Opened");
            item.DropDown.Closed += (_, _) => events.Add("Closed");
            Point onItem = owner.PointToClient(bar.PointToScreen(new Point(item.Bounds.X + 4, item.Bounds.Y + 4)));
            for (int i = 0; i < 2; i++)
            {
                events.Clear();
                Open();
                item.DropDown.Visible.Should().BeTrue();
                if (way == "program")
                    item.HideDropDown();
                else
                    SendOutsideMenuPointer(platform, owner, owner.PointToClient(editor.PointToScreen(new Point(2, 2))));
                string.Join(",", events).Should().Be(expected);
            }

            // An opening that the program cancels leaves the keys with the focused control.
            events.Clear();
            cancel = true;
            Open();
            item.DropDown.Visible.Should().BeFalse();
            string.Join(",", events).Should().Be(way == "mouse" ? "MenuActivate,Opening,MenuDeactivate" : "Opening");
            SendDropdownText(platform, owner, "x");
            editor.Text.Should().Be("x");

            void Open()
            {
                if (way == "mouse")
                    SendOutsideMenuPointer(platform, owner, onItem);
                else if (way == "key")
                    SendNativeCharacter(platform, owner, "m", system: true, LibreInputModifiers.Alt);
                else
                    item.ShowDropDown();
            }
        });
    }

    // The expected lines are the log of Microsoft's Windows Forms (.NET 11) for the same steps.
    [Theory]
    [InlineData("mouse: File, Open", "MenuActivate|F opening|F Opening|F opened|F Closing ItemClicked|MenuDeactivate|F closed|F Closed ItemClicked|Click Open")]
    [InlineData("mouse: File, File", "MenuActivate|F opening|F Opening|F opened|F Closing AppClicked|F closed|F Closed AppClicked|MenuDeactivate")]
    [InlineData("mouse: File, form", "MenuActivate|F opening|F Opening|F opened|F Closing AppClicked|F closed|F Closed AppClicked|MenuDeactivate")]
    [InlineData("mouse: File, over Edit, form", "MenuActivate|F opening|F Opening|F opened|F Closing AppFocusChange|F closed|F Closed AppFocusChange"
        + "|E opening|E Opening|E opened|E Closing AppClicked|E closed|E Closed AppClicked|MenuDeactivate")]
    [InlineData("keys: Escape Escape", "F opening|F Opening|MenuActivate|F opened|F Closing Keyboard|F closed|F Closed Keyboard|MenuDeactivate")]
    [InlineData("keys: Right Enter", "F opening|F Opening|MenuActivate|F opened|F Closing Keyboard|F closed|F Closed Keyboard"
        + "|E opening|E Opening|E opened|E Closing ItemClicked|MenuDeactivate|E closed|E Closed ItemClicked|Click Cut")]
    public void MenuStripRaisesTheEventsOfMicrosofts(string way, string expected)
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            editor.Top = 60;
            using MenuStrip bar = new();
            List<string> events = [];
            ToolStripMenuItem Add(string text, string command)
            {
                ToolStripMenuItem top = new("&" + text);
                string name = text[..1];
                top.DropDownItems.Add(command).Click += (_, _) => events.Add("Click " + command);
                top.DropDownOpening += (_, _) => events.Add(name + " opening");
                top.DropDownOpened += (_, _) => events.Add(name + " opened");
                top.DropDownClosed += (_, _) => events.Add(name + " closed");
                top.DropDown.Opening += (_, _) => events.Add(name + " Opening");
                top.DropDown.Closing += (_, e) => events.Add($"{name} Closing {e.CloseReason}");
                top.DropDown.Closed += (_, e) => events.Add($"{name} Closed {e.CloseReason}");
                bar.Items.Add(top);
                return top;
            }

            ToolStripMenuItem file = Add("File", "Open");
            ToolStripMenuItem edit = Add("Edit", "Cut");
            owner.Controls.Add(bar);
            owner.MainMenuStrip = bar;
            bar.MenuActivate += (_, _) => events.Add("MenuActivate");
            bar.MenuDeactivate += (_, _) => events.Add("MenuDeactivate");
            Point On(ToolStripItem item) => owner.PointToClient(bar.PointToScreen(new Point(item.Bounds.X + 4, item.Bounds.Y + 4)));
            if (way.StartsWith("keys", StringComparison.Ordinal))
            {
                SendNativeCharacter(platform, owner, "f", system: true, LibreInputModifiers.Alt);
                foreach (string key in way.Split(' ')[1..])
                    SendDropdownKey(platform, owner, Enum.Parse<LibreKey>(key));
            }
            else
            {
                SendOutsideMenuPointer(platform, owner, On(file));
                if (way.EndsWith("Open", StringComparison.Ordinal))
                {
                    Rectangle row = file.DropDownItems[0].Bounds;
                    SendEditableComboPointer(platform, file.DropDown, new Point(row.X + row.Width / 2, row.Y + row.Height / 2));
                }
                else if (way.EndsWith("File", StringComparison.Ordinal))
                {
                    SendOutsideMenuPointer(platform, owner, On(file));
                }
                else
                {
                    if (way.Contains("over"))
                    {
                        Point next = On(edit);
                        platform.SendControlInput(owner, new LibreInputEvent(LibreInputEventKind.PointerMove, 3, LibreInputModifiers.None,
                            LibreKey.Unknown, null, new LibrePoint(next.X, next.Y), default, LibrePointerButton.None));
                        platform.FireTimers();
                    }

                    SendOutsideMenuPointer(platform, owner, owner.PointToClient(editor.PointToScreen(new Point(2, 2))));
                }
            }

            string.Join('|', events).Should().Be(expected);
        });
    }

    [Fact]
    public void MenuStripStaysActiveWhileThePointerGoesFromOneOpenMenuToTheNext()
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            using MenuStrip bar = new();
            ToolStripMenuItem first = new("First");
            ToolStripMenuItem second = new("Second");
            first.DropDownItems.Add("First command");
            second.DropDownItems.Add("Second command");
            bar.Items.AddRange([first, second]);
            owner.Controls.Add(bar);
            owner.MainMenuStrip = bar;
            List<string> events = [];
            bar.MenuActivate += (_, _) => events.Add("MenuActivate");
            bar.MenuDeactivate += (_, _) => events.Add("MenuDeactivate");
            Point On(ToolStripItem item) => owner.PointToClient(bar.PointToScreen(new Point(item.Bounds.X + 4, item.Bounds.Y + 4)));
            SendOutsideMenuPointer(platform, owner, On(first));
            first.DropDown.Visible.Should().BeTrue();
            Point next = On(second);
            platform.SendControlInput(owner, new LibreInputEvent(LibreInputEventKind.PointerMove, 3, LibreInputModifiers.None,
                LibreKey.Unknown, null, new LibrePoint(next.X, next.Y), default, LibrePointerButton.None));
            platform.FireTimers();
            first.DropDown.Visible.Should().BeFalse();
            second.DropDown.Visible.Should().BeTrue();
            events.Should().Equal("MenuActivate");
            SendDropdownKey(platform, owner, LibreKey.Escape);
            SendDropdownKey(platform, owner, LibreKey.Escape);
            events.Should().Equal("MenuActivate", "MenuDeactivate");
        });
    }

    [Fact]
    public void MenuStripContinuationEndsOnOutsideEditorPointerWithoutEatingInput()
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            editor.Top = 60;
            using MenuStrip bar = new();
            ToolStripMenuItem item = new("Menu");
            item.DropDownItems.Add("Command");
            bar.Items.Add(item);
            owner.Controls.Add(bar);
            owner.MainMenuStrip = bar;
            int deactivated = 0;
            bar.MenuDeactivate += (_, _) => deactivated++;
            item.ShowDropDown();
            SendDropdownKey(platform, owner, LibreKey.Escape);
            item.DropDown.Visible.Should().BeFalse();
            item.Selected.Should().BeTrue();
            int pressed = 0;
            editor.MouseDown += (_, _) => pressed++;
            Point point = owner.PointToClient(editor.PointToScreen(new Point(2, 2)));
            bar.ClientRectangle.Contains(bar.PointToClient(owner.PointToScreen(point))).Should().BeFalse();
            SendOutsideMenuPointer(platform, owner, point);
            pressed.Should().Be(1);
            deactivated.Should().Be(1);
            item.Selected.Should().BeFalse();
            SendDropdownText(platform, owner, "x");
            editor.Text.Should().Be("x");
            editor.Focused.Should().BeTrue();
        });
    }

    [Fact]
    public void MenuStripContinuationRetainsInsideClientPointerAndSubsequentNavigation()
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            editor.Top = 60;
            using MenuStrip bar = new();
            ToolStripMenuItem item = new("Menu");
            item.DropDownItems.Add("Command");
            bar.Items.Add(item);
            owner.Controls.Add(bar);
            owner.MainMenuStrip = bar;
            int deactivated = 0;
            bar.MenuDeactivate += (_, _) => deactivated++;
            item.ShowDropDown();
            SendDropdownKey(platform, owner, LibreKey.Escape);
            Point inside = new(bar.ClientSize.Width - 2, bar.ClientSize.Height / 2);
            bar.ClientRectangle.Contains(inside).Should().BeTrue();
            item.Bounds.Contains(inside).Should().BeFalse();
            Point point = owner.PointToClient(bar.PointToScreen(inside));
            SendOutsideMenuPointer(platform, owner, point);
            deactivated.Should().Be(0);
            item.Selected.Should().BeTrue();
            SendDropdownKey(platform, owner, LibreKey.Down);
            item.DropDown.Visible.Should().BeTrue();
            editor.Text.Should().BeEmpty();
        });
    }

    [Fact]
    public void MenuStripOutsidePointerCannotRetireAContinuationReplacedByClosedCallback()
    {
        RunDropdownKeyboard((platform, owner, editor) =>
        {
            editor.Top = 60;
            using MenuStrip bar = new();
            using MenuStrip replacement = new() { Dock = DockStyle.Bottom };
            ToolStripMenuItem item = new("Menu");
            ToolStripMenuItem replacementItem = new("&Replacement");
            item.DropDownItems.Add("Command");
            replacementItem.DropDownItems.Add("Replacement command");
            bar.Items.Add(item);
            replacement.Items.Add(replacementItem);
            owner.Controls.Add(bar);
            owner.Controls.Add(replacement);
            owner.MainMenuStrip = bar;
            item.ShowDropDown();
            SendDropdownKey(platform, owner, LibreKey.Escape);
            SendDropdownKey(platform, owner, LibreKey.Down);
            item.DropDown.Visible.Should().BeTrue();
            int replacementDeactivated = 0;
            replacement.MenuDeactivate += (_, _) => replacementDeactivated++;
            item.DropDown.Closed += (_, _) =>
            {
                replacementItem.ShowDropDown();
                SendDropdownKey(platform, owner, LibreKey.Escape);
            };
            int pressed = 0;
            editor.MouseDown += (_, _) => pressed++;
            Point point = owner.PointToClient(editor.PointToScreen(new Point(2, 2)));
            SendOutsideMenuPointer(platform, owner, point);
            pressed.Should().Be(1);
            replacementDeactivated.Should().Be(0);
            replacementItem.Selected.Should().BeTrue();
            SendDropdownText(platform, owner, "r");
            replacementItem.DropDown.Visible.Should().BeTrue();
            editor.Text.Should().BeEmpty("the callback's new continuation is not the outside press's retired lease");
        });
    }
}
