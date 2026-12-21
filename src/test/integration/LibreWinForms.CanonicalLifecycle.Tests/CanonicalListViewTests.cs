// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using LibreWinForms.ProGPU.Tests;
using ProGPU.Backend;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Theory]
    [InlineData(View.Details)]
    [InlineData(View.LargeIcon)]
    [InlineData(View.SmallIcon)]
    [InlineData(View.List)]
    [InlineData(View.Tile)]
    public void PortableListView_LaysOutHitTestsAndPaintsEveryView(View view)
    {
        RunListView(view, 5, (platform, form, list) =>
        {
            Rectangle[] bounds = [.. list.Items.Cast<ListViewItem>().Select(item => item.GetBounds(ItemBoundsPortion.Label))];
            Assert.Equal(5, bounds.Distinct().Count());
            foreach (ListViewItem item in list.Items)
            {
                Rectangle label = item.GetBounds(ItemBoundsPortion.Label);
                Assert.True(label is { Width: > 0, Height: > 0 }, label.ToString());
                Assert.True(list.ClientRectangle.Contains(label.Location));
                Assert.Same(item, list.GetItemAt(label.X + 3, label.Y + 3));
                Assert.Same(item, list.HitTest(label.X + 3, label.Y + 3).Item);
            }

            Assert.Null(list.GetItemAt(list.ClientSize.Width - 25, list.ClientSize.Height - 5));
            list.Items[0].BackColor = Color.Red;
            using Bitmap bitmap = new(list.Width, list.Height);
            list.DrawToBitmap(bitmap, new Rectangle(Point.Empty, list.Size));
            Point probe = Point.Add(bounds[0].Location, new Size(1 + BorderOf(list), 1 + BorderOf(list)));
            Assert.Equal(Color.Red.ToArgb(), bitmap.GetPixel(probe.X, probe.Y).ToArgb());
        });
    }

    [Fact]
    public void PortableListView_MouseSelectsWithModifiersAndRaisesTheSourceEventOrder()
    {
        RunListView(View.Details, 6, (platform, form, list) =>
        {
            List<string> events = [];
            list.MouseDown += (_, _) => events.Add("MouseDown");
            list.MouseUp += (_, _) => events.Add("MouseUp");
            list.Click += (_, _) => events.Add("Click");
            list.MouseClick += (_, _) => events.Add("MouseClick");
            list.DoubleClick += (_, _) => events.Add("DoubleClick");
            list.ItemActivate += (_, _) => events.Add("ItemActivate");
            list.SelectedIndexChanged += (_, _) => events.Add("Selected");
            ClickList(platform, form, list, LabelPoint(list, 1));
            Assert.Equal([1], SelectedIndices(list));
            Assert.Same(list.Items[1], list.FocusedItem);
            Assert.True(list.Focused);
            Assert.Equal(["MouseDown", "Selected", "Click", "MouseClick", "MouseUp"], events);

            ClickList(platform, form, list, LabelPoint(list, 3), LibreInputModifiers.Shift);
            Assert.Equal([1, 2, 3], SelectedIndices(list));
            ClickList(platform, form, list, LabelPoint(list, 2), LibreInputModifiers.Control);
            Assert.Equal([1, 3], SelectedIndices(list));
            ClickList(platform, form, list, LabelPoint(list, 5));
            Assert.Equal([5], SelectedIndices(list));

            events.Clear();
            ClickList(platform, form, list, LabelPoint(list, 5));
            Assert.Contains("DoubleClick", events);
            Assert.Contains("ItemActivate", events);

            // The empty area under the rows clears the selection.
            ClickList(platform, form, list, new Point(20, list.ClientSize.Height - 8));
            Assert.Empty(SelectedIndices(list));

            list.MultiSelect = false;
            ClickList(platform, form, list, LabelPoint(list, 0));
            ClickList(platform, form, list, LabelPoint(list, 2), LibreInputModifiers.Control);
            Assert.Equal([2], SelectedIndices(list));
        });
    }

    [Fact]
    public void PortableListView_KeyboardMovesSelectsActivatesAndSearches()
    {
        RunListView(View.Details, 40, (platform, form, list) =>
        {
            list.Focus();
            list.Items[0].Selected = list.Items[0].Focused = true;
            int activated = 0;
            list.ItemActivate += (_, _) => activated++;

            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Down);
            Assert.Equal([1], SelectedIndices(list));
            platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Shift, key: LibreKey.Down);
            Assert.Equal([1, 2], SelectedIndices(list));
            platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Control, key: LibreKey.Down);
            Assert.Equal([1, 2], SelectedIndices(list));
            Assert.Equal(3, list.FocusedItem!.Index);

            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.End);
            Assert.Equal([39], SelectedIndices(list));
            Assert.True(list.TopItem!.Index > 0);
            Assert.True(list.ClientRectangle.Contains(list.Items[39].Bounds with { Width = 10 }));
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Enter);
            Assert.Equal(1, activated);
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Home);
            Assert.Equal([0], SelectedIndices(list));
            Assert.Equal(0, list.TopItem!.Index);

            platform.SendInput(LibreInputEventKind.TextInput, text: "Row 2");
            Assert.Equal([2], SelectedIndices(list));
        });
    }

    [Fact]
    public void PortableListView_CheckBoxesFollowMouseKeyboardAndItemCheck()
    {
        RunListView(View.Details, 4, (platform, form, list) =>
        {
            list.CheckBoxes = true;
            list.Items[3].Checked = true;
            Rectangle label = list.Items[1].GetBounds(ItemBoundsPortion.Label);
            Point box = new(9, label.Y + (label.Height / 2));
            Assert.Equal(ListViewHitTestLocations.StateImage, list.HitTest(box).Location);
            ClickList(platform, form, list, box);
            Assert.True(list.Items[1].Checked);
            Assert.Equal([1, 3], list.CheckedIndices.Cast<int>());

            list.ItemCheck += (_, e) => { if (e.Index == 2) { e.NewValue = e.CurrentValue; } };
            ClickList(platform, form, list, new Point(9, list.Items[2].Bounds.Y + 5));
            Assert.False(list.Items[2].Checked);

            list.Items[0].Selected = list.Items[0].Focused = true;
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Space);
            platform.SendInput(LibreInputEventKind.TextInput, text: " ");
            Assert.True(list.Items[0].Checked);

            list.CheckBoxes = false;
            list.CheckBoxes = true;
            Assert.Equal([0, 1, 3], list.CheckedIndices.Cast<int>());
        });
    }

    [Fact]
    public void PortableListView_HeaderSortsResizesAndReorders()
    {
        RunListView(View.Details, 3, (platform, form, list) =>
        {
            List<int> clicked = [];
            list.ColumnClick += (_, e) =>
            {
                clicked.Add(e.Column);
                list.ListViewItemSorter = new DescendingComparer();
            };
            ClickList(platform, form, list, new Point(130, 8));
            Assert.Equal([1], clicked);
            Assert.Equal(["Row 2", "Row 1", "Row 0"], list.Items.Cast<ListViewItem>().Select(item => item.Text));
            Assert.Empty(SelectedIndices(list));

            int changed = 0;
            list.ColumnWidthChanged += (_, _) => changed++;
            DragList(platform, form, list, new Point(100, 8), new Point(140, 8));
            Assert.Equal(140, list.Columns[0].Width);
            Assert.True(changed > 0);
            list.ColumnWidthChanging += (_, e) => { e.Cancel = true; e.NewWidth = 140; };
            DragList(platform, form, list, new Point(140, 8), new Point(180, 8));
            Assert.Equal(140, list.Columns[0].Width);

            list.AllowColumnReorder = true;
            DragList(platform, form, list, new Point(170, 8), new Point(10, 8));
            Assert.Equal(0, list.Columns[1].DisplayIndex);
            Assert.Equal(1, list.Columns[0].DisplayIndex);
            Assert.Single(clicked);
        });
    }

    [Fact]
    public void PortableListView_WheelTrackpadAndEnsureVisibleScroll()
    {
        RunListView(View.Details, 100, (platform, form, list) =>
        {
            Point center = new(60, 90);
            LibrePoint position = FormPoint(form, list, center);
            platform.SendInput(LibreInputEventKind.PointerWheel, position: position, delta: new LibrePoint(0, -120));
            Assert.Equal(SystemInformation.MouseWheelScrollLines, list.TopItem!.Index);
            list.EnsureVisible(99);
            int last = list.TopItem.Index;
            Assert.InRange(last, 80, 99);
            list.TopItem = list.Items[10];
            Assert.Equal(10, list.TopItem!.Index);

            using NativePointerTestContext provider = new();
            SourcePointerTarget target = new(form, input => platform.SendControlInput(form, input));
            using NativePointerInput subscription = new(provider, target);
            target.Subscription = subscription;
            provider.Emit(ScrollPacket(NativePointerScrollUnit.Lines, 0, -2) with { X = position.X, Y = position.Y });
            Assert.Equal(12, list.TopItem!.Index);
            // Out of range input is consumed instead of failing.
            provider.Emit(ScrollPacket(NativePointerScrollUnit.Lines, 3, -500) with { X = position.X, Y = position.Y });
            Assert.Equal(last, list.TopItem!.Index);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PortableListView_LabelEditCommitsOrCancels(bool commit)
    {
        RunListView(View.Details, 3, (platform, form, list) =>
        {
            list.LabelEdit = true;
            string? label = "unset";
            list.AfterLabelEdit += (_, e) => label = e.Label;
            list.Items[1].BeginEdit();
            TextBox editor = Assert.IsAssignableFrom<TextBox>(Assert.Single(list.Controls.Cast<Control>()));
            Assert.True(editor.Focused);
            Assert.Equal("Row 1", editor.Text);
            editor.Text = "Renamed";
            platform.SendInput(LibreInputEventKind.KeyDown, key: commit ? LibreKey.Enter : LibreKey.Escape);
            Assert.Empty(list.Controls);
            Assert.Equal(commit ? "Renamed" : null, label);
            Assert.Equal(commit ? "Renamed" : "Row 1", list.Items[1].Text);
            Assert.True(list.Focused);
        });
    }

    [Fact]
    public void PortableListView_GroupsArrangeCollapseAndDisband()
    {
        RunListView(View.Details, 4, (platform, form, list) =>
        {
            ListViewGroup first = new("First") { CollapsedState = ListViewGroupCollapsedState.Expanded };
            ListViewGroup second = new("Second");
            list.Groups.AddRange([first, second]);
            list.Items[0].Group = list.Items[2].Group = second;
            list.Items[1].Group = list.Items[3].Group = first;
            Assert.True(list.Items[3].Bounds.Y < list.Items[0].Bounds.Y);
            Assert.True(list.Items[1].Bounds.Y < list.Items[3].Bounds.Y);
            int before = list.Items[0].Bounds.Y;
            int raised = 0;
            list.GroupCollapsedStateChanged += (_, e) => { Assert.Equal(0, e.GroupIndex); raised++; };

            Point header = new(20, list.Items[1].Bounds.Y - 12);
            ClickList(platform, form, list, header);
            Assert.Equal([1, 3], SelectedIndices(list));
            // A click elsewhere keeps the next one from pairing with the first.
            ClickList(platform, form, list, LabelPoint(list, 0));
            ClickList(platform, form, list, header);
            ClickList(platform, form, list, header);
            Assert.Equal(ListViewGroupCollapsedState.Collapsed, first.CollapsedState);
            Assert.Equal(1, raised);
            Assert.True(list.Items[0].Bounds.Y < before);

            list.ShowGroups = false;
            Assert.True(list.Items[0].Bounds.Y < list.Items[1].Bounds.Y);
        });
    }

    [Fact]
    public void PortableListView_VirtualModeAsksOnlyForVisibleRows()
    {
        RunListView(View.Details, 0, (platform, form, list) =>
        {
            HashSet<int> asked = [];
            List<(int Start, int End, bool Selected)> ranges = [];
            list.RetrieveVirtualItem += (_, e) => { asked.Add(e.ItemIndex); e.Item = new ListViewItem(["v" + e.ItemIndex, "b"]); };
            list.VirtualItemsSelectionRangeChanged += (_, e) => ranges.Add((e.StartIndex, e.EndIndex, e.IsSelected));
            list.VirtualMode = true;
            list.VirtualListSize = 1_000_000;
            using Bitmap bitmap = new(list.Width, list.Height);
            list.DrawToBitmap(bitmap, new Rectangle(Point.Empty, list.Size));
            Assert.InRange(asked.Count, 5, 40);

            list.EnsureVisible(500_000);
            int top = list.TopItem!.Index;
            ClickList(platform, form, list, new Point(10, list.GetItemRect(top + 1).Y + 4));
            Assert.Equal([top + 1], SelectedIndices(list));
            ClickList(platform, form, list, new Point(10, list.GetItemRect(top + 4).Y + 4), LibreInputModifiers.Shift);
            Assert.Equal(Enumerable.Range(top + 1, 4), SelectedIndices(list));
            Assert.Contains(ranges, range => range.Selected && range.End == top + 4);
            Assert.InRange(asked.Count, 5, 200);

            list.VirtualListSize = 10;
            Assert.Empty(SelectedIndices(list));
            Assert.Equal(0, list.TopItem!.Index);
        });
    }

    [Fact]
    public void PortableListView_VirtualItemsReportTheirOwnCheckState()
    {
        RunListView(View.Details, 0, (platform, form, list) =>
        {
            list.CheckBoxes = true;
            list.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem("v" + e.ItemIndex) { Checked = e.ItemIndex == 1 };
            list.VirtualMode = true;
            list.VirtualListSize = 3;
            Assert.False(list.Items[0].Checked);
            Assert.True(list.Items[1].Checked);
        });
    }

    [Theory]
    [InlineData(100)] // The divider after the first column
    [InlineData(50)] // A column header that can be moved
    public void PortableListView_LosingThePointerEndsAHeaderDrag(int x)
    {
        RunListView(View.Details, 3, (platform, form, list) =>
        {
            list.AllowColumnReorder = true;
            platform.SendInput(LibreInputEventKind.PointerDown, position: FormPoint(form, list, new(x, 8)), button: LibrePointerButton.Primary);
            platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, new(x + 20, 8)), button: LibrePointerButton.Primary);
            int width = list.Columns[0].Width;
            platform.SendInput(LibreInputEventKind.PointerCancel);
            platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, new(x + 90, 8)));
            platform.SendInput(LibreInputEventKind.PointerUp, position: FormPoint(form, list, new(x + 90, 8)), button: LibrePointerButton.Primary);
            Assert.Equal(width, list.Columns[0].Width);
            Assert.Equal(0, list.Columns[0].DisplayIndex);
        });
    }

    [Fact]
    public void PortableListView_AnswersBeforeItIsShown()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ListView list = new() { View = View.Details, Size = new Size(200, 120) };
        list.Columns.Add("First", 80);
        list.Items.AddRange([new ListViewItem("a"), new ListViewItem("b")]);
        Assert.True(list.GetItemRect(1).Y > list.GetItemRect(0).Y);
        Assert.True(list.IsHandleCreated);
        Assert.Same(list.Items[1], list.GetItemAt(5, list.GetItemRect(1).Y + 3));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PortableListView_LeavesTheTrackpadToAContainerWhenItCannotScroll(bool scrollable)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(240, 200), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
        using Panel panel = new() { Bounds = new Rectangle(0, 0, 200, 180), AutoScroll = scrollable, AutoScrollMinSize = scrollable ? new Size(0, 900) : Size.Empty };
        using ListView list = new() { Bounds = new Rectangle(5, 5, 150, 120), View = View.Details };
        list.Columns.Add("First", 60);
        list.Items.Add("only");
        panel.Controls.Add(list);
        form.Controls.Add(panel);
        form.Show();
        using NativePointerTestContext provider = new();
        SourcePointerTarget target = new(form, input => platform.SendControlInput(form, input));
        using NativePointerInput subscription = new(provider, target);
        target.Subscription = subscription;
        provider.Emit(ScrollPacket(NativePointerScrollUnit.Lines, 0, -3) with { X = 60, Y = 60 });
        Assert.Equal(scrollable, panel.AutoScrollPosition.Y < 0);
    }

    [Fact]
    public void PortableListView_OwnerDrawCallbacksCanRemoveItems()
    {
        RunListView(View.Details, 5, (platform, form, list) =>
        {
            list.OwnerDraw = true;
            list.DrawItem += (_, e) => { e.DrawDefault = true; if (list.Items.Count > 1) { list.Items.RemoveAt(list.Items.Count - 1); } };
            list.DrawColumnHeader += (_, e) => { e.DrawDefault = true; if (list.Columns.Count > 1) { list.Columns.RemoveAt(1); } };
            using Bitmap bitmap = new(list.Width, list.Height);
            list.DrawToBitmap(bitmap, new Rectangle(Point.Empty, list.Size));
            Assert.Single(list.Columns.Cast<ColumnHeader>());
            Assert.InRange(list.Items.Count, 1, 4);
        });
    }

    [Fact]
    public void PortableListView_MomentumStaysWithTheListInsideAScrollingContainer()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(240, 200), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
        using Panel panel = new() { Bounds = new Rectangle(0, 0, 200, 180), AutoScroll = true, AutoScrollMinSize = new Size(0, 900) };
        using ListView list = new() { Bounds = new Rectangle(5, 5, 150, 120), View = View.Details };
        list.Columns.Add("First", 60);
        list.Items.AddRange([.. Enumerable.Range(0, 50).Select(i => new ListViewItem("Row " + i))]);
        panel.Controls.Add(list);
        form.Controls.Add(panel);
        form.Show();
        using NativePointerTestContext provider = new();
        SourcePointerTarget target = new(form, input => platform.SendControlInput(form, input));
        using NativePointerInput subscription = new(provider, target);
        target.Subscription = subscription;
        void Emit(double lines, uint phase) => provider.Emit(ScrollPacket(NativePointerScrollUnit.Lines, 0, lines) with { X = 60, Y = 60, MomentumPhase = phase });
        Emit(-2, 1);
        Assert.Equal(2, list.TopItem!.Index);
        Emit(-1, 4);
        Assert.Equal(3, list.TopItem!.Index);
        list.Items.Clear();
        Emit(-1, 4);
        Emit(0, 8);
        Assert.Equal(0, panel.AutoScrollPosition.Y);
    }

    [Fact]
    public void PortableListView_CancelledDividerDoubleClickKeepsTheWidth()
    {
        RunListView(View.Details, 3, (platform, form, list) =>
        {
            bool cancel = true;
            list.ColumnWidthChanging += (_, e) => e.Cancel = cancel;
            ClickList(platform, form, list, new Point(100, 8));
            ClickList(platform, form, list, new Point(100, 8));
            Assert.Equal(100, list.Columns[0].Width);
            cancel = false;
            ClickList(platform, form, list, new Point(100, 8));
            ClickList(platform, form, list, new Point(100, 8));
            Assert.InRange(list.Columns[0].Width, 1, 99);
        });
    }

    [Fact]
    public void PortableListView_LabelEditFollowsItsItem()
    {
        RunListView(View.Details, 4, (platform, form, list) =>
        {
            list.LabelEdit = true;
            List<(int Item, string? Label)> ended = [];
            list.AfterLabelEdit += (_, e) => ended.Add((e.Item, e.Label));
            ListViewItem item = list.Items[2];
            item.BeginEdit();
            list.Items.RemoveAt(0);
            list.Items.Insert(0, "Aaa");
            list.Items.Insert(0, "Zzz");
            list.Sorting = SortOrder.Ascending;
            Assert.Single(list.Controls.Cast<Control>()).Text = "Renamed";
            int index = item.Index;
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Enter);
            Assert.Equal("Renamed", item.Text);
            Assert.Equal([(index, "Renamed")], ended);

            ended.Clear();
            item.BeginEdit();
            item.Remove();
            Assert.Empty(list.Controls);
            Assert.Null(Assert.Single(ended).Label);

            ended.Clear();
            list.Items[1].BeginEdit();
            list.Items.Clear();
            Assert.Empty(list.Controls);
            Assert.Single(ended);
        });
    }

    [Fact]
    public void PortableListView_PressFollowsItsItem()
    {
        RunListView(View.Details, 4, (platform, form, list) =>
        {
            ListViewItem item = list.Items[2];
            list.Items[2].Selected = list.Items[3].Selected = true;
            LibrePoint position = FormPoint(form, list, LabelPoint(list, 2));
            platform.SendInput(LibreInputEventKind.PointerDown, position: position, button: LibrePointerButton.Primary);
            list.Items.RemoveAt(0);
            platform.SendInput(LibreInputEventKind.PointerUp, position: position, button: LibrePointerButton.Primary);
            Assert.Same(item, Assert.Single(list.SelectedItems.Cast<ListViewItem>()));
        });
    }

    [Fact]
    public void PortableListView_LeavingVirtualModeStartsEmpty()
    {
        RunListView(View.Details, 0, (platform, form, list) =>
        {
            list.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem("v" + e.ItemIndex);
            list.VirtualMode = true;
            list.VirtualListSize = 5;
            list.SelectedIndices.Add(3);
            list.Items[3].Focused = true;
            list.VirtualMode = false;
            Assert.Empty(list.Items);
            Assert.Empty(list.SelectedItems);
            Assert.Null(list.FocusedItem);
            list.Items.Add("real").Selected = true;
            Assert.Equal([0], SelectedIndices(list));
        });
    }

    [Fact]
    public void PortableListView_BeforeLabelEditCanRemoveTheItem()
    {
        RunListView(View.Details, 3, (platform, form, list) =>
        {
            list.LabelEdit = true;
            int ended = 0;
            list.BeforeLabelEdit += (_, e) => list.Items.RemoveAt(e.Item);
            list.AfterLabelEdit += (_, _) => ended++;
            list.Items[1].BeginEdit();
            Assert.Empty(list.Controls);
            Assert.Equal(1, ended);
            Assert.Equal(["Row 0", "Row 2"], list.Items.Cast<ListViewItem>().Select(item => item.Text));
        });
    }

    [Fact]
    public void PortableListView_KeepsStateWhenItsHandleIsRecreated()
    {
        RunListView(View.Details, 5, (platform, form, list) =>
        {
            list.CheckBoxes = true;
            list.Items[1].Checked = true;
            list.Items[2].Selected = true;
            list.Columns[0].Width = 77;
            list.RightToLeft = RightToLeft.Yes;
            list.RightToLeftLayout = true;
            Assert.Equal([1], list.CheckedIndices.Cast<int>());
            Assert.Equal([2], SelectedIndices(list));
            Assert.Equal(77, list.Columns[0].Width);

            form.Controls.Remove(list);
            form.Controls.Add(list);
            list.CheckBoxes = false;
            list.View = View.Tile;
            list.View = View.Details;
            Assert.Equal(5, list.Items.Count);
            Assert.Equal([2], SelectedIndices(list));
        });
    }

    [Fact]
    public void PortableListView_ArrowKeysCrossGroups()
    {
        RunListView(View.Details, 4, (platform, form, list) =>
        {
            list.Groups.Add(new ListViewGroup("First"));
            list.Groups.Add(new ListViewGroup("Second"));
            for (int i = 0; i < 4; i++)
            {
                list.Items[i].Group = list.Groups[i % 2];
            }

            // Shown order: 0 and 2 in the first group, 1 and 3 in the second.
            ClickList(platform, form, list, LabelPoint(list, 0));
            foreach (int expected in new[] { 2, 1, 3 })
            {
                platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Down);
                Assert.Equal([expected], SelectedIndices(list));
            }

            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Up);
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Up);
            Assert.Equal([2], SelectedIndices(list));
        });
    }

    [Theory]
    [InlineData(View.LargeIcon)]
    [InlineData(View.Tile)]
    [InlineData(View.List)]
    public void PortableListView_SelectsBetweenTheImageAndTheText(View view)
    {
        RunListView(view, 3, (platform, form, list) =>
        {
            using ImageList images = new() { ImageSize = new Size(24, 24) };
            using Bitmap image = new(24, 24);
            images.Images.Add(image);
            list.LargeImageList = images;
            list.SmallImageList = images;
            foreach (ListViewItem item in list.Items)
            {
                item.ImageIndex = 0;
            }

            Rectangle icon = list.Items[1].GetBounds(ItemBoundsPortion.Icon);
            Point gap = view == View.LargeIcon
                ? new(icon.X + (icon.Width / 2), icon.Bottom)
                : new(icon.Right, icon.Y + (icon.Height / 2));
            ClickList(platform, form, list, gap);
            Assert.Equal([1], SelectedIndices(list));
        });
    }

    [Fact]
    public void PortableListView_LeavingALargeVirtualSelectionIsReportedOnce()
    {
        RunListView(View.Details, 0, (platform, form, list) =>
        {
            list.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem("v" + e.ItemIndex);
            list.VirtualMode = true;
            list.VirtualListSize = 1000;
            ClickList(platform, form, list, new Point(10, list.GetItemRect(0).Y + 4));
            platform.SendInput(LibreInputEventKind.KeyDown, LibreInputModifiers.Shift, key: LibreKey.End);
            Assert.Equal(1000, list.SelectedIndices.Count);

            int changes = 0;
            list.SelectedIndexChanged += (_, _) => changes++;
            ClickList(platform, form, list, new Point(10, list.GetItemRect(list.TopItem!.Index + 2).Y + 4));
            Assert.Single(SelectedIndices(list));
            Assert.InRange(changes, 1, 2);
        });
    }

    [Fact]
    public void PortableListView_ShrinkingAVirtualListEndsThePressOnALostItem()
    {
        RunListView(View.Details, 0, (platform, form, list) =>
        {
            int drags = 0;
            list.ItemDrag += (_, _) => drags++;
            list.RetrieveVirtualItem += (_, e) => e.Item = new ListViewItem("v" + e.ItemIndex);
            list.VirtualMode = true;
            list.VirtualListSize = 8;
            Point point = new(10, list.GetItemRect(5).Y + 4);
            platform.SendInput(LibreInputEventKind.PointerDown, position: FormPoint(form, list, point), button: LibrePointerButton.Primary);
            list.VirtualListSize = 3;
            platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, new(120, 40)), button: LibrePointerButton.Primary);
            platform.SendInput(LibreInputEventKind.PointerUp, position: FormPoint(form, list, new(120, 40)), button: LibrePointerButton.Primary);
            Assert.Equal(0, drags);
            Assert.Empty(SelectedIndices(list));
        });
    }

    [Fact]
    public void PortableListView_AddingAColumnEndsAResize()
    {
        RunListView(View.Details, 2, (platform, form, list) =>
        {
            Point divider = new(list.Columns[0].Width, 8);
            platform.SendInput(LibreInputEventKind.PointerDown, position: FormPoint(form, list, divider), button: LibrePointerButton.Primary);
            platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, new(divider.X + 20, 8)), button: LibrePointerButton.Primary);
            list.Columns.Insert(0, "New", 40);
            platform.SendInput(LibreInputEventKind.PointerUp, position: FormPoint(form, list, new(divider.X + 20, 8)), button: LibrePointerButton.Primary);

            // Nothing is being tracked any more, so a width set in code is reported at once.
            List<int> changed = [];
            list.ColumnWidthChanged += (_, e) => changed.Add(e.ColumnIndex);
            list.Columns[2].Width = 55;
            Assert.Equal([2], changed);
        });
    }

    private sealed class DescendingComparer : IComparer
    {
        public int Compare(object? x, object? y)
            => string.CompareOrdinal(((ListViewItem)y!).Text, ((ListViewItem)x!).Text);
    }

    private static int BorderOf(ListView list) => (list.Width - list.ClientSize.Width) / 2;

    private static int[] SelectedIndices(ListView list) => [.. list.SelectedIndices.Cast<int>()];

    private static Point LabelPoint(ListView list, int index)
    {
        Rectangle label = list.Items[index].GetBounds(ItemBoundsPortion.Label);
        return new(label.X + 4, label.Y + (label.Height / 2));
    }

    private static LibrePoint FormPoint(Form form, ListView list, Point point)
    {
        Point result = form.PointToClient(list.PointToScreen(point));
        return new(result.X, result.Y);
    }

    private static void ClickList(HeadlessPlatform platform, Form form, ListView list, Point point,
        LibreInputModifiers modifiers = LibreInputModifiers.None)
    {
        LibrePoint position = FormPoint(form, list, point);
        platform.SendInput(LibreInputEventKind.PointerMove, modifiers, position: position);
        platform.SendInput(LibreInputEventKind.PointerDown, modifiers, position: position, button: LibrePointerButton.Primary);
        platform.SendInput(LibreInputEventKind.PointerUp, modifiers, position: position, button: LibrePointerButton.Primary);
    }

    private static void DragList(HeadlessPlatform platform, Form form, ListView list, Point from, Point to)
    {
        platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, from));
        platform.SendInput(LibreInputEventKind.PointerDown, position: FormPoint(form, list, from), button: LibrePointerButton.Primary);
        platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, new((from.X + to.X) / 2, to.Y)), button: LibrePointerButton.Primary);
        platform.SendInput(LibreInputEventKind.PointerMove, position: FormPoint(form, list, to), button: LibrePointerButton.Primary);
        platform.SendInput(LibreInputEventKind.PointerUp, position: FormPoint(form, list, to), button: LibrePointerButton.Primary);
    }

    private static void RunListView(View view, int count, Action<HeadlessPlatform, Form, ListView> action)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(360, 260), AutoScaleMode = AutoScaleMode.None, ShowIcon = false };
        using ListView list = new() { Bounds = new Rectangle(10, 10, 320, 230), View = view, HideSelection = false };
        list.Columns.Add("First", 100);
        list.Columns.Add("Second", 100);
        for (int i = 0; i < count; i++)
        {
            list.Items.Add(new ListViewItem(["Row " + i, "Sub " + i]));
        }

        form.Controls.Add(list);
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        action(platform, form, list);
    }
}
