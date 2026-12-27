// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Globalization;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

/// <summary>With LIBREWINFORMS_DIALOG_PICTURES set to a folder the pictures of the dialogs are written there.</summary>
[Collection("System colors")]
public partial class ProGpuMessageBoxServiceTests
{
    [Theory]
    [InlineData(false, "de-DE", "Farbe", "Schriftart")]
    [InlineData(true, "zh-CN", "颜色", "字体")]
    public void ColorAndFontDialogs_LookLikeTheMessageBox(bool dark, string culture, string color, string font)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
#pragma warning disable SYSLIB5002
        SystemColors.UseAlternativeColorSet = dark;
        try
        {
            using var host = new MessageBoxHost();
            ProGpuMessageBoxService messageBoxes = host.CreateService();
            using LibreDialogAppearance look = messageBoxes.CreateAppearance();
            ProGpuTextRendererService text = new();

            void Paint(string name, Action show)
            {
                host.BeforeRunNested = () =>
                {
                    host.SendInput(Key(LibreKey.Tab));
                    Size size = new(host.LastCreateOptions.Bounds.Width, host.LastCreateOptions.Bounds.Height);
                    using Bitmap picture = host.Paint(size);
                    picture.GetPixel(4, 4).ToArgb().Should().Be(look.Window.ToArgb());
                    picture.GetPixel(4, size.Height - 4).ToArgb().Should().Be(look.CommandArea.ToArgb());
                    if (name == "font")
                    {
                        // The field of the sample, right of the text.
                        picture.GetPixel(600, 400).ToArgb().Should().Be(look.Button.ToArgb());
                    }

                    if (Environment.GetEnvironmentVariable("LIBREWINFORMS_DIALOG_PICTURES") is { Length: > 0 } folder)
                    {
                        picture.Save(Path.Combine(folder, $"{name}-{(dark ? "dark" : "light")}.png"));
                    }

                    host.SendInput(Key(LibreKey.Escape));
                };
                show();
            }

            Paint("color", () => new ManagedLibreColorDialogService(
                host, host.Handles, host, host, host, text, messageBoxes.CreateAppearance).Show(new LibreColorDialogRequest(
                    Color.Red,
                    [Color.Orange],
                    LibreColorDialogOptions.AllowFullOpen | LibreColorDialogOptions.FullOpen | LibreColorDialogOptions.ShowHelp,
                    HelpRequested: null,
                    Owner: default)));
            host.LastCreateOptions.Title.Should().Be(color);

            Paint("font", () => new ManagedLibreFontDialogService(
                host, host.Handles, host, host, host, text, new ProGpuFontCatalog(), messageBoxes.CreateAppearance).Show(
                new LibreFontDialogRequest(
                    new LibreFontDialogSelection(new ProGpuFontCatalog().GetFamilies()[0].Name, 12, FontStyle.Underline, 1, false, dark ? Color.White : Color.Blue),
                    0,
                    0,
                    LibreFontDialogOptions.ShowApply | LibreFontDialogOptions.ShowColor | LibreFontDialogOptions.ShowEffects
                        | LibreFontDialogOptions.ShowHelp | LibreFontDialogOptions.AllowVectorFonts | LibreFontDialogOptions.AllowSimulations,
                    null,
                    null,
                    default)));
            host.LastCreateOptions.Title.Should().Be(font);
        }
        finally
        {
            SystemColors.UseAlternativeColorSet = false;
#pragma warning restore SYSLIB5002
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static LibreInputEvent Key(LibreKey key)
        => new(LibreInputEventKind.KeyDown, 1, LibreInputModifiers.None, key, null, default, default, LibrePointerButton.None);
}
