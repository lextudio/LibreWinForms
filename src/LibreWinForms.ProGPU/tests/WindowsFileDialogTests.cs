// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions;
using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public sealed class WindowsFileDialogTests
{
    [Fact]
    public void Show_MapsTheRequestAndReturnsTheSelectedFilter()
    {
        string folder = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        WindowsFilePanelRequest? shown = null;
        var service = new WindowsLibreFileDialogService(new ProGpuDispatcher(), _ => 42, request =>
        {
            shown = request;
            return new WindowsFilePanelResult([Path.Join(folder, "b.md")], 2);
        });

        LibreFileDialogResult result = service.Show(CreateRequest(LibreFileDialogKind.SaveFile, Path.Join(folder, "a.txt")));

        result.Accepted.Should().BeTrue();
        result.SelectedPaths.Should().Equal(Path.Join(folder, "b.md"));
        result.FilterIndex.Should().Be(2);
        shown!.InitialDirectory.Should().Be(folder);
        shown.InitialName.Should().Be("a.txt");
        shown.OwnerWindow.Should().Be(42);
        shown.DefaultExtension.Should().Be("txt");
        shown.OverwritePrompt.Should().BeFalse("SaveFileDialog asks by itself");
        shown.ResolvesLinks.Should().BeFalse();
    }

    [Fact]
    public void Show_KeepsTheRequestWhenCancelled()
    {
        var service = new WindowsLibreFileDialogService(new ProGpuDispatcher(), _ => 0, _ => null);

        LibreFileDialogResult result = service.Show(CreateRequest(LibreFileDialogKind.OpenFile, "a.txt"));

        result.Accepted.Should().BeFalse();
        result.SelectedPaths.Should().Equal("a.txt");
        result.FilterIndex.Should().Be(1);
    }

    private static LibreFileDialogRequest CreateRequest(LibreFileDialogKind kind, string selected) => new(
        kind, "Title", string.Empty, string.Empty, [selected], "txt",
        [new LibreFileDialogFilter("Text", ["*.txt"]), new LibreFileDialogFilter("Markdown", ["*.md"])], 1,
        LibreFileDialogOptions.AddExtension, null, [], null, default);
}
