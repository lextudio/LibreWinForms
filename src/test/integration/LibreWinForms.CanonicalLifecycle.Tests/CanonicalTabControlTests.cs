// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Theory]
    [InlineData(TabAlignment.Top)]
    [InlineData(TabAlignment.Bottom)]
    [InlineData(TabAlignment.Left)]
    [InlineData(TabAlignment.Right)]
    public void TabControl_PaintsItsHeadersAndTakesTheMouseAndTheKeys(TabAlignment alignment)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ShowIcon = false, ClientSize = new Size(300, 200) };
        using TabControl tabs = new() { Bounds = new Rectangle(0, 0, 300, 200), Alignment = alignment };
        tabs.TabPages.AddRange([new TabPage("one"), new TabPage("two"), new TabPage("three")]);
        owner.Controls.Add(tabs);
        owner.Show();
        platform.SendFormInput(owner, LibreInputEventKind.FocusGained);

        using (Bitmap picture = new(300, 200))
        {
            tabs.DrawToBitmap(picture, new Rectangle(0, 0, 300, 200));
            for (int i = 0; i < 3; i++)
            {
                Rectangle header = tabs.GetTabRect(i);
                HashSet<int> colors = [];
                for (int y = header.Top + 3; y < header.Bottom - 3; y++)
                {
                    for (int x = header.Left + 3; x < header.Right - 3; x++)
                    {
                        colors.Add(picture.GetPixel(x, y).ToArgb());
                    }
                }

                Assert.True(colors.Count > 1, $"header {i} has no text");
            }
        }

        int selecting = 0;
        tabs.Selecting += (_, e) => e.Cancel = ++selecting == 2;
        Click(2);
        Assert.Equal(2, tabs.SelectedIndex);
        Click(1);
        Assert.Equal(2, tabs.SelectedIndex);
        Click(1);
        Assert.Equal(1, tabs.SelectedIndex);

        tabs.Focus();
        Key(LibreKey.Right);
        Assert.Equal(2, tabs.SelectedIndex);
        Key(LibreKey.Right);
        Assert.Equal(2, tabs.SelectedIndex);
        Key(LibreKey.Home);
        Assert.Equal(0, tabs.SelectedIndex);

        void Click(int index)
        {
            Rectangle header = tabs.GetTabRect(index);
            LibrePoint point = new(header.X + (header.Width / 2), header.Y + (header.Height / 2));
            platform.SendInput(LibreInputEventKind.PointerDown, position: point, button: LibrePointerButton.Primary);
            platform.SendInput(LibreInputEventKind.PointerUp, position: point, button: LibrePointerButton.Primary);
        }

        void Key(LibreKey key)
        {
            platform.SendInput(LibreInputEventKind.KeyDown, key: key);
            platform.SendInput(LibreInputEventKind.KeyUp, key: key);
        }
    }

    [Fact]
    public void VisualStyleGlyphsHaveTheSizeOfTheirWindow()
    {
        if (RunDpiCaseInNewProcess()) return;
        HeadlessPlatform platform = PrepareFontAutoScalePlatform(1.5, HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        using Form owner = new() { ShowIcon = false, ClientSize = new Size(400, 300) };
        using CheckBox check = new() { Text = "check", Bounds = new Rectangle(0, 0, 200, 60) };
        using RadioButton radio = new() { Text = "radio", Bounds = new Rectangle(0, 100, 200, 60) };
        owner.Controls.AddRange([check, radio]);
        owner.Show();
        Assert.Equal(144, check.DeviceDpi);
        platform.ScrollBarPaintCalls = [];
        using Bitmap picture = new(200, 60);
        check.DrawToBitmap(picture, new Rectangle(0, 0, 200, 60));
        radio.DrawToBitmap(picture, new Rectangle(0, 0, 200, 60));

        // The parts of the test platform measure 21 by 22 at 96 dpi.
        Size expected = check.LogicalToDeviceUnits(new Size(21, 22));
        Assert.Contains(platform.ScrollBarPaintCalls, call => call.Item1 == "BUTTON" && call.Item2 == 3 && call.Item4.Size == expected);
        Assert.Contains(platform.ScrollBarPaintCalls, call => call.Item1 == "BUTTON" && call.Item2 == 2 && call.Item4.Size == expected);
    }
}
