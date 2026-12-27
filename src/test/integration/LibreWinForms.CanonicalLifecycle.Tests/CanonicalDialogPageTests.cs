// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using OpenAvalon.Dialogs;
using OpenAvalon.Dialogs.Hosting;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void DialogPage_BelongsToAFormAndDisablesIt()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        DialogPresenters.Register(new ProGpuMessageBoxService(platform, platform.Handles, platform, platform, platform,
            UnsupportedLibreClipboardService.Instance, DefaultLibreSystemSettingsService.Instance, platform));
        using Form owner = new();
        using Button button = new() { Parent = owner };
        owner.Show();
        DialogPage question = DialogPage.Message("Save?", "Editor", DialogCommand.Yes, DialogCommand.No);
        platform.Post(() =>
        {
            platform.IsWindowEnabled(owner).Should().BeFalse();
            platform.Handles.TryGet(platform.LastActivatedWindow, out ILibreWindow? window).Should().BeTrue();
            window!.Title.Should().Be("Editor");
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.N);
        });

        question.Show(button).Should().BeSameAs(question.Buttons[1]);

        platform.IsWindowEnabled(owner).Should().BeTrue();
        ((Action)(() => question.Show(new object()))).Should().Throw<ArgumentException>();

        // The caller goes on, and the program ends the dialog.
        DialogButton done = new("Done");
        Task<DialogButton> closed = question.ShowAsync(owner);
        question.IsShown.Should().BeTrue();
        platform.IsWindowEnabled(owner).Should().BeTrue("the dialog opens later");
        owner.BeginInvoke(() =>
        {
            platform.IsWindowEnabled(owner).Should().BeFalse();
            question.Close(done);
        });
        SpinWait.SpinUntil(
            () =>
            {
                platform.PumpOnce();
                return closed.IsCompleted;
            },
            TimeSpan.FromSeconds(10)).Should().BeTrue();
        closed.Result.Should().BeSameAs(done);
        platform.IsWindowEnabled(owner).Should().BeTrue();
    }
}
