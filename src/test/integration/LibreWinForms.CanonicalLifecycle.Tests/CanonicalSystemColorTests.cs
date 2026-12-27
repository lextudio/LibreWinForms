// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Theory]
    [InlineData(KnownColor.ActiveBorder, 0xB4B4B4)]
    [InlineData(KnownColor.ActiveCaption, 0x99B4D1)]
    [InlineData(KnownColor.ActiveCaptionText, 0x000000)]
    [InlineData(KnownColor.AppWorkspace, 0xABABAB)]
    [InlineData(KnownColor.ButtonFace, 0xF0F0F0)]
    [InlineData(KnownColor.ButtonHighlight, 0xFFFFFF)]
    [InlineData(KnownColor.ButtonShadow, 0xA0A0A0)]
    [InlineData(KnownColor.Control, 0xF0F0F0)]
    [InlineData(KnownColor.ControlDark, 0xA0A0A0)]
    [InlineData(KnownColor.ControlDarkDark, 0x696969)]
    [InlineData(KnownColor.ControlLight, 0xE3E3E3)]
    [InlineData(KnownColor.ControlLightLight, 0xFFFFFF)]
    [InlineData(KnownColor.ControlText, 0x000000)]
    [InlineData(KnownColor.Desktop, 0x000000)]
    [InlineData(KnownColor.GradientActiveCaption, 0xB9D1EA)]
    [InlineData(KnownColor.GradientInactiveCaption, 0xD7E4F2)]
    [InlineData(KnownColor.GrayText, 0x6D6D6D)]
    [InlineData(KnownColor.Highlight, 0x0078D7)]
    [InlineData(KnownColor.HighlightText, 0xFFFFFF)]
    [InlineData(KnownColor.HotTrack, 0x0066CC)]
    [InlineData(KnownColor.InactiveBorder, 0xF4F7FC)]
    [InlineData(KnownColor.InactiveCaption, 0xBFCDDB)]
    [InlineData(KnownColor.InactiveCaptionText, 0x000000)]
    [InlineData(KnownColor.Info, 0xFFFFE1)]
    [InlineData(KnownColor.InfoText, 0x000000)]
    [InlineData(KnownColor.Menu, 0xF0F0F0)]
    [InlineData(KnownColor.MenuBar, 0xF0F0F0)]
    [InlineData(KnownColor.MenuHighlight, 0x3399FF)]
    [InlineData(KnownColor.MenuText, 0x000000)]
    [InlineData(KnownColor.ScrollBar, 0xC8C8C8)]
    [InlineData(KnownColor.Window, 0xFFFFFF)]
    [InlineData(KnownColor.WindowFrame, 0x646464)]
    [InlineData(KnownColor.WindowText, 0x000000)]
    public void SystemColorsAreDrawnAsInTodaysWindows(KnownColor name, int rgb)
    {
        using Bitmap picture = new(1, 1);
        picture.SetPixel(0, 0, Color.FromKnownColor(name));
        Assert.Equal($"{rgb:X6}", $"{picture.GetPixel(0, 0).ToArgb() & 0xFFFFFF:X6}");
    }

    [Fact]
    public void BrushesPensAndCalculatedShadesUseTheSameSystemColors()
    {
        using Bitmap picture = new(12, 12);
        using (Graphics graphics = Graphics.FromImage(picture))
        {
            graphics.Clear(SystemColors.Control);
            graphics.FillRectangle(SystemBrushes.ControlDark, 2, 2, 4, 4);
            graphics.FillRectangle(SystemBrushes.Highlight, 8, 8, 4, 4);
        }

        Assert.Equal(0xF0F0F0, picture.GetPixel(0, 0).ToArgb() & 0xFFFFFF);
        Assert.Equal(0xA0A0A0, picture.GetPixel(4, 4).ToArgb() & 0xFFFFFF);
        Assert.Equal(0x0078D7, picture.GetPixel(10, 10).ToArgb() & 0xFFFFFF);

        // Between ControlDark and ControlDarkDark, which are gray today and were not before.
        Color shade = ControlPaint.Dark(SystemColors.Control, 0.5f);
        Assert.Equal((shade.R, shade.R), (shade.G, shade.B));

        using Panel panel = new() { Size = new Size(12, 12) };
        panel.CreateControl();
        panel.DrawToBitmap(picture, new Rectangle(0, 0, 12, 12));
        Assert.Equal(0xF0F0F0, picture.GetPixel(6, 6).ToArgb() & 0xFFFFFF);

        using var clone = (SolidBrush)SystemBrushes.Control.Clone();
        Assert.Equal(0xF0F0F0, clone.Color.ToArgb() & 0xFFFFFF);

        // A color of the program's own keeps its value, also when it equals one of the old system colors.
        picture.SetPixel(0, 0, Color.FromArgb(0xEC, 0xE9, 0xD8));
        Assert.Equal(0xECE9D8, picture.GetPixel(0, 0).ToArgb() & 0xFFFFFF);
    }
}
