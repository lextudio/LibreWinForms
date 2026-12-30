// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PropertyGridEditsByDropDownKeyboardAndMouse()
    {
        // The text service of the new process knows where the characters are.
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false, ClientSize = new Size(400, 480) };
        using Button target = new() { Text = "before" };
        using PropertyGrid grid = new() { Dock = DockStyle.Fill, SelectedObject = target };
        owner.Controls.Add(grid);
        owner.Show();
        platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
        Control view = grid.Controls.Cast<Control>().First(c => c.GetType().Name == "PropertyGridView");
        Type type = view.GetType();

        // The pointer moves over the names, which changes the tool tip.
        for (int y = 5; y < 100; y += 10)
        {
            SendPointer(platform, owner, LibreInputEventKind.PointerMove, InForm(owner, view, new Point(30, y)));
        }

        // A drop-down waits in a nested loop until the choice is made in it.
        Select("FlatStyle");
        ListBox list = Get<ListBox>("DropDownListBox");
        Form? holder = null;
        platform.Post(() =>
        {
            holder = list.FindForm();
            Assert.True(holder is { Visible: true } && holder != owner);
            // A desktop gives the new window the focus; it stays open then.
            platform.SendFormInput(holder, LibreInputEventKind.FocusGained);
            Assert.Equal(["Flat", "Popup", "Standard", "System"], list.Items.Cast<string>().Order());
            int index = list.Items.IndexOf("Popup");
            Point point = holder.PointToClient(list.PointToScreen(list.GetItemRectangle(index).Location + new Size(3, 3)));
            SendPointer(platform, holder, LibreInputEventKind.PointerDown, point);
            SendPointer(platform, holder, LibreInputEventKind.PointerUp, point);
        });
        PopUp();
        Assert.Equal(FlatStyle.Popup, target.FlatStyle);
        Assert.False(holder!.Visible);

        // It closes without a choice when another window becomes active.
        platform.Post(() =>
        {
            platform.SendFormInput(holder, LibreInputEventKind.FocusGained);
            Assert.True(holder.Visible);
            platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
        });
        PopUp();
        Assert.False(holder.Visible);
        Assert.Equal(FlatStyle.Popup, target.FlatStyle);

        Select("Text");
        TextBox edit = Get<TextBox>("EditTextBox");
        edit.Focus();
        edit.Text = "after";
        SendDropdownKey(platform, owner, LibreKey.Enter);
        Assert.Equal("after", target.Text);
        SendDropdownKey(platform, owner, LibreKey.Tab);

        // A click on a value puts the caret there, and a wrong value is refused.
        Select("TabIndex");
        Rectangle row = (Rectangle)type.GetMethod("GetRectangle", [typeof(int), typeof(int)])!.Invoke(view,
            [type.GetField("_selectedRow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view), 2])!;
        Select("Text");
        Point value = InForm(owner, view, row.Location + new Size(20, 5));
        SendPointer(platform, owner, LibreInputEventKind.PointerDown, value);
        SendPointer(platform, owner, LibreInputEventKind.PointerUp, value);
        Assert.Equal("TabIndex", grid.SelectedGridItem!.Label);
        Assert.True(edit.Focused);
        // The view invalidates the edit box while it paints: that must not make the window paint again, without an end.
        int paints = 0;
        owner.Paint += (_, _) => paints++;
        owner.Invalidate(invalidateChildren: true);
        owner.Update();
        owner.Update();
        Assert.Equal(1, paints);
        SendPointer(platform, owner, LibreInputEventKind.PointerMove, new Point(2, 2));
        SendDropdownText(platform, owner, "1");
        Assert.Equal("01", edit.Text); // The click was behind the only character.
        edit.Text = "7";
        SendDropdownKey(platform, owner, LibreKey.Enter);
        Assert.Equal(7, target.TabIndex);

        void Select(string name)
        {
            GridItem item = grid.SelectedGridItem!;
            while (item.Parent is not null)
            {
                item = item.Parent;
            }

            grid.SelectedGridItem = item.GridItems.Cast<GridItem>().SelectMany(c => c.GridItems.Cast<GridItem>()).First(i => i.Label == name);
        }

        void PopUp() => type.GetMethod("PopupEditor")!.Invoke(view, [type.GetField("_selectedRow", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)]);

        TControl Get<TControl>(string name) => (TControl)type.GetProperty(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)!.GetValue(view)!;
    }

    [Fact]
    public void SelectingAnItemOfAPropertyGridFromCodeOpensItsEditBox()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false, ClientSize = new Size(400, 480) };
        using Button target = new() { Text = "before" };
        using PropertyGrid grid = new() { Bounds = new(0, 40, 400, 440), SelectedObject = target };
        using Button other = new() { Bounds = new(0, 0, 100, 30) };
        owner.Controls.AddRange([other, grid]);
        owner.Show();
        platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
        grid.Focus();
        other.Focus();
        Assert.True(other.Focused);
        GridItem root = grid.SelectedGridItem!;
        while (root.Parent is not null)
            root = root.Parent;

        Assert.True(root.GridItems.Cast<GridItem>().SelectMany(c => c.GridItems.Cast<GridItem>()).First(i => i.Label == "Text").Select());

        Control view = grid.Controls.Cast<Control>().First(c => c.GetType().Name == "PropertyGridView");
        TextBox edit = view.Controls.OfType<TextBox>().Single();
        Assert.True(edit.Visible);
        Assert.Equal("before", edit.Text);
        Assert.False(other.Focused);
    }
}
