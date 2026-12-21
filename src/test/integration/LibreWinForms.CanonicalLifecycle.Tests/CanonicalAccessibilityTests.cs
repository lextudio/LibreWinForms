// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    public static TheoryData<Type> AccessibleControlTypes => new(
        typeof(Control).Assembly.GetExportedTypes().Where(static type => typeof(Control).IsAssignableFrom(type)
            && !type.IsAbstract && !type.ContainsGenericParameters
            && !typeof(Form).IsAssignableFrom(type) && !typeof(ToolStripDropDown).IsAssignableFrom(type)
            // WebBrowser is a Windows component, the obsolete types cannot be constructed anywhere.
            && type.GetConstructor(Type.EmptyTypes) is not null
            && type.GetCustomAttribute<ObsoleteAttribute>() is null
            && !typeof(WebBrowserBase).IsAssignableFrom(type)
            // These live only in their owner.
            && type != typeof(TabPage) && !typeof(IDataGridViewEditingControl).IsAssignableFrom(type)
            // These cannot be created off Windows yet, with or without accessibility.
            && !s_unavailableControls.Contains(type)));

    private static readonly Type[] s_unavailableControls =
        [typeof(TrackBar), typeof(DateTimePicker), typeof(MonthCalendar), typeof(CheckedListBox), typeof(RichTextBox)];

    [Theory]
    [MemberData(nameof(AccessibleControlTypes))]
    public void PortableAccessibility_EveryControlAnswersEveryQuestion(Type type)
    {
        RunAccessible(() => (Control)Activator.CreateInstance(type)!, (_, form, control) =>
        {
            control.MinimumSize = new Size(120, 60);
            Fill(control);
            AccessibleObject accessible = control.AccessibilityObject;
            Assert.NotEqual(AccessibleRole.Window, accessible.Role);
            Assert.True(accessible.Bounds is { Width: > 0, Height: > 0 }, accessible.Bounds.ToString());
            Assert.NotNull(accessible.Parent);
            Assert.True(Ask(accessible, depth: 0) >= 1);

            // The object stays in use while the control works on.
            control.Text = "Changed";
            control.Focus();
            control.Enabled = false;
            Assert.NotNull(accessible.State.ToString());
            control.Enabled = true;
            control.Visible = false;
            form.Controls.Remove(control);
        });
    }

    [Fact]
    public void PortableAccessibility_DescribesPlainControls()
    {
        RunAccessible(static () => new Button { Text = "&Save", Bounds = new(20, 30, 90, 24) }, (_, form, button) =>
        {
            int clicks = 0;
            button.Click += (_, _) => clicks++;
            AccessibleObject accessible = button.AccessibilityObject;
            Assert.Equal("Save", accessible.Name);
            Assert.Equal(AccessibleRole.PushButton, accessible.Role);
            Assert.Equal("Alt+s", accessible.KeyboardShortcut, ignoreCase: true);
            Assert.Equal(form.RectangleToScreen(button.Bounds), accessible.Bounds);
            Assert.True(accessible.State.HasFlag(AccessibleStates.Focusable));

            button.Focus();
            Assert.True(accessible.State.HasFlag(AccessibleStates.Focused));
            Assert.Same(accessible, form.AccessibilityObject.GetFocused());
            Point center = new(accessible.Bounds.X + 5, accessible.Bounds.Y + 5);
            Assert.Same(accessible, form.AccessibilityObject.HitTest(center.X, center.Y));

            accessible.DoDefaultAction();
            Assert.Equal(1, clicks);

            // The window of the control is between it and its parent, as on Windows.
            AccessibleObject window = accessible.Parent!;
            Assert.Equal(AccessibleRole.Window, window.Role);
            Assert.Same(form.AccessibilityObject, window.Parent);
            Assert.Same(accessible, window.Navigate(AccessibleNavigation.FirstChild));

            button.Enabled = false;
            Assert.True(accessible.State.HasFlag(AccessibleStates.Unavailable));
            button.Visible = false;
            Assert.True(accessible.State.HasFlag(AccessibleStates.Invisible));
        });
    }

    [Fact]
    public void PortableAccessibility_HidesPasswordsAndSetsText()
    {
        RunAccessible(static () => new TextBox { Text = "secret", UseSystemPasswordChar = true }, (_, _, text) =>
        {
            AccessibleObject accessible = text.AccessibilityObject;
            Assert.DoesNotContain("secret", accessible.Value ?? string.Empty);
            Assert.True(accessible.State.HasFlag(AccessibleStates.Protected));

            text.UseSystemPasswordChar = false;
            Assert.Equal("secret", accessible.Value);
            accessible.Value = "typed";
            Assert.Equal("typed", text.Text);
        });
    }

    [Fact]
    public void PortableAccessibility_SelectsItemsOfLists()
    {
        RunAccessible(static () => new ListBox { Size = new(150, 120) }, (_, _, list) =>
        {
            list.Items.AddRange(["One", "Two", "Three"]);
            AccessibleObject accessible = list.AccessibilityObject;
            Assert.Equal(AccessibleRole.List, accessible.Role);
            Assert.Equal(3, accessible.GetChildCount());
            AccessibleObject second = accessible.GetChild(1)!;
            Assert.Equal("Two", second.Name);
            Assert.Equal(AccessibleRole.ListItem, second.Role);
            Assert.Equal(list.RectangleToScreen(list.GetItemRectangle(1)).Location, second.Bounds.Location);

            second.Select(AccessibleSelection.TakeSelection | AccessibleSelection.TakeFocus);
            Assert.Equal(1, list.SelectedIndex);
            Assert.True(second.State.HasFlag(AccessibleStates.Selected));
            Assert.Same(second, accessible.GetSelected());
            Assert.True(list.Focused);
        });
    }

    [Fact]
    public void PortableAccessibility_DescribesTabsAndListViewItems()
    {
        RunAccessible(static () => new TabControl { Size = new(250, 150) }, (_, _, tabs) =>
        {
            tabs.TabPages.Add("First");
            tabs.TabPages.Add("Second");
            Assert.Equal(AccessibleRole.PageTabList, tabs.AccessibilityObject.Role);
            // The first child is the page that is shown.
            AccessibleObject second = tabs.AccessibilityObject.GetChild(2)!;
            Assert.Equal("Second", second.Name);
            Assert.Equal(AccessibleRole.PageTab, second.Role);
            Assert.Equal(tabs.RectangleToScreen(tabs.GetTabRect(1)), second.Bounds);
            Assert.False(second.State.HasFlag(AccessibleStates.Selected));
            second.DoDefaultAction();
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.True(second.State.HasFlag(AccessibleStates.Selected));
        });

        RunListView(View.Details, 3, (_, _, list) =>
        {
            AccessibleObject item = list.AccessibilityObject.GetChild(1)!;
            Assert.Equal("Row 1", item.Name);
            Assert.True(item.Bounds is { Width: > 0, Height: > 0 });
            item.Select(AccessibleSelection.TakeSelection);
            Assert.Equal([1], SelectedIndices(list));
            Assert.True(item.State.HasFlag(AccessibleStates.Selected));
        });
    }

    [Fact]
    public void PortableControls_WorkWithoutUser32()
    {
        // Each of these called USER32 or GDI.
        RunAccessible(static () => new Panel { Dock = DockStyle.Fill }, (platform, form, panel) =>
        {
            using GroupBox group = new() { Text = "Before", Bounds = new(5, 5, 200, 100) };
            using Button first = new() { Bounds = new(10, 110, 80, 24) };
            using RadioButton one = new() { Text = "One", TabStop = true, Bounds = new(10, 20, 80, 20) };
            using RadioButton two = new() { Text = "Two", Bounds = new(10, 45, 80, 20) };
            using NumericUpDown number = new() { Bounds = new(10, 140, 80, 24) };
            using StatusStrip status = new() { SizingGrip = true };
            using TabControl tabs = new() { Bounds = new(210, 5, 120, 100) };
            group.Controls.AddRange([one, two]);
            panel.Controls.AddRange([first, group, number, tabs, status]);

            group.Text = "After";
            Assert.Equal("After", group.Text);

            // The first page of a control that is already shown.
            tabs.TabPages.Add("Only");
            Assert.Equal(0, tabs.SelectedIndex);

            // Focus from the arrow keys or from code selects a radio button, Tab only moves to it.
            first.Focus();
            platform.SendInput(global::LibreWinForms.Platform.LibreInputEventKind.KeyDown, key: global::LibreWinForms.Platform.LibreKey.Tab);
            platform.SendInput(global::LibreWinForms.Platform.LibreInputEventKind.KeyUp, key: global::LibreWinForms.Platform.LibreKey.Tab);
            Assert.Equal("One", form.ActiveControl?.Text);
            Assert.False(one.Checked);
            two.Focus();
            Assert.True(two.Checked);

            using Bitmap bitmap = new(form.Width, form.Height);
            form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        });
    }

    private static void Fill(Control control)
    {
        switch (control)
        {
            case ListBox list:
                list.Items.AddRange(["One", "Two"]);
                list.SelectedIndex = 0;
                break;
            case ComboBox combo:
                combo.Items.AddRange(["One", "Two"]);
                combo.SelectedIndex = 0;
                break;
            case ListView list:
                list.Items.Add(new ListViewItem(["One", "Two"]) { Selected = true });
                break;
            case TreeView tree:
                tree.Nodes.Add("One").Nodes.Add("Child");
                tree.ExpandAll();
                break;
            case TabControl tabs:
                tabs.TabPages.Add("One");
                tabs.TabPages.Add("Two");
                break;
            case DataGridView grid:
                grid.Columns.Add("a", "A");
                grid.Rows.Add("One");
                break;
            case ToolStrip strip:
                strip.Items.AddRange([new ToolStripMenuItem("One"), new ToolStripButton("Two"), new ToolStripLabel("Three")]);
                break;
            case PropertyGrid grid:
                grid.SelectedObject = new Point(1, 2);
                break;
        }
    }

    /// <summary>Reads everything a client can ask an object and its children, and returns how many there were.</summary>
    private static int Ask(AccessibleObject accessible, int depth)
    {
        foreach (PropertyInfo property in typeof(AccessibleObject).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            property.GetValue(accessible);
        }

        accessible.GetHelpTopic(out _);
        accessible.GetFocused();
        accessible.GetSelected();
        accessible.HitTest(accessible.Bounds.X + 1, accessible.Bounds.Y + 1);
        accessible.RaiseAutomationNotification(System.Windows.Forms.Automation.AutomationNotificationKind.Other,
            System.Windows.Forms.Automation.AutomationNotificationProcessing.All, "text");
        foreach (AccessibleNavigation direction in Enum.GetValues<AccessibleNavigation>())
        {
            accessible.Navigate(direction);
        }

        int count = 1;
        for (int i = 0; depth < 4 && i < Math.Min(accessible.GetChildCount(), 20); i++)
        {
            if (accessible.GetChild(i) is { } child)
            {
                count += Ask(child, depth + 1);
            }
        }

        return count;
    }

    private static void RunAccessible<T>(Func<T> create, Action<HeadlessPlatform, Form, T> action) where T : Control
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(360, 260), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
        using T control = create();
        form.Controls.Add(control);
        form.Show();
        platform.SendInput(global::LibreWinForms.Platform.LibreInputEventKind.FocusGained);
        action(platform, form, control);
    }
}
