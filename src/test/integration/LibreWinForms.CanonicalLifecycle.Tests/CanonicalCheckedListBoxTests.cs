// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CheckedListBoxDrawsItsBoxesAndTexts(bool flat, bool compatibleText)
    {
        // The themed boxes of the headless platform look the same in every state.
        VisualStyleState styles = Application.VisualStyleState;
        Application.VisualStyleState = VisualStyleState.NoneEnabled;
        try
        {
            CheckedListBoxDraws(flat, compatibleText);
        }
        finally
        {
            Application.VisualStyleState = styles;
        }
    }

    private static void CheckedListBoxDraws(bool flat, bool compatibleText)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using PaintableCheckedListBox list = new() { BorderStyle = BorderStyle.None, IntegralHeight = false, ThreeDCheckBoxes = !flat, UseCompatibleTextRendering = compatibleText };
        list.Items.Add("one", isChecked: false);
        list.Items.Add("two", isChecked: true);
        list.Items.Add("three", CheckState.Indeterminate);
        list.Size = new Size(140, list.ItemHeight * 3);
        _ = list.Handle;
        list.GetItemRectangle(1).Should().Be(new Rectangle(0, list.ItemHeight, 140, list.ItemHeight));
        list.IndexFromPoint(1, list.ItemHeight * 2).Should().Be(2);
        platform.TextDrawStrings.Clear();

        using Bitmap before = list.PaintContent();
        platform.TextDrawStrings.Should().Equal(compatibleText ? [] : ["one", "two", "three"]);
        list.SetItemChecked(0, true);
        list.SetItemChecked(1, false);
        using Bitmap after = list.PaintContent();

        int box = list.ItemHeight;
        BoxDiffers(before, after, 0).Should().BeTrue();
        BoxDiffers(before, after, 1).Should().BeTrue();
        BoxDiffers(before, after, 2).Should().BeFalse();
        list.CheckedItems.Cast<object>().Should().Equal("one", "three");

        bool BoxDiffers(Bitmap left, Bitmap right, int row)
        {
            for (int y = row * box; y < (row + 1) * box; y++)
                for (int x = 0; x < 16; x++)
                    if (left.GetPixel(x, y) != right.GetPixel(x, y))
                        return true;
            return false;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckedListBoxTogglesByMouseAndSpace(bool checkOnClick)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false };
        using CheckedListBox list = new()
        {
            BorderStyle = BorderStyle.None, IntegralHeight = false, Location = new Point(12, 12), CheckOnClick = checkOnClick,
        };
        list.Items.AddRange(["one", "two", "three"]);
        list.Size = new Size(140, list.ItemHeight * 3);
        owner.Controls.Add(list);
        owner.Show();
        platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
        list.Focus().Should().BeTrue();
        List<string> events = [];
        list.ItemCheck += (_, e) => events.Add($"{e.Index}:{e.CurrentValue}>{e.NewValue}");

        Click(1);
        list.SelectedIndex.Should().Be(1);
        list.GetItemChecked(1).Should().Be(checkOnClick);
        Click(1);
        list.GetItemChecked(1).Should().Be(!checkOnClick);

        // The arrow keys only select.
        events.Clear();
        SendDropdownKey(platform, owner, LibreKey.Down);
        list.SelectedIndex.Should().Be(2);
        events.Should().BeEmpty();
        SendDropdownText(platform, owner, " ");
        list.GetItemChecked(2).Should().BeTrue();
        events.Should().Equal("2:Unchecked>Checked");

        void Click(int index)
        {
            Rectangle row = list.GetItemRectangle(index);
            Point point = owner.PointToClient(list.PointToScreen(new Point(row.X + 4, row.Y + 4)));
            foreach (LibreInputEventKind kind in new[] { LibreInputEventKind.PointerDown, LibreInputEventKind.PointerUp })
                platform.SendControlInput(owner, new LibreInputEvent(kind, 1, LibreInputModifiers.None,
                    LibreKey.Unknown, null, new LibrePoint(point.X, point.Y), default, LibrePointerButton.Primary));
        }
    }

    [Fact]
    public void CheckedListBoxFontAndColorChangeAfterItsHandle()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using CheckedListBox list = new() { BorderStyle = BorderStyle.None, IntegralHeight = false, Size = new Size(160, 150) };
        list.Items.AddRange(["one", "two"]);
        _ = list.Handle;
        using Font font = new(FontFamily.GenericSansSerif, 23);
        list.Font = font;
        list.BackColor = Color.Beige;
        list.ItemHeight.Should().BeGreaterThanOrEqualTo(font.Height);
        list.GetItemHeight(0).Should().Be(list.ItemHeight);
        list.GetItemRectangle(1).Y.Should().Be(list.ItemHeight);
    }

    private sealed class PaintableCheckedListBox : CheckedListBox
    {
        internal Bitmap PaintContent()
        {
            Bitmap target = new(Width, Height);
            using Graphics graphics = Graphics.FromImage(target);
            using PaintEventArgs args = new(graphics, ClientRectangle);
            OnPaint(args);
            return target;
        }
    }
}
