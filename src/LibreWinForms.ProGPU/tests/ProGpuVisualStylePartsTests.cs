// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

// The color mode is that of the process.
[CollectionDefinition("System colors", DisableParallelization = true)]
public sealed class SystemColorsCollection;

/// <summary>Every part shows its glyph and its state, at 100 and at 150 percent.</summary>
[Collection("System colors")]
public sealed class ProGpuVisualStylePartsTests
{
    private static readonly Color s_back = Color.Magenta;

    [Theory]
    [InlineData(13)]
    [InlineData(20)]
    public void CheckBoxAndRadioButtonShowWhatIsChosen(int size)
    {
        Rectangle middle = new(size / 4, size / 4, size - (2 * (size / 4)), size - (2 * (size / 4)));
        for (int kind = 0; kind < 4; kind++)
        {
            using Bitmap empty = Draw("BUTTON", 3, 1 + kind, size, size);
            using Bitmap check = Draw("BUTTON", 3, 5 + kind, size, size);
            using Bitmap mixed = Draw("BUTTON", 3, 9 + kind, size, size);
            Differences(empty, empty, middle).Should().Be(0);
            Differences(empty, check, middle).Should().BeGreaterThan(size);
            Differences(empty, mixed, middle).Should().BeGreaterThan(size);
            Differences(check, mixed, middle).Should().BeGreaterThan(size);

            using Bitmap open = Draw("BUTTON", 2, 1 + kind, size, size);
            using Bitmap chosen = Draw("BUTTON", 2, 5 + kind, size, size);
            Differences(open, chosen, middle).Should().BeGreaterThan(size);
            // A circle: the corners show what is behind it.
            open.GetPixel(0, 0).ToArgb().Should().Be(s_back.ToArgb());
        }
    }

    [Theory]
    [InlineData("BUTTON", 1, 4)]
    [InlineData("BUTTON", 2, 8)]
    [InlineData("BUTTON", 3, 12)]
    [InlineData("SPIN", 1, 4)]
    [InlineData("SPIN", 2, 4)]
    [InlineData("COMBOBOX", 1, 4)]
    [InlineData("COMBOBOX", 4, 4)]
    [InlineData("TAB", 1, 3)]
    [InlineData("TRACKBAR", 3, 5)]
    [InlineData("TRACKBAR", 5, 5)]
    [InlineData("TOOLBAR", 1, 3)]
    public void EveryStateLooksDifferent(string className, int part, int states)
    {
        HashSet<string> pictures = [];
        for (int state = 1; state <= states; state++)
        {
            using Bitmap picture = Draw(className, part, state, 18, 18);
            pictures.Add(string.Join(',', Pixels(picture)));
        }

        // A focused text box or combo box has the line of a hot one.
        pictures.Count.Should().BeGreaterThanOrEqualTo(className == "COMBOBOX" && part == 4 ? 3 : states);
    }

    /// <summary>Every state of the parts with a face is dark, and what is drawn on it is light.</summary>
    [Theory]
    [InlineData("BUTTON", 1, 4, true)]
    [InlineData("BUTTON", 2, 8, true)]
    [InlineData("BUTTON", 3, 12, true)]
    [InlineData("COMBOBOX", 1, 3, true)]
    [InlineData("COMBOBOX", 4, 4, true)]
    [InlineData("EDIT", 1, 6, true)]
    [InlineData("HEADER", 1, 3, false)]
    [InlineData("SCROLLBAR", 1, 16, false)]
    [InlineData("SCROLLBAR", 3, 4, false)]
    [InlineData("SCROLLBAR", 6, 4, false)]
    [InlineData("SPIN", 1, 3, true)]
    [InlineData("STATUS", 1, 1, false)]
    [InlineData("TAB", 1, 4, false)]
    [InlineData("TAB", 9, 1, false)]
    [InlineData("TREEVIEW", 2, 2, true)]
    public void DarkModeHasDarkFaces(string className, int part, int states, bool hasLine)
    {
#pragma warning disable SYSLIB5002
        SystemColors.UseAlternativeColorSet = true;
        try
        {
            for (int state = 1; state <= states; state++)
            {
                using Bitmap picture = Draw(className, part, state, 18, 18);
                int[] levels = [.. Enumerable.Range(0, 18 * 18).Select(i => picture.GetPixel(i % 18, i / 18))
                    .Where(color => color.ToArgb() != s_back.ToArgb()).Select(color => (int)color.G)];
                Array.Sort(levels);
                levels[levels.Length / 4].Should().BeLessThan(90, $"state {state} has a dark face");
                if (hasLine) levels[^1].Should().BeGreaterThan(95, $"state {state} has a line that shows");
            }
        }
        finally
        {
            SystemColors.UseAlternativeColorSet = false;
        }
#pragma warning restore SYSLIB5002
    }

    [Theory]
    [InlineData(17, 9)]
    [InlineData(26, 14)]
    public void ArrowsPointTheirWay(int width, int height)
    {
        Wide("SPIN", 1).Should().BeLessThan(0, "the point is above");
        Wide("SPIN", 2).Should().BeGreaterThan(0, "the point is below");
        Wide("COMBOBOX", 1).Should().BeGreaterThan(0);
        High("SPIN", 3).Should().BeGreaterThan(0, "the point is at the right");
        High("SPIN", 4).Should().BeLessThan(0, "the point is at the left");

        // Glyph pixels of the first half minus those of the second.
        int Wide(string className, int part)
        {
            using Bitmap picture = Draw(className, part, 1, width, height);
            int[] rows = [.. Enumerable.Range(1, height - 2).Select(y => Enumerable.Range(1, width - 2).Count(x => IsGlyph(picture, x, y)))];
            int[] used = [.. rows.Where(count => count > 0)];
            used.Length.Should().BeGreaterThan(1);
            return used[0] - used[^1];
        }

        int High(string className, int part)
        {
            using Bitmap picture = Draw(className, part, 1, height, width);
            int[] columns = [.. Enumerable.Range(1, height - 2).Select(x => Enumerable.Range(1, width - 2).Count(y => IsGlyph(picture, x, y)))];
            int[] used = [.. columns.Where(count => count > 0)];
            used.Length.Should().BeGreaterThan(1);
            return used[0] - used[^1];
        }
    }

    [Theory]
    [InlineData("BUTTON", 4, 1)]
    [InlineData("TOOLBAR", 1, 1)]
    [InlineData("TOOLBAR", 5, 1)]
    [InlineData("REBAR", 1, 1)]
    [InlineData("STATUS", 3, 1)]
    [InlineData("HEADER", 4, 1)]
    public void PartsWithoutAFaceLeaveTheirBackground(string className, int part, int state)
    {
        var service = new ProGpuVisualStyleService();
        service.IsBackgroundPartiallyTransparent(className, part, state).Should().BeTrue();
        using Bitmap picture = Draw(className, part, state, 24, 24);
        picture.GetPixel(4, 4).ToArgb().Should().Be(s_back.ToArgb());
    }

    [Fact]
    public void ATabIsOpenTowardsItsPage()
    {
        using Bitmap tab = Draw("TAB", 1, 3, 40, 20);
        using Bitmap pane = Draw("TAB", 9, 1, 40, 20);
        tab.GetPixel(20, 0).ToArgb().Should().NotBe(tab.GetPixel(20, 10).ToArgb());
        tab.GetPixel(20, 19).ToArgb().Should().Be(tab.GetPixel(20, 10).ToArgb());
        tab.GetPixel(20, 10).ToArgb().Should().Be(pane.GetPixel(20, 10).ToArgb());
        pane.GetPixel(20, 19).ToArgb().Should().NotBe(pane.GetPixel(20, 10).ToArgb());
    }

    [Fact]
    public void ProgressExpanderAndSortArrowHaveTheirGlyphs()
    {
        using Bitmap bar = Draw("PROGRESS", 1, 1, 20, 12);
        using Bitmap chunk = Draw("PROGRESS", 3, 1, 20, 12);
        chunk.GetPixel(10, 6).G.Should().BeGreaterThan(chunk.GetPixel(10, 6).R);
        bar.GetPixel(10, 6).ToArgb().Should().NotBe(chunk.GetPixel(10, 6).ToArgb());

        Rectangle all = new(0, 0, 9, 9);
        using Bitmap closed = Draw("TREEVIEW", 2, 1, 9, 9);
        using Bitmap open = Draw("TREEVIEW", 2, 2, 9, 9);
        Differences(closed, open, all).Should().Be(4, "a plus has four pixels more than a minus");

        using Bitmap up = Draw("HEADER", 4, 1, 9, 9);
        using Bitmap down = Draw("HEADER", 4, 2, 9, 9);
        Differences(up, down, all).Should().BeGreaterThan(0);
    }

    [Theory]
    [InlineData(LibreTextFormat.Default, true)]
    [InlineData(LibreTextFormat.Right, false)]
    [InlineData(LibreTextFormat.RightToLeft, true)]
    [InlineData(LibreTextFormat.RightToLeft | LibreTextFormat.Right, false)]
    public void LeftAndRightDoNotFollowTheReadingDirection(LibreTextFormat format, bool isLeft)
    {
        using Font font = new(FontFamily.GenericSansSerif, 14, GraphicsUnit.Pixel);
        using var picture = new Bitmap(200, 30);
        using (Graphics graphics = Graphics.FromImage(picture))
        {
            graphics.Clear(Color.White);
            new ProGpuTextRendererService().DrawText(graphics, "text", font, new Rectangle(0, 0, 200, 30), Color.Black, Color.Empty,
                format | LibreTextFormat.SingleLine);
        }

        int Dark(int from) => Enumerable.Range(from, 100).Sum(x => Enumerable.Range(0, 30).Count(y => picture.GetPixel(x, y).R < 128));
        (Dark(0) > 0).Should().Be(isLeft);
        (Dark(100) > 0).Should().Be(!isLeft);
    }

    private static Bitmap Draw(string className, int part, int state, int width, int height)
    {
        var picture = new Bitmap(width, height);
        using Graphics graphics = Graphics.FromImage(picture);
        graphics.Clear(s_back);
        new ProGpuVisualStyleService().DrawBackground(graphics, className, part, state, new Rectangle(0, 0, width, height), null);
        return picture;
    }

    private static bool IsGlyph(Bitmap picture, int x, int y) => picture.GetPixel(x, y) is { R: < 90, G: < 90, B: < 90 };

    private static IEnumerable<int> Pixels(Bitmap picture)
        => Enumerable.Range(0, picture.Width * picture.Height).Select(i => picture.GetPixel(i % picture.Width, i / picture.Width).ToArgb());

    private static int Differences(Bitmap one, Bitmap other, Rectangle where)
    {
        int count = 0;
        for (int y = where.Top; y < where.Bottom; y++)
        {
            for (int x = where.Left; x < where.Right; x++)
            {
                count += one.GetPixel(x, y) == other.GetPixel(x, y) ? 0 : 1;
            }
        }

        return count;
    }
}
