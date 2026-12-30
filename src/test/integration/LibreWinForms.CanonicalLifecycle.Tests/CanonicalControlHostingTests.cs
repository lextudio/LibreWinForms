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
    public void ControlHosting_PaintingAPropertyGridWithASelectedRowAsksForNoOtherPainting()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(300, 300) };
        using PropertyGrid grid = new() { Size = new Size(300, 300), SelectedObject = new Point(3, 4) };
        root.Controls.Add(grid);
        root.CreateControl();
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.FocusGained, 0, default, default, null, default, default, default));
        Control view = grid.Controls.Cast<Control>().Single(control => control.GetType().Name == "PropertyGridView");
        LibrePoint row = new(view.Left + view.Width / 4, view.Top + 30);
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.PointerDown, 0, default, default, null, row, default, LibrePointerButton.Primary));
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.PointerUp, 0, default, default, null, row, default, LibrePointerButton.Primary));
        view.Controls.Cast<Control>().Any(control => control is TextBox { Visible: true }).Should().BeTrue("the click opens the edit box");
        using Bitmap surface = new(300, 300);
        using Graphics graphics = Graphics.FromImage(surface);
        LibreControlHosting.Paint(root, graphics, new Rectangle(0, 0, 300, 300));

        int calls = 0;
        LibreControlHosting.SetInvalidated(root, () => calls++);
        LibreControlHosting.Paint(root, graphics, new Rectangle(0, 0, 300, 300));
        calls.Should().Be(0);

        // Outside a painting, and for a control that is painted already, the host still hears of it.
        grid.Invalidate();
        calls.Should().Be(1);
        root.Paint += (_, _) => root.Invalidate();
        LibreControlHosting.Paint(root, graphics, new Rectangle(0, 0, 300, 300));
        calls.Should().Be(2);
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

    [Fact]
    public void ControlHosting_ShowsMenusInWindowsOfTheHost()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(200, 200) };
        using ContextMenuStrip menu = new();
        using Panel panel = new() { Bounds = new Rectangle(20, 30, 100, 100), ContextMenuStrip = menu };
        ToolStripMenuItem more = new("More");
        ToolStripMenuItem child = new("Child");
        int clicks = 0;
        child.Click += (_, _) => clicks++;
        more.DropDownItems.Add(child);
        menu.Items.Add("Open");
        menu.Items.Add(more);
        root.Controls.Add(panel);
        root.CreateControl();
        TestControlHost host = new();
        LibreControlHosting.SetHost(root, host);
        Send(LibreInputEventKind.FocusGained);
        panel.PointToScreen(Point.Empty).Should().Be(new Point(1020, 530));

        RightClick();
        menu.Visible.Should().BeTrue();
        menu.SourceControl.Should().BeSameAs(panel);
        menu.Location.Should().Be(new Point(1030, 540));
        host.Popups.Should().Equal(menu);

        // The keyboard stays with the host, which hands every key to the menu.
        Key(LibreKey.Down);
        Key(LibreKey.Down);
        more.Selected.Should().BeTrue();
        Key(LibreKey.Right);
        more.DropDown.Visible.Should().BeTrue();
        host.Popups.Should().Equal(menu, more.DropDown);
        using ToolTip tip = new();
        ((Action)(() => tip.Show("Tip", more.DropDown))).Should().NotThrow("it is not shown for a hosted tree or its menus");
        ((Action)(() => tip.Show("Tip", panel))).Should().NotThrow();
        more.DropDown.Right.Should().BeLessThanOrEqualTo(host.GetWorkArea(default).Width);
        Key(LibreKey.Enter);
        clicks.Should().Be(1);
        menu.Visible.Should().BeFalse();

        RightClick();
        Send(LibreInputEventKind.PointerDown, new LibrePoint(150, 150), LibrePointerButton.Primary);
        menu.Visible.Should().BeFalse("something else in the tree was clicked");
        Send(LibreInputEventKind.PointerUp, new LibrePoint(150, 150), LibrePointerButton.Primary);

        RightClick();
        LibreControlHosting.CloseMenus(root);
        menu.Visible.Should().BeFalse("the window of the host was left");

        // The same menu over a form is in a window of the platform again.
        int lent = host.Popups.Count;
        using Form form = new() { ShowIcon = false };
        form.Show();
        menu.Show(form, Point.Empty);
        menu.Visible.Should().BeTrue();
        host.Popups.Should().HaveCount(lent);
        menu.Close();

        void RightClick()
        {
            Send(LibreInputEventKind.PointerDown, new LibrePoint(30, 40), LibrePointerButton.Secondary);
            Send(LibreInputEventKind.PointerUp, new LibrePoint(30, 40), LibrePointerButton.Secondary);
        }

        void Key(LibreKey key)
        {
            LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyDown, 0, default, key, null, default, default, default))
                .Should().BeTrue(key.ToString());
            LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyUp, 0, default, key, null, default, default, default));
        }

        void Send(LibreInputEventKind kind, LibrePoint position = default, LibrePointerButton button = default)
            => LibreControlHosting.DispatchInput(root, new(kind, 0, default, default, null, position, default, button));
    }

    [Theory]
    [InlineData(ComboBoxStyle.DropDown)]
    [InlineData(ComboBoxStyle.DropDownList)]
    public void ControlHosting_ShowsTheListOfAComboBoxInAWindowOfTheHost(ComboBoxStyle style)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(200, 200) };
        using ComboBox combo = new() { Bounds = new Rectangle(20, 30, 100, 23), DropDownStyle = style };
        combo.Items.AddRange(["one", "two"]);
        root.Controls.Add(combo);
        root.CreateControl();
        TestControlHost host = new();
        LibreControlHosting.SetHost(root, host);
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.FocusGained, 0, default, default, null, default, default, default));
        combo.Focus();
        combo.DroppedDown = true;
        combo.DroppedDown.Should().BeTrue();
        host.Popups.Should().ContainSingle();
        Key(LibreKey.Down);
        Key(LibreKey.Down);
        Key(LibreKey.Enter);
        combo.DroppedDown.Should().BeFalse();
        combo.Text.Should().Be("two");
        if (style == ComboBoxStyle.DropDown)
            combo.SelectionLength.Should().Be(3, "typing replaces the chosen item");

        void Key(LibreKey key)
        {
            LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyDown, 0, default, key, null, default, default, default));
            LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyUp, 0, default, key, null, default, default, default));
        }
    }

    [Fact]
    public void ControlHosting_ShowsTheCalendarOfADateTimePickerInAWindowOfTheHost()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(300, 200) };
        using DateTimePicker picker = new() { Bounds = new Rectangle(20, 30, 200, 23) };
        root.Controls.Add(picker);
        root.CreateControl();
        TestControlHost host = new();
        LibreControlHosting.SetHost(root, host);
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.FocusGained, 0, default, default, null, default, default, default));
        picker.Focus();
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.KeyDown, 0, default, LibreKey.F4, null, default, default, default));
        host.Popups.Should().ContainSingle();
    }

    [Fact]
    public void ControlHosting_AsksTheHostForTheKeyboardWhenAControlTakesTheFocusFromCode()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ContainerControl root = new() { Size = new Size(300, 300) };
        using PropertyGrid grid = new() { Bounds = new Rectangle(0, 0, 300, 250), SelectedObject = new Button { Text = "b" } };
        using TextBox text = new() { Bounds = new Rectangle(0, 260, 100, 20) };
        root.Controls.AddRange(grid, text);
        root.CreateControl();
        TestControlHost host = new();
        LibreControlHosting.SetHost(root, host);
        host.FocusRequested = () => LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.FocusGained, 0, default, default, null, default, default, default));

        text.Focus().Should().BeTrue();
        host.FocusRequests.Should().Be(1);
        text.Focus().Should().BeTrue();
        host.FocusRequests.Should().Be(1, "the tree has the keyboard already");

        Control view = grid.Controls.Cast<Control>().First(c => c.GetType().Name == "PropertyGridView");
        view.Focus(); // A grid that never had the keyboard does not take it for a selection.
        LibreControlHosting.DispatchInput(root, new(LibreInputEventKind.FocusLost, 0, default, default, null, default, default, default));
        GridItem item = grid.SelectedGridItem!;
        while (item.Parent is not null)
            item = item.Parent;
        item.GridItems.Cast<GridItem>().SelectMany(c => c.GridItems.Cast<GridItem>()).First(i => i.Label == "Text").Select().Should().BeTrue();
        host.FocusRequests.Should().Be(2);
        view.Controls.OfType<TextBox>().Single().Visible.Should().BeTrue("the edit box is there, as with Microsoft's");
    }

    private sealed class TestControlHost : ILibreControlHost
    {
        internal Action? FocusRequested { get; set; }

        internal int FocusRequests { get; private set; }

        public void RequestFocus()
        {
            FocusRequests++;
            FocusRequested?.Invoke();
        }

        internal List<Control> Popups { get; } = [];

        public LibrePoint ScreenOrigin => new(1000, 500);

        public LibreRectangle GetWorkArea(LibreRectangle bounds) => new(0, 0, 1150, 900);

        public ILibreWindow CreatePopup(Control popup, in LibreWindowCreateOptions options, ILibreWindowEvents events)
        {
            Popups.Add(popup);
            return LibrePlatform.Current.Windows.Create(options, events);
        }
    }
}
