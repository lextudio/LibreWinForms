// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using LibreWinForms.ProGPU;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

// The real TaskDialog on the real service, in the window of the headless platform. Windows has its own dialog.
public partial class CanonicalLifecycleTests
{
    [Fact]
    public void TaskDialog_TellsEveryChangeAndDisablesItsOwner()
    {
        HeadlessPlatform platform = UseTaskDialogs();
        using Form owner = new();
        owner.Show();
        using Bitmap picture = new(16, 16);
        using TaskDialogIcon icon = new(picture);
        List<string> log = [];
        TaskDialogCommandLinkButton save = new("&Save", "Keeps the file");
        TaskDialogButton cancel = TaskDialogButton.Cancel;
        cancel.AllowCloseDialog = false; // The keys below come past it.
        TaskDialogRadioButton first = new("First") { Checked = true };
        TaskDialogRadioButton second = new("Second");
        TaskDialogPage page = new()
        {
            Caption = "Title",
            Heading = "Heading",
            Text = "Text with <a href=\"target\">a link</a>",
            EnableLinks = true,
            Icon = icon,
            Buttons = { save, cancel },
            RadioButtons = { first, second },
            Verification = "Do not ask again",
            Expander = new TaskDialogExpander("Details") { Position = TaskDialogExpanderPosition.AfterFootnote },
            Footnote = new TaskDialogFootnote("Footnote") { Icon = TaskDialogIcon.Information },
            ProgressBar = new TaskDialogProgressBar(TaskDialogProgressBarState.Marquee),
        };
        page.Created += (_, _) => log.Add("created");
        page.Destroyed += (_, _) => log.Add("destroyed");
        page.HelpRequest += (_, _) => log.Add("help");
        page.LinkClicked += (_, e) => log.Add(e.LinkHref);
        first.CheckedChanged += (_, _) => log.Add("first " + first.Checked);
        second.CheckedChanged += (_, _) => log.Add("second " + second.Checked);
        page.Verification.CheckedChanged += (_, _) => log.Add("verification");
        page.Expander.ExpandedChanged += (_, _) => log.Add("expander " + page.Expander.Expanded);
        save.Click += (_, _) => log.Add("save");
        platform.Post(() =>
        {
            platform.IsWindowEnabled(owner).Should().BeFalse();
            page.BoundDialog!.Handle.Should().Be(platform.LastActivatedWindow.Value);
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.F1);
            second.Checked = true;
            page.Verification.Checked = true;
            page.Heading = "Other heading";
            page.Caption = "Other title";
            page.Icon = icon;
            Action change = () => page.Icon = TaskDialogIcon.Error;
            change.Should().Throw<InvalidOperationException>("a picture cannot become a standard icon, as in Windows");
            page.ProgressBar.State = TaskDialogProgressBarState.Paused;
            page.ProgressBar.Value = 40;
            platform.Handles.TryGet(platform.LastActivatedWindow, out ILibreWindow? window).Should().BeTrue();
            window!.Title.Should().Be("Other title");
            // To the expander and the link, in whatever order they are.
            for (int i = 0; i < 8 && !(log.Contains("target") && log.Contains("expander True")); i++)
            {
                platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Tab);
                platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Enter);
            }

            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.S);
        });
        save.AllowCloseDialog = false;
        save.Click += (_, _) => save.AllowCloseDialog = log.Contains("target") && log.Contains("expander True");

        TaskDialogButton result = TaskDialog.ShowDialog(owner, page);

        result.Should().BeSameAs(save);
        log.Should().StartWith(["created", "help", "first False", "second True", "verification"]);
        log.Should().Contain("target").And.Contain("expander True");
        log[^2].Should().Be("save");
        log[^1].Should().Be("destroyed");
        page.BoundDialog.Should().BeNull();
        platform.IsWindowEnabled(owner).Should().BeTrue();
    }

    [Fact]
    public void TaskDialog_NavigatesFromAClickWithoutClosing()
    {
        HeadlessPlatform platform = UseTaskDialogs();
        List<string> log = [];
        TaskDialogButton next = new("Next", allowCloseDialog: true);
        TaskDialogButton finish = new("Finish", enabled: false);
        TaskDialogPage firstPage = new() { Heading = "One", Buttons = { next } };
        TaskDialogPage secondPage = new() { Heading = "Two", Buttons = { finish, TaskDialogButton.Close } };
        firstPage.Destroyed += (_, _) => log.Add("first destroyed");
        secondPage.Created += (_, _) => log.Add("second created");
        secondPage.Destroyed += (_, _) => log.Add("second destroyed");
        finish.Click += (_, _) => log.Add("finish");
        next.Click += (_, _) => firstPage.Navigate(secondPage);
        platform.Post(() =>
        {
            platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Enter);
            firstPage.BoundDialog.Should().BeNull();
            secondPage.BoundDialog.Should().NotBeNull();
            finish.PerformClick();
        });

        TaskDialog.ShowDialog(firstPage).Should().BeSameAs(finish);

        log.Should().Equal("first destroyed", "second created", "finish", "second destroyed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TaskDialog_CanBeCancelledWithoutACancelButton(bool byProgram)
    {
        HeadlessPlatform platform = UseTaskDialogs();
        using Form other = new();
        other.Show();
        TaskDialogPage page = new() { AllowCancel = true };
        platform.Post(() =>
        {
            platform.IsWindowEnabled(other).Should().BeTrue("a dialog without an owner disables no window");
            if (byProgram) page.BoundDialog!.Close();
            else platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Escape);
        });

        (TaskDialog.ShowDialog(page) == TaskDialogButton.Cancel).Should().BeTrue();
        // Without a button it has an OK button.
        platform.Post(() => platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Enter));
        (TaskDialog.ShowDialog(page) == TaskDialogButton.OK).Should().BeTrue();
    }

    private static HeadlessPlatform UseTaskDialogs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows shows the task dialog of the system.");
        return UseHeadlessPlatform(autoCloseWindows: false);
    }

    private sealed partial class HeadlessPlatform : ILibreTaskDialogService
    {
        public int ShowTaskDialog(
            in LibreTaskDialogRequest request,
            ILibreTaskDialogEvents events,
            Action<ILibreTaskDialog> opened,
            ILibreMessageBoxModalLifecycle? lifecycle)
            => new ProGpuMessageBoxService(this, Handles, this, this, this,
                    UnsupportedLibreClipboardService.Instance, DefaultLibreSystemSettingsService.Instance, this)
                .ShowTaskDialog(request, events, opened, lifecycle);
    }
}
