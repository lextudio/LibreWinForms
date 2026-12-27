// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void TreeViewChecksEditsDragsAndTellsOfClicks()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false, ClientSize = new Size(300, 200) };
        using TreeView tree = new() { Bounds = new Rectangle(0, 0, 200, 150), CheckBoxes = true, LabelEdit = true };
        TreeNode root = tree.Nodes.Add("root");
        TreeNode child = root.Nodes.Add("child");
        TreeNode other = tree.Nodes.Add("other");
        owner.Controls.Add(tree);
        owner.Show();
        platform.SendFormInput(owner, LibreInputEventKind.FocusGained);

        List<string> events = [];
        tree.AfterCheck += (_, e) => events.Add($"check {e.Node!.Text} {e.Node.Checked}");
        tree.NodeMouseClick += (_, e) => events.Add($"click {e.Node.Text} {e.Button}");
        tree.NodeMouseDoubleClick += (_, e) => events.Add($"double {e.Node.Text}");
        tree.Click += (_, _) => events.Add("tree click");
        tree.AfterSelect += (_, e) => events.Add($"select {e.Node!.Text}");
        tree.ItemDrag += (_, e) => events.Add($"drag {((TreeNode)e.Item!).Text}");
        tree.BeforeLabelEdit += (_, e) => events.Add($"edit {e.Node!.Text}");
        tree.AfterLabelEdit += (_, e) => events.Add($"edited {e.Label ?? "nothing"}");

        // The box is between the glyph and the label.
        Press(new Point(root.Bounds.X - 8, root.Bounds.Y + 5));
        Expect("check root True", "click root Left", "tree click");
        Press(Label(other));
        Expect("select other", "click other Left", "tree click");
        Assert.True(root.Checked);

        Send(LibreInputEventKind.PointerDown, Label(root));
        Send(LibreInputEventKind.PointerMove, Label(root) + new Size(20, 20));
        Send(LibreInputEventKind.PointerMove, Label(root) + new Size(25, 25));
        Send(LibreInputEventKind.PointerUp, Label(root) + new Size(100, 100));
        Expect("select root", "drag root");

        SendDropdownKey(platform, owner, LibreKey.Right);
        Assert.True(root.IsExpanded);
        SendDropdownText(platform, owner, "c");
        Assert.Same(child, tree.SelectedNode);
        SendDropdownKey(platform, owner, LibreKey.PageDown);
        Assert.Same(other, tree.SelectedNode);
        events.Clear();

        other.BeginEdit();
        Assert.True(other.IsEditing);
        TextBox editor = tree.Controls.OfType<TextBox>().Single();
        editor.Text = "new name";
        SendDropdownKey(platform, owner, LibreKey.Enter);
        Expect("edit other", "edited new name");
        Assert.Equal("new name", other.Text);
        Assert.True(tree.Focused);
        other.BeginEdit();
        tree.Controls.OfType<TextBox>().Single().Text = "refused";
        SendDropdownKey(platform, owner, LibreKey.Escape);
        Expect("edit new name", "edited nothing");
        Assert.Equal("new name", other.Text);

        Point Label(TreeNode node) => node.Bounds.Location + new Size(3, 5);

        void Press(Point point)
        {
            Send(LibreInputEventKind.PointerDown, point);
            Send(LibreInputEventKind.PointerUp, point);
        }

        void Send(LibreInputEventKind kind, Point point) => SendPointer(platform, owner, kind, InForm(owner, tree, point));

        void Expect(params string[] expected)
        {
            Assert.Equal(expected, events);
            events.Clear();
        }
    }

    [Fact]
    public void TreeViewScrollsByItsBars()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        platform.ActualTextRenderer = new ProGpuTextRendererService();
        try
        {
            using Form owner = new() { ShowIcon = false, ClientSize = new Size(300, 200) };
            using TreeView tree = new() { Bounds = new Rectangle(0, 0, 120, 100), LineColor = Color.Red };
            for (int i = 0; i < 40; i++)
            {
                tree.Nodes.Add($"node {i} with a text that is wider than the tree");
            }

            owner.Controls.Add(tree);
            owner.Show();
            using Bitmap bitmap = new(300, 200);
            tree.DrawToBitmap(bitmap, tree.Bounds);
            tree.DrawToBitmap(bitmap, tree.Bounds);
            Assert.Contains(Enumerable.Range(0, 20 * 90), i => bitmap.GetPixel(i % 20, i / 20) is { R: > 200, G: < 100, B: < 100 });
            Size client = tree.ClientSize;

            // A press on the arrow moves by one row, a press below the thumb pages, and the thumb drags to the end.
            int arrow = SystemInformation.VerticalScrollBarWidth, end = client.Height - SystemInformation.HorizontalScrollBarHeight;
            Drag(new Point(client.Width - 5, end - 5), Size.Empty);
            Assert.Equal(1, tree.TopNode!.Index);
            tree.TopNode = tree.Nodes[0];
            Drag(new Point(client.Width - 5, end - arrow - 2), Size.Empty);
            int page = tree.TopNode!.Index;
            Assert.InRange(page, 1, 10);
            Assert.Null(tree.SelectedNode);
            tree.TopNode = tree.Nodes[0];
            Drag(new Point(client.Width - 5, arrow + 4), new Size(0, 200));
            Assert.True(tree.Nodes[39].IsVisible);
            int left = tree.Nodes[39].Bounds.X;
            Drag(new Point(arrow + 5, client.Height - 5), new Size(200, 0));
            Assert.True(tree.Nodes[39].Bounds.X < left);

            void Drag(Point from, Size by)
            {
                SendPointer(platform, owner, LibreInputEventKind.PointerDown, InForm(owner, tree, from));
                SendPointer(platform, owner, LibreInputEventKind.PointerMove, InForm(owner, tree, from + by));
                SendPointer(platform, owner, LibreInputEventKind.PointerUp, InForm(owner, tree, from + by));
            }
        }
        finally
        {
            platform.ActualTextRenderer = null;
        }
    }

    [Fact]
    public void TabControlKeepsItsPageWhenOthersGo()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        Form owner = new() { ShowIcon = false };
        TabControl tabs = new();
        // A page that is removed keeps its handle until it is disposed.
        TabPage[] pages = [new("a"), new("b"), new("c"), new("d"), new("new")];
        tabs.TabPages.AddRange(pages[..4]);
        owner.Controls.Add(tabs);
        owner.Show();
        tabs.SelectedIndex = 2;
        int changes = 0;
        tabs.SelectedIndexChanged += (_, _) => changes++;
        tabs.TabPages.RemoveAt(0);
        Assert.Equal("c", tabs.SelectedTab!.Text);
        tabs.TabPages.Insert(0, pages[4]);
        Assert.Equal("c", tabs.SelectedTab!.Text);
        Assert.Equal(0, changes);
        tabs.TabPages.RemoveAt(2);
        Assert.Equal("new", tabs.SelectedTab!.Text);
        Assert.Equal(1, changes);
        tabs.TabPages.Clear();
        Assert.Equal(-1, tabs.SelectedIndex);
        Array.ForEach(pages, page => page.Dispose());
        owner.Dispose();
        Assert.Equal(0, platform.Handles.Count);
    }
}
