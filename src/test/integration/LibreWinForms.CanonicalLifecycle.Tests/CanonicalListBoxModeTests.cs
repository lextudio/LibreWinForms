// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void ListBoxExtendedSelectionUsesClickControlShiftAndDrag()
    {
        RunPortableListBox((platform, owner, list) =>
        {
            list.SelectionMode = SelectionMode.MultiExtended;
            list.Focus();
            int changes = 0;
            list.SelectedIndexChanged += (_, _) => changes++;
            PressRow(platform, owner, list, 1);
            Assert.Equal([1], list.SelectedIndices.Cast<int>());
            PressRow(platform, owner, list, 2, LibreInputModifiers.Control);
            Assert.Equal([1, 2], list.SelectedIndices.Cast<int>());
            PressRow(platform, owner, list, 0, LibreInputModifiers.Shift);
            Assert.Equal([0, 1, 2], list.SelectedIndices.Cast<int>());
            PressRow(platform, owner, list, 1);
            Assert.Equal([1], list.SelectedIndices.Cast<int>());
            Assert.Equal(4, changes);

            // Dragging below the list goes on by a row and scrolls.
            Point start = InForm(owner, list, list.GetItemRectangle(1).Location + new Size(2, 2));
            SendPointer(platform, owner, LibreInputEventKind.PointerDown, start);
            SendPointer(platform, owner, LibreInputEventKind.PointerMove, start + new Size(0, list.ItemHeight));
            SendPointer(platform, owner, LibreInputEventKind.PointerMove, start + new Size(0, list.ItemHeight * 5));
            SendPointer(platform, owner, LibreInputEventKind.PointerUp, start + new Size(0, list.ItemHeight * 5));
            Assert.Equal([1, 2, 3], list.SelectedIndices.Cast<int>());
            Assert.Equal(1, list.TopIndex);

            SendDropdownKey(platform, owner, LibreKey.Down);
            Assert.Equal([4], list.SelectedIndices.Cast<int>());
            SendDropdownKey(platform, owner, LibreKey.End);
            Assert.Equal([11], list.SelectedIndices.Cast<int>());
            Assert.Equal(9, list.TopIndex);
            list.SetSelected(3, true);
            Assert.Equal([3, 11], list.SelectedIndices.Cast<int>());
            list.ClearSelected();
            Assert.Empty(list.SelectedItems);
        });
    }

    [Fact]
    public void ListBoxSimpleSelectionTogglesAndNoneSelectsNothing()
    {
        RunPortableListBox((platform, owner, list) =>
        {
            list.SelectionMode = SelectionMode.MultiSimple;
            list.Focus();
            PressRow(platform, owner, list, 0);
            PressRow(platform, owner, list, 2);
            Assert.Equal([0, 2], list.SelectedIndices.Cast<int>());
            PressRow(platform, owner, list, 0);
            Assert.Equal([2], list.SelectedIndices.Cast<int>());
            SendDropdownKey(platform, owner, LibreKey.Down);
            Assert.Equal([2], list.SelectedIndices.Cast<int>());
            SendDropdownKey(platform, owner, LibreKey.Space);
            Assert.Equal([1, 2], list.SelectedIndices.Cast<int>());

            list.SelectionMode = SelectionMode.None;
            PressRow(platform, owner, list, 1);
            SendDropdownKey(platform, owner, LibreKey.Down);
            Assert.Empty(list.SelectedIndices);
        });
    }

    [Fact]
    public void ListBoxOwnerDrawsRowsWithTheirOwnHeights()
    {
        RunPortableListBox((platform, owner, list) =>
        {
            List<int> measured = [];
            list.MeasureItem += (_, e) =>
            {
                measured.Add(e.Index);
                e.ItemHeight = 10 + e.Index;
            };
            Dictionary<int, (Rectangle Bounds, DrawItemState State)> drawn = [];
            list.DrawItem += (_, e) =>
            {
                drawn[e.Index] = (e.Bounds, e.State);
                e.DrawBackground();
                e.DrawFocusRectangle();
            };
            list.DrawMode = DrawMode.OwnerDrawVariable;
            list.Size = new Size(140, 35);
            Assert.Equal(Enumerable.Range(0, 12), measured);
            Assert.Equal(new Rectangle(0, 21, 140 - SystemInformation.VerticalScrollBarWidth, 12), list.GetItemRectangle(2));
            Assert.Equal(2, list.IndexFromPoint(3, 32));
            Assert.Equal(13, list.GetItemHeight(3));
            list.SelectedIndex = 11;
            Assert.Equal(11, list.TopIndex);
            list.TopIndex = 0;
            list.SelectedIndex = 1;
            list.Items.Insert(0, "first");
            Assert.Equal(13, measured.Count);
            Assert.Equal(11, list.GetItemHeight(2));
            list.Items.RemoveAt(0);
            using Bitmap bitmap = new(owner.Width, owner.Height);
            owner.DrawToBitmap(bitmap, new(Point.Empty, owner.Size));
            Assert.Equal([0, 1, 2, 3], drawn.Keys.Order());
            Assert.Equal(new Rectangle(0, 10, 140 - SystemInformation.VerticalScrollBarWidth, 11), drawn[1].Bounds);
            Assert.Equal(DrawItemState.Selected, drawn[1].State & DrawItemState.Selected);

            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = 17;
            Assert.Equal(34, list.GetItemRectangle(2).Y);
        });
    }

    [Fact]
    public void ListBoxShowsColumnsAndScrollsThemByColumn()
    {
        RunPortableListBox((platform, owner, list) =>
        {
            list.MultiColumn = true;
            list.ColumnWidth = 50;
            int bar = SystemInformation.HorizontalScrollBarHeight;
            list.Height = list.ItemHeight * 3 + bar;
            list.Focus();
            Assert.Equal(new Rectangle(50, list.ItemHeight, 50, list.ItemHeight), list.GetItemRectangle(4));
            Assert.Equal(4, list.IndexFromPoint(51, list.ItemHeight + 1));
            Assert.Equal(ListBox.NoMatches, list.IndexFromPoint(51, list.Height - 2));
            list.SelectedIndex = 1;
            SendDropdownKey(platform, owner, LibreKey.Right);
            SendDropdownKey(platform, owner, LibreKey.Right);
            Assert.Equal(7, list.SelectedIndex);
            Assert.Equal(3, list.TopIndex);

            // A press at the end of the bar goes on, and is no click on the list.
            int events = 0;
            list.MouseDown += (_, _) => events++;
            list.Click += (_, _) => events++;
            list.MouseUp += (_, _) => events++;
            Point end = InForm(owner, list, new Point(list.Width - 2, list.Height - 2));
            SendPointer(platform, owner, LibreInputEventKind.PointerDown, end);
            SendPointer(platform, owner, LibreInputEventKind.PointerUp, end);
            Assert.Equal((6, 7, 0), (list.TopIndex, list.SelectedIndex, events));
        });
    }

    [Fact]
    public void ListBoxScrollBarsMoveTheRows()
    {
        RunPortableListBox((platform, owner, list) =>
        {
            list.HorizontalScrollbar = true;
            list.HorizontalExtent = 400;
            list.Height = list.ItemHeight * 8 + SystemInformation.HorizontalScrollBarHeight;
            int arrow = SystemInformation.VerticalScrollBarWidth;
            int viewport = list.Width - SystemInformation.VerticalScrollBarWidth;
            Assert.Equal(new Rectangle(0, 0, viewport, list.ItemHeight), list.GetItemRectangle(0));

            Drag(new Point(arrow + 3, list.Height - 3), new Point(500, list.Height - 3));
            Assert.Equal(viewport - 400, list.GetItemRectangle(0).X);
            Assert.Equal(viewport, list.GetItemRectangle(0).Right);
            Drag(new Point(list.Width - 3, arrow + 3), new Point(list.Width - 3, 500));
            Assert.Equal(4, list.TopIndex);
            Drag(new Point(list.Width - 3, list.ItemHeight * 8 - arrow - 3), new Point(list.Width - 3, -500));
            Assert.Equal(0, list.TopIndex);
            // The arrow at the end moves the list by one row.
            Drag(new Point(list.Width - 3, list.ItemHeight * 8 - 3), new Point(list.Width - 3, list.ItemHeight * 8 - 3));
            Assert.Equal(1, list.TopIndex);
            list.HorizontalScrollbar = false;
            Assert.Equal(0, list.GetItemRectangle(0).X);

            list.Items.Clear();
            list.Items.Add("one");
            Assert.Equal(list.Width, list.GetItemRectangle(0).Width);
            list.ScrollAlwaysVisible = true;
            Assert.Equal(viewport, list.GetItemRectangle(0).Width);
            list.RightToLeft = RightToLeft.Yes;
            Assert.Equal(list.Width - viewport, list.GetItemRectangle(0).X);

            void Drag(Point from, Point to)
            {
                SendPointer(platform, owner, LibreInputEventKind.PointerDown, InForm(owner, list, from));
                SendPointer(platform, owner, LibreInputEventKind.PointerMove, InForm(owner, list, to));
                SendPointer(platform, owner, LibreInputEventKind.PointerUp, InForm(owner, list, to));
            }
        });
    }

    /// <summary>
    ///  The buttons of each style paint while the pointer is over them, while they are pressed and when they have the focus.
    /// </summary>
    [Theory]
    [InlineData(VisualStyleStateNone)]
    [InlineData(VisualStyleStateAll)]
    public void ButtonsOfEachStylePaintInEachState(int styles)
    {
        System.Windows.Forms.VisualStyles.VisualStyleState previous = Application.VisualStyleState;
        Application.VisualStyleState = (System.Windows.Forms.VisualStyles.VisualStyleState)styles;
        try
        {
            HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
            using Form owner = new() { ShowIcon = false, ClientSize = new Size(300, 420) };
            int y = 0;
            foreach (FlatStyle style in Enum.GetValues<FlatStyle>())
            {
                foreach (ButtonBase button in new ButtonBase[] { new Button(), new CheckBox { ThreeState = true }, new RadioButton() })
                {
                    button.Text = "Text";
                    button.FlatStyle = style;
                    button.BackColor = Color.Olive;
                    button.Bounds = new(10, y, 120, 30);
                    y += 34;
                    owner.Controls.Add(button);
                }
            }

            owner.Show();
            platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
            using Bitmap bitmap = new(owner.Width, owner.Height);
            LibreInputEventKind[] kinds =
            [
                LibreInputEventKind.PointerMove, LibreInputEventKind.PointerDown, LibreInputEventKind.PointerUp,
                LibreInputEventKind.PointerDown, LibreInputEventKind.PointerUp
            ];
            DrawByRenderers(bitmap);
            foreach (Control button in owner.Controls.Cast<Control>().ToArray())
            {
                Point point = InForm(owner, button, new Point(8, 15));
                foreach (LibreInputEventKind kind in kinds)
                {
                    SendPointer(platform, owner, kind, point);
                    owner.DrawToBitmap(bitmap, new(Point.Empty, owner.Size));
                }

                Assert.True(button.Focused);
            }
        }
        finally
        {
            Application.VisualStyleState = previous;
        }
    }

    private static void DrawByRenderers(Bitmap bitmap)
    {
        using Graphics graphics = Graphics.FromImage(bitmap);
        Rectangle bounds = new(0, 0, 100, 40);
        RadioButtonRenderer.DrawRadioButton(graphics, Point.Empty, System.Windows.Forms.VisualStyles.RadioButtonState.CheckedNormal);
        RadioButtonRenderer.DrawRadioButton(graphics, Point.Empty, bounds, "Text", SystemFonts.DefaultFont, focused: false,
            System.Windows.Forms.VisualStyles.RadioButtonState.CheckedNormal);
        GroupBoxRenderer.DrawGroupBox(graphics, bounds, "Text", SystemFonts.DefaultFont, System.Windows.Forms.VisualStyles.GroupBoxState.Normal);
        using DataGridView grid = new() { AllowUserToAddRows = false, Size = new(300, 200) };
        foreach (FlatStyle style in Enum.GetValues<FlatStyle>())
        {
            grid.Columns.Add(new DataGridViewCheckBoxColumn { FlatStyle = style, Width = 30 });
            grid.Columns.Add(new DataGridViewButtonColumn { FlatStyle = style, Width = 30 });
        }

        grid.Rows.Add(true, "a", true, "b", true, "c", true, "d");
        grid.DrawToBitmap(bitmap, new(Point.Empty, grid.Size));
    }

    private const int VisualStyleStateNone = 0;
    private const int VisualStyleStateAll = 3;

    private static Point InForm(Form owner, Control control, Point point) => owner.PointToClient(control.PointToScreen(point));

    [Fact]
    public void BoundListsKeepTheirSelectionWhenTheListIsReset()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        ListControl[] lists =
        [
            new ListBox(), new CheckedListBox(),
            new ComboBox(), new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }
        ];
        foreach (ListControl list in lists)
        {
            using Form owner = new() { ShowIcon = false };
            System.ComponentModel.BindingList<string> data = ["a", "b", "c"];
            list.DataSource = data;
            owner.Controls.Add(list);
            owner.Show();
            Assert.Equal(0, list.SelectedIndex);
            list.SelectedIndex = 1;
            data.ResetBindings();
            Assert.Equal(1, list.SelectedIndex);
            data.Add("d");
            data[1] = "changed";
            Assert.Equal(1, list.SelectedIndex);
            Assert.Equal("changed", list.SelectedValue);
            data.RemoveAt(0);
            Assert.Equal("changed", list.SelectedValue);
        }
    }

    private static void SendPointer(HeadlessPlatform platform, Form owner, LibreInputEventKind kind, Point point,
        LibreInputModifiers modifiers = LibreInputModifiers.None)
        => platform.SendControlInput(owner, new(kind, 1, modifiers, LibreKey.Unknown, null, new(point.X, point.Y), default,
            kind == LibreInputEventKind.PointerMove ? LibrePointerButton.None : LibrePointerButton.Primary));

    private static void PressRow(HeadlessPlatform platform, Form owner, ListBox list, int index, LibreInputModifiers modifiers = LibreInputModifiers.None)
    {
        Point point = InForm(owner, list, list.GetItemRectangle(index).Location + new Size(2, 2));
        SendPointer(platform, owner, LibreInputEventKind.PointerDown, point, modifiers);
        SendPointer(platform, owner, LibreInputEventKind.PointerUp, point, modifiers);
    }
}
