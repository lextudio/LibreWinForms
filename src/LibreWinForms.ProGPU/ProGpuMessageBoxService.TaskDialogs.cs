// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Globalization;
using LibreWinForms.Platform;
using OpenAvalon.Dialogs;
using OpenAvalon.Dialogs.Hosting;

namespace LibreWinForms.ProGPU;

/// <summary>Task dialogs: the same window, session and painter as message boxes, with a page that can change.</summary>
public sealed partial class ProGpuMessageBoxService : ILibreTaskDialogService
{
    public int ShowTaskDialog(
        in LibreTaskDialogRequest request,
        ILibreTaskDialogEvents events,
        Action<ILibreTaskDialog> opened,
        ILibreMessageBoxModalLifecycle? lifecycle)
    {
        ArgumentNullException.ThrowIfNull(request.Page);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(opened);
        VerifyAccess();
        LibreTaskDialogRequest copy = request;
        return lifecycle is null ? Run(null, Show) : Run(lifecycle, Show);

        int Show(Host host)
        {
            host.CenterOnOwner = copy.CenterOnOwner;
            TaskDialogController controller = new(host, events);
            DialogButton? answer = Dialog.ShowModal(
                host,
                controller.CreatePage(copy.Page),
                CreateTheme(),
                copy.Owner,
                DialogStrings.ForCulture(CultureInfo.CurrentUICulture),
                session =>
                {
                    controller.Session = session;
                    opened(controller);
                });
            return answer?.Tag as int? ?? 0;
        }
    }

    private static DialogIcon ToIcon(LibreTaskDialogIcon icon) => icon.Kind switch
    {
        LibreTaskDialogIconKind.Information => DialogIcon.Information,
        LibreTaskDialogIconKind.Warning => DialogIcon.Warning,
        LibreTaskDialogIconKind.Error => DialogIcon.Error,
        LibreTaskDialogIconKind.Shield => DialogIcon.Shield,
        LibreTaskDialogIconKind.ShieldBlueBar => DialogIcon.ShieldBlueBar,
        LibreTaskDialogIconKind.ShieldGrayBar => DialogIcon.ShieldGrayBar,
        LibreTaskDialogIconKind.ShieldWarningYellowBar => DialogIcon.ShieldWarningYellowBar,
        LibreTaskDialogIconKind.ShieldErrorRedBar => DialogIcon.ShieldErrorRedBar,
        LibreTaskDialogIconKind.ShieldSuccessGreenBar => DialogIcon.ShieldSuccessGreenBar,
        LibreTaskDialogIconKind.Picture when icon.Picture is { } picture => DialogIcon.FromDrawing((context, bounds) =>
        {
            using Graphics graphics = Graphics.FromProGpuDrawingContext(context);
            using Bitmap bitmap = picture.ToBitmap();
            graphics.DrawImage(bitmap, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }),
        _ => DialogIcon.None,
    };

    /// <summary>Translates between the numbers of a task dialog and the page of ProGPU.Dialogs.</summary>
    private sealed class TaskDialogController(Host host, ILibreTaskDialogEvents events) : ILibreTaskDialog
    {
        private bool _marquee;
        private bool _marqueeRunning;
        private DialogProgressState _progressState;

        internal DialogSession Session { get; set; } = null!;

        public LibreHandle Handle => host.Handle;

        private DialogPage Page => Session.Page;

        internal DialogPage CreatePage(LibreTaskDialogPage source, bool isNavigation = false)
        {
            DialogPage page = new()
            {
                Caption = source.Caption,
                Heading = ToLines(source.Heading),
                Text = ToLines(source.Text),
                Icon = ToIcon(source.Icon),
                EnableLinks = source.EnableLinks,
                AllowCancel = source.AllowCancel,
                AllowMinimize = source.AllowMinimize,
                RightToLeft = source.RightToLeft,
            };
            foreach (LibreTaskDialogButton item in source.Buttons)
            {
                DialogButton button = item.Text is null
                    ? new DialogButton(ToCommand(item.Id))
                    : new DialogButton(ToLines(item.Text), ToLines(item.Description), item.IsCommandLink);
                button.Tag = item.Id;
                button.Click += (_, _) => button.AllowClose = events.ButtonClicked(item.Id);
                page.Buttons.Add(button);
                if (item.Id == source.DefaultButtonId) page.DefaultButton = button;
            }

            foreach (LibreTaskDialogRadioButton item in source.RadioButtons)
            {
                DialogRadioButton button = new(ToLines(item.Text)) { Tag = item.Id };
                page.RadioButtons.Add(button);
                button.Checked = item.Id == source.CheckedRadioButtonId;
                button.CheckedChanged += (_, _) =>
                {
                    if (button.Checked) events.RadioButtonClicked(item.Id);
                };
            }

            if (!string.IsNullOrEmpty(source.VerificationText))
            {
                DialogCheckBox box = new(ToLines(source.VerificationText), source.VerificationChecked);
                box.CheckedChanged += (_, _) => events.VerificationClicked(box.Checked);
                page.Verification = box;
            }

            if (!string.IsNullOrEmpty(source.ExpandedInformation))
            {
                DialogExpander expander = new(ToLines(source.ExpandedInformation))
                {
                    Expanded = source.Expanded,
                    // Windows takes the one that is there for both.
                    ExpandedButtonText = ToLines(FirstText(source.ExpandedButtonText, source.CollapsedButtonText)),
                    CollapsedButtonText = ToLines(FirstText(source.CollapsedButtonText, source.ExpandedButtonText)),
                    Position = source.ExpandsAfterFootnote ? DialogExpanderPosition.AfterFootnote : DialogExpanderPosition.AfterText,
                };
                expander.ExpandedChanged += (_, _) => events.ExpanderClicked(expander.Expanded);
                page.Expander = expander;
            }

            if (!string.IsNullOrEmpty(source.Footnote))
            {
                page.Footnote = new DialogFootnote(ToLines(source.Footnote)) { Icon = ToIcon(source.FootnoteIcon) };
            }

            _marquee = source.ProgressIsMarquee;
            _marqueeRunning = false;
            _progressState = DialogProgressState.Normal;
            if (source.HasProgressBar)
            {
                page.ProgressBar = new DialogProgressBar { State = CurrentProgressState };
            }

            page.Created += (_, _) =>
            {
                if (isNavigation) events.Navigated();
                else events.Created();
            };
            page.Destroyed += (_, _) =>
            {
                // The page of a navigation ends without an event: its source page has already told it.
                if (!Session.IsOpen) events.Destroyed();
            };
            page.HelpRequest += (_, _) => events.HelpRequested();
            page.LinkClicked += (_, args) => events.LinkClicked(args.Href);
            page.Cancelling += (_, args) => args.Cancel = !events.ButtonClicked((int)StandardButton.Cancel);
            return page;
        }

        public void Navigate(LibreTaskDialogPage page) => Session.Navigate(CreatePage(page, isNavigation: true));

        public void ClickButton(int id)
        {
            DialogPage page = Page;
            DialogButton? button = FindButton(id);
            if (button is { Enabled: true })
            {
                Session.Click(button);
                return;
            }

            // As in Windows a program can click a button that the user cannot.
            if (!events.ButtonClicked(id) || !Session.IsOpen || !ReferenceEquals(Page, page)) return;
            if (id == (int)StandardButton.Help && button is not null) events.HelpRequested();
            else Session.Close(button ?? new DialogButton(ToCommand(id)) { Tag = id });
        }

        public void ClickRadioButton(int id)
        {
            if (FindRadioButton(id) is { } button) button.Checked = true;
        }

        public void CheckVerification(bool value)
        {
            if (Page.Verification is { } box) box.Checked = value;
        }

        public void SetButtonEnabled(int id, bool value)
        {
            if (FindButton(id) is { } button) button.Enabled = value;
        }

        public void SetButtonShield(int id, bool value)
        {
            if (FindButton(id) is { } button) button.ShowShield = value;
        }

        public void SetRadioButtonEnabled(int id, bool value)
        {
            if (FindRadioButton(id) is { } button) button.Enabled = value;
        }

        public void SetCaption(string text) => Page.Caption = text;

        public void SetText(LibreTaskDialogElement element, string text)
        {
            text = ToLines(text);
            switch (element)
            {
                case LibreTaskDialogElement.Heading:
                    Page.Heading = text;
                    break;
                case LibreTaskDialogElement.Text:
                    Page.Text = text;
                    break;
                case LibreTaskDialogElement.ExpandedInformation when Page.Expander is { } expander:
                    expander.Text = text;
                    break;
                case LibreTaskDialogElement.Footnote when Page.Footnote is { } footnote:
                    footnote.Text = text;
                    break;
            }
        }

        public void SetIcon(LibreTaskDialogIcon icon) => Page.Icon = ToIcon(icon);

        public void SetFootnoteIcon(LibreTaskDialogIcon icon)
        {
            if (Page.Footnote is { } footnote) footnote.Icon = ToIcon(icon);
        }

        public void SetProgressIsMarquee(bool value)
        {
            _marquee = value;
            UpdateProgressState();
        }

        public void SetMarqueeRunning(bool value)
        {
            _marqueeRunning = value;
            UpdateProgressState();
        }

        public void SetProgressState(LibreTaskDialogProgressState state)
        {
            _progressState = state switch
            {
                LibreTaskDialogProgressState.Paused => DialogProgressState.Paused,
                LibreTaskDialogProgressState.Error => DialogProgressState.Error,
                _ => DialogProgressState.Normal,
            };
            UpdateProgressState();
        }

        public void SetProgressRange(int minimum, int maximum)
        {
            if (Page.ProgressBar is not { } bar) return;
            bar.Minimum = minimum;
            bar.Maximum = maximum;
        }

        public void SetProgressValue(int value)
        {
            if (Page.ProgressBar is { } bar) bar.Value = value;
        }

        private DialogProgressState CurrentProgressState => !_marquee
            ? _progressState
            : _marqueeRunning ? DialogProgressState.Marquee : DialogProgressState.MarqueePaused;

        private void UpdateProgressState()
        {
            if (Page.ProgressBar is { } bar) bar.State = CurrentProgressState;
        }

        private DialogButton? FindButton(int id) => Page.Buttons.FirstOrDefault(button => button.Tag is int tag && tag == id);

        private DialogRadioButton? FindRadioButton(int id)
            => Page.RadioButtons.FirstOrDefault(button => button.Tag is int tag && tag == id);

        private static string? FirstText(string? first, string? second) => string.IsNullOrEmpty(first) ? second : first;

        /// <summary>A carriage return alone is a new line in the texts of Windows.</summary>
        private static string ToLines(string? text) => text?.ReplaceLineEndings("\n") ?? string.Empty;

        private static DialogCommand ToCommand(int id) => (StandardButton)id switch
        {
            StandardButton.OK => DialogCommand.OK,
            StandardButton.Cancel => DialogCommand.Cancel,
            StandardButton.Abort => DialogCommand.Abort,
            StandardButton.Retry => DialogCommand.Retry,
            StandardButton.Ignore => DialogCommand.Ignore,
            StandardButton.Yes => DialogCommand.Yes,
            StandardButton.No => DialogCommand.No,
            StandardButton.Close => DialogCommand.Close,
            StandardButton.Help => DialogCommand.Help,
            StandardButton.TryAgain => DialogCommand.TryAgain,
            StandardButton.Continue => DialogCommand.Continue,
            _ => DialogCommand.Custom,
        };

        /// <summary>The numbers of Windows.</summary>
        private enum StandardButton
        {
            OK = 1,
            Cancel,
            Abort,
            Retry,
            Ignore,
            Yes,
            No,
            Close,
            Help,
            TryAgain,
            Continue,
        }
    }
}
