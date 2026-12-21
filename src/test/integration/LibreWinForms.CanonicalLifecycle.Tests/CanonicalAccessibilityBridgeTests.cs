// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.ProGPU;
using ProGPU.Backend;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    /// <summary>A client of the window: the native bridge without AppKit.</summary>
    private sealed class AccessibilityClient : IDisposable
    {
        internal AccessibilityClient(HeadlessPlatform platform)
        {
            Source = Assert.IsAssignableFrom<ICocoaAccessibilitySource>(platform.LastWindowEvents);
            Source.SetNotificationSink((id, notification) => Notifications.Add((id, notification)));
        }

        internal ICocoaAccessibilitySource Source { get; }

        internal List<(string Id, CocoaAccessibilityNotification Notification)> Notifications { get; } = [];

        internal IReadOnlyList<CocoaAccessibilityNode> Read()
        {
            IReadOnlyList<CocoaAccessibilityNode> nodes = Source.CreateNodes();
            Assert.Equal(nodes.Count, nodes.Select(static node => node.Id).Distinct().Count());
            HashSet<string> known = [];
            foreach (CocoaAccessibilityNode node in nodes)
            {
                Assert.True(node.ParentId is null || known.Contains(node.ParentId), "A parent comes before its children.");
                Assert.True(node.Frame is { Width: > 0, Height: > 0 });
                known.Add(node.Id);
            }

            Assert.True(nodes.Count(static node => node.IsFocused) <= 1);
            return nodes;
        }

        internal CocoaAccessibilityNode Find(CocoaAccessibilityRole role, string? label = null)
            => Assert.Single(Read(), node => node.Role == role && (label is null || node.Label == label));

        internal CocoaAccessibilityNode Get(string id) => Assert.Single(Read(), node => node.Id == id);

        public void Dispose() => Source.SetNotificationSink(null);
    }

    // The paints that were asked for are in the same queue.
    private static void RunPosted(HeadlessPlatform platform)
    {
        for (int i = 0; i < 50; i++)
        {
            platform.PumpOnce();
        }
    }

    [Theory]
    [MemberData(nameof(AccessibleControlTypes))]
    public void PortableAccessibilityBridge_PublishesEveryControl(Type type)
    {
        RunAccessible(() => (Control)Activator.CreateInstance(type)!, (platform, form, control) =>
        {
            Fill(control);
            if (control.Width == 0 || control.Height == 0)
            {
                control.Size = new Size(200, 100);
            }

            using AccessibilityClient client = new(platform);
            IReadOnlyList<CocoaAccessibilityNode> nodes = client.Read();
            foreach (CocoaAccessibilityNode node in nodes)
            {
                // None of these may fail, whatever the element is.
                client.Source.TryBringIntoView(node.Id);
                client.Source.TryRequestFocus(node.Id);
                client.Source.TrySetSelected(node.Id, selected: true);
                client.Source.TryIncrement(node.Id);
                client.Source.TryDecrement(node.Id);
                client.Source.TrySetExpanded(node.Id, expanded: true);
            }

            RunPosted(platform);
            client.Read();
        });
    }

    [Fact]
    public void PortableAccessibilityBridge_ControlsAndActions()
    {
        RunAccessible(static () => new Panel { Dock = DockStyle.Fill }, (platform, form, panel) =>
        {
            using Button button = new() { Text = "&Save", Bounds = new(10, 10, 80, 24) };
            using CheckBox check = new() { Text = "Agree", Bounds = new(10, 40, 80, 20) };
            using TextBox text = new() { AccessibleName = "Name", Text = "Ann", Bounds = new(100, 10, 100, 24) };
            using TextBox secret = new() { AccessibleName = "Secret", Text = "hidden", UseSystemPasswordChar = true, Bounds = new(100, 40, 100, 24) };
            using ComboBox choice = new() { AccessibleName = "Color", DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new(100, 70, 100, 24) };
            using ComboBox editable = new() { AccessibleName = "City", Bounds = new(100, 100, 100, 24) };
            using NumericUpDown number = new() { AccessibleName = "Count", Value = 5, Bounds = new(100, 130, 100, 24) };
            using GroupBox group = new() { Text = "Options", Bounds = new(210, 10, 120, 80) };
            using RadioButton radio = new() { Text = "Fast", Bounds = new(10, 20, 80, 20) };
            using Button disabled = new() { Text = "Never", Enabled = false, Bounds = new(10, 70, 80, 24) };
            choice.Items.AddRange(["Red", "Green"]);
            choice.SelectedIndex = 0;
            group.Controls.Add(radio);
            panel.Controls.AddRange([button, check, text, secret, choice, editable, number, group, disabled]);
            int clicks = 0;
            button.Click += (_, _) => clicks++;
            disabled.Click += (_, _) => clicks++;
            text.Focus();

            using AccessibilityClient client = new(platform);
            // A panel only arranges the controls.
            Assert.DoesNotContain(client.Read(), static node => node.Role == CocoaAccessibilityRole.Group && node.Label is null);

            CocoaAccessibilityNode save = client.Find(CocoaAccessibilityRole.Button, "Save");
            Assert.Null(save.ParentId);
            Assert.Equal(new CocoaAccessibilityFrame(10, 10, 80, 24), save.Frame);
            Assert.True(client.Source.PerformPress(save.Id));
            // Not inside the call of the client, which a dialog of the handler would block.
            Assert.Equal(0, clicks);
            RunPosted(platform);
            Assert.Equal(1, clicks);

            CocoaAccessibilityNode never = client.Find(CocoaAccessibilityRole.Button, "Never");
            Assert.False(never.Enabled);
            Assert.False(client.Source.PerformPress(never.Id));
            RunPosted(platform);
            Assert.Equal(1, clicks);

            CocoaAccessibilityNode agree = client.Find(CocoaAccessibilityRole.CheckBox, "Agree");
            Assert.Equal("off", agree.Value);
            Assert.True(client.Source.PerformPress(agree.Id));
            RunPosted(platform);
            Assert.True(check.Checked);
            Assert.Equal("on", client.Get(agree.Id).Value);

            CocoaAccessibilityNode name = client.Find(CocoaAccessibilityRole.TextField, "Name");
            Assert.True(name.IsFocused);
            Assert.Equal("Ann", name.Value);
            Assert.Equal(new CocoaAccessibilityFrame(text.Left, text.Top, text.Width, text.Height), name.Frame);
            long revision = client.Source.Revision;
            Assert.True(client.Source.TrySetValue(name.Id, "Bob"));
            Assert.Equal("Bob", text.Text);
            Assert.True(client.Source.Revision > revision);

            CocoaAccessibilityNode password = client.Find(CocoaAccessibilityRole.TextField, "Secret");
            Assert.True(password.IsSecure);
            Assert.Null(password.Value);
            Assert.DoesNotContain(client.Read(), static node => $"{node.Label}{node.Value}{node.HelpText}".Contains("hidden", StringComparison.Ordinal));

            client.Notifications.Clear();
            Assert.True(client.Source.TryRequestFocus(password.Id));
            Assert.True(secret.Focused);
            Assert.Contains((password.Id, CocoaAccessibilityNotification.FocusedElementChanged), client.Notifications);

            CocoaAccessibilityNode count = client.Find(CocoaAccessibilityRole.Incrementor, "Count");
            Assert.True(client.Source.TryIncrement(count.Id));
            Assert.Equal(6, number.Value);
            Assert.True(client.Source.TryDecrement(count.Id));
            Assert.Equal(5, number.Value);

            Assert.True(client.Source.TrySetValue(count.Id, "8"));
            Assert.Equal(8, number.Value);
            number.ReadOnly = text.ReadOnly = true;
            Assert.False(client.Source.TrySetValue(count.Id, "9"));
            Assert.False(client.Source.TrySetValue(name.Id, "Eve"));

            CocoaAccessibilityNode options = client.Find(CocoaAccessibilityRole.Group, "Options");
            Assert.Equal(options.Id, client.Find(CocoaAccessibilityRole.RadioButton, "Fast").ParentId);

            Assert.Equal("Red", client.Find(CocoaAccessibilityRole.PopUpButton, "Color").Value);
            Assert.False(client.Source.TrySetValue(client.Find(CocoaAccessibilityRole.PopUpButton, "Color").Id, "Green"));
            Assert.True(client.Source.TrySetValue(client.Find(CocoaAccessibilityRole.ComboBox, "City").Id, "Rome"));
            Assert.Equal("Rome", editable.Text);

            // An element that is gone is refused.
            check.Visible = false;
            Assert.False(client.Source.PerformPress(agree.Id));
            panel.Controls.Remove(button);
            Assert.False(client.Source.PerformPress(save.Id));
            client.Read();
            Assert.False(client.Source.PerformPress(save.Id));
        });
    }

    [Fact]
    public void PortableAccessibilityBridge_LongListPublishesWhatIsVisible()
    {
        RunAccessible(static () => new ListBox { Dock = DockStyle.Left, Width = 100 }, (platform, form, list) =>
        {
            using ListView view = new() { View = View.Details, Bounds = new(110, 0, 200, 120) };
            using TreeView tree = new() { Bounds = new(110, 130, 200, 100) };
            view.Columns.Add("Name", 100);
            form.Controls.AddRange([view, tree]);
            list.Items.AddRange([.. Enumerable.Range(0, 1000).Select(static i => (object)$"Row {i}")]);
            view.Items.AddRange([.. Enumerable.Range(0, 1000).Select(static i => new ListViewItem($"Item {i}"))]);
            tree.Nodes.Add("Root").Nodes.Add("Leaf");

            using AccessibilityClient client = new(platform);
            IReadOnlyList<CocoaAccessibilityNode> nodes = client.Read();
            Assert.InRange(nodes.Count, 10, 200);
            Assert.Equal("Name", Assert.Single(nodes, static node => node.Role == CocoaAccessibilityRole.Header).Label);

            Assert.True(client.Source.PerformPress(client.Find(CocoaAccessibilityRole.ListItem, "Row 1").Id));
            // The handler of a selection can open a dialog too.
            Assert.Equal(-1, list.SelectedIndex);
            RunPosted(platform);
            Assert.Equal(1, list.SelectedIndex);
            Assert.True(client.Find(CocoaAccessibilityRole.ListItem, "Row 1").IsSelected);

            Assert.True(client.Source.PerformPress(client.Find(CocoaAccessibilityRole.ListItem, "Item 2").Id));
            RunPosted(platform);
            Assert.Equal([2], view.SelectedIndices.Cast<int>());

            view.EnsureVisible(500);
            client.Find(CocoaAccessibilityRole.ListItem, "Item 500");
            Assert.DoesNotContain(client.Read(), static node => node.Label == "Item 2");

            CocoaAccessibilityNode root = client.Find(CocoaAccessibilityRole.TreeItem, "Root");
            Assert.Equal(false, root.IsExpanded);
            Assert.True(client.Source.TrySetExpanded(root.Id, expanded: true));
            RunPosted(platform);
            Assert.True(tree.Nodes[0].IsExpanded);
            Assert.True(client.Source.PerformPress(client.Find(CocoaAccessibilityRole.TreeItem, "Leaf").Id));
            RunPosted(platform);
            Assert.Equal("Leaf", tree.SelectedNode?.Text);

            // A row with a check box is one to press.
            tree.CheckBoxes = view.CheckBoxes = true;
            CocoaAccessibilityNode leaf = client.Find(CocoaAccessibilityRole.TreeItem, "Leaf");
            Assert.Equal("off", leaf.Value);
            Assert.True(client.Source.PerformPress(leaf.Id));
            CocoaAccessibilityNode row = client.Find(CocoaAccessibilityRole.CheckBox, "Item 500");
            Assert.Equal("off", row.Value);
            Assert.True(client.Source.PerformPress(row.Id));
            RunPosted(platform);
            Assert.True(tree.Nodes[0].Nodes[0].Checked);
            Assert.True(view.Items[500].Checked);
            tree.CheckBoxes = false;
            Assert.Null(client.Find(CocoaAccessibilityRole.TreeItem, "Leaf").Value);

            // These asked USER32.
            Assert.Equal("Leaf", tree.Nodes[0].NextVisibleNode?.Text);
            Assert.Equal("Root", tree.Nodes[0].Nodes[0].PrevVisibleNode?.Text);
            Assert.Null(tree.Nodes[0].PrevVisibleNode);
        });
    }

    [Fact]
    public void PortableAccessibilityBridge_TabsMenusAndGrid()
    {
        RunAccessible(static () => new TabControl { Bounds = new(0, 30, 160, 200) }, (platform, form, tabs) =>
        {
            tabs.TabPages.Add("One");
            tabs.TabPages.Add("Two");
            using Button inside = new() { Text = "Inside", Bounds = new(5, 5, 60, 24) };
            tabs.TabPages[1].Controls.Add(inside);
            using MenuStrip menu = new();
            menu.Items.Add("&File");
            using DataGridView grid = new() { Bounds = new(170, 30, 180, 120), AllowUserToAddRows = false };
            grid.Columns.Add("a", "First");
            grid.Rows.Add("Cell text");
            form.Controls.AddRange([menu, grid]);
            int clicks = 0;
            menu.Items[0].Click += (_, _) => clicks++;

            using AccessibilityClient client = new(platform);
            Assert.DoesNotContain(client.Read(), static node => node.Label == "Inside");
            CocoaAccessibilityNode two = client.Find(CocoaAccessibilityRole.TabItem, "Two");
            Assert.False(two.IsSelected);
            Assert.True(client.Source.PerformPress(two.Id));
            RunPosted(platform);
            Assert.Equal(1, tabs.SelectedIndex);
            Assert.True(client.Get(two.Id).IsSelected);
            client.Find(CocoaAccessibilityRole.Button, "Inside");

            CocoaAccessibilityNode file = client.Find(CocoaAccessibilityRole.MenuItem, "File");
            Assert.Equal(client.Find(CocoaAccessibilityRole.MenuBar).Id, file.ParentId);
            Assert.True(client.Source.PerformPress(file.Id));
            RunPosted(platform);
            Assert.Equal(1, clicks);

            CocoaAccessibilityNode cell = client.Find(CocoaAccessibilityRole.Cell);
            Assert.Equal("Cell text", cell.Value);
            Assert.Equal(cell.Frame.Height, client.Get(cell.ParentId!).Frame.Height);
            Assert.True(client.Source.TrySetValue(cell.Id, "Changed"));
            Assert.Equal("Changed", grid[0, 0].Value);
            grid.ReadOnly = true;
            Assert.False(client.Source.TrySetValue(cell.Id, "Again"));
        });
    }

    [Fact]
    public void PortableAccessibilityBridge_DropDownOfAComboBox()
    {
        RunAccessible(static () => new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, (platform, form, combo) =>
        {
            combo.Items.AddRange(["Red", "Green", "Blue"]);
            using (AccessibilityClient client = new(platform))
            {
                CocoaAccessibilityNode button = client.Find(CocoaAccessibilityRole.PopUpButton);
                Assert.Equal(false, button.IsExpanded);
                Assert.True(client.Source.PerformPress(button.Id));
                RunPosted(platform);
                Assert.True(combo.DroppedDown);
                Assert.Equal(true, client.Get(button.Id).IsExpanded);
            }

            // The list is a window of its own.
            using AccessibilityClient popup = new(platform);
            Assert.Equal(3, popup.Read().Count(static node => node.Role == CocoaAccessibilityRole.ListItem));
            Assert.True(popup.Source.PerformPress(popup.Find(CocoaAccessibilityRole.ListItem, "Green").Id));
            RunPosted(platform);
            Assert.False(combo.DroppedDown);
            Assert.Equal("Green", combo.Text);
        });
    }

    private sealed class Account
    {
        public string User { get; set; } = "ann";

        [System.ComponentModel.PasswordPropertyText(true)]
        public string Key { get; set; } = "hidden";
    }

    [Fact]
    public void PortableAccessibilityBridge_PropertyGridHidesPasswords()
    {
        RunAccessible(static () => new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = new Account() }, (platform, form, grid) =>
        {
            using AccessibilityClient client = new(platform);
            Assert.Equal("ann", client.Find(CocoaAccessibilityRole.TreeItem, "User").Value);
            CocoaAccessibilityNode key = client.Find(CocoaAccessibilityRole.TreeItem, "Key");
            Assert.True(key.IsSecure);
            Assert.Null(key.Value);

            // With the editor of the row, too.
            client.Source.PerformPress(key.Id);
            RunPosted(platform);
            Assert.DoesNotContain(client.Read(), static node => $"{node.Label}{node.Value}{node.HelpText}".Contains("hidden", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void PortableAccessibilityBridge_NothingAfterTheClientLeft()
    {
        RunAccessible(static () => new TextBox { AccessibleName = "Name" }, (platform, form, text) =>
        {
            AccessibilityClient client = new(platform);
            string id = client.Find(CocoaAccessibilityRole.TextField).Id;
            client.Dispose();
            client.Notifications.Clear();
            Assert.Empty(client.Source.CreateNodes());
            Assert.False(client.Source.TrySetValue(id, "x"));
            text.Text = "y";
            Assert.Empty(client.Notifications);
        });
    }

    [Fact]
    public void PortableAccessibilityBridge_FramesAreInPoints()
    {
        CocoaAccessibilityNode node = new("a", null, CocoaAccessibilityRole.Button, "A", null, new(20, 40, 60, 80));
        Assert.Equal(new CocoaAccessibilityFrame(10, 20, 30, 40), SilkWindowAccessibility.ToPoints([node], 2)[0].Frame);
        Assert.Equal(node, SilkWindowAccessibility.ToPoints([node], 1)[0]);
    }
}
