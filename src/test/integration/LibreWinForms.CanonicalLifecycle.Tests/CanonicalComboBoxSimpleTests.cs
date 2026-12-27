// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void SimpleComboBoxShowsAListThatFollowsItsItemsAndSelection()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false };
        using ComboBox combo = new() { DropDownStyle = ComboBoxStyle.Simple, Size = new Size(120, 120) };
        combo.Items.AddRange(["One", "Two", "Three"]);
        owner.Controls.Add(combo);
        owner.Show();

        ListBox list = combo.Controls.OfType<ListBox>().Single();
        TextBox edit = combo.Controls.OfType<TextBox>().Single();
        Assert.True(list.Visible);
        Assert.True(list.Top >= edit.Bottom);
        combo.Items.Insert(1, "New");
        combo.Items.RemoveAt(0);
        Assert.Equal(["New", "Two", "Three"], list.Items.Cast<string>());

        combo.SelectedIndex = 1;
        Assert.Equal(1, list.SelectedIndex);
        Assert.Equal("Two", edit.Text);

        int committed = 0;
        combo.SelectionChangeCommitted += (_, _) => committed++;
        list.SelectedIndex = 2;
        Assert.Equal((2, "Three", 1), (combo.SelectedIndex, edit.Text, committed));

        edit.Text = "other";
        Assert.Equal((-1, -1, "other"), (combo.SelectedIndex, list.SelectedIndex, combo.Text));
        combo.Items.Clear();
        Assert.Empty(list.Items);
    }

    [Theory]
    [InlineData(FlatStyle.Flat)]
    [InlineData(FlatStyle.Popup)]
    public void FlatComboBoxDrawsItsFlatButton(FlatStyle style)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using ComboBox combo = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = style, Size = new Size(120, 24) };
        using Bitmap picture = new(combo.Width, combo.Height);
        combo.DrawToBitmap(picture, new Rectangle(Point.Empty, combo.Size));
        int button = combo.Width - 4;
        Assert.Equal(PortableSystemColor.Resolve(SystemColors.Control).ToArgb(), picture.GetPixel(button, 3).ToArgb());
        Assert.Equal(PortableSystemColor.Resolve(SystemColors.Window).ToArgb(), picture.GetPixel(0, 5).ToArgb());
    }
}
