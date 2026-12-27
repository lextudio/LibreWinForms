// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;
#endif

namespace System.Windows.Forms;

// The dialog of the platform instead of the one of comctl32. It is reached at the two places where the native dialog is:
// TaskDialogIndirect with its configuration, and the messages. All rules and events of TaskDialog stay those of Windows.
// Windows gets it too: a window of ProGPU has no HWND that comctl32 could take as owner, and the native dialog needs a
// manifest or an activation context for version 6 of the common controls.
public partial class TaskDialog
{
#if LIBREWINFORMS_PORTABLE
    private ILibreTaskDialog? _portableDialog;
    private int _portableThreadId;

    internal bool IsPortableDialog => _portableDialog is not null;

    private bool IsOnOtherThreadThanPortableDialog => _portableThreadId != Environment.CurrentManagedThreadId;

    private unsafe int ShowPortableDialog(TASKDIALOGCONFIG* config, TaskDialogPage page)
    {
        if (LibrePlatform.Current.MessageBoxes is not ILibreTaskDialogService service)
        {
            throw new PlatformNotSupportedException("This LibreWinForms host does not provide portable task dialogs.");
        }

        _portableThreadId = Environment.CurrentManagedThreadId;
        LibreHandle owner = GetPortableOwner(config->hwndParent);
        LibreTaskDialogRequest request = new(
            ReadConfig(config, page),
            owner,
            CenterOnOwner: config->dwFlags.HasFlag(TASKDIALOG_FLAGS.TDF_POSITION_RELATIVE_TO_WINDOW));
        PortableEvents events = new(this);
        try
        {
            // Without an owner the dialog disables no window, as in Windows.
            int result = owner.IsNull
                ? service.ShowTaskDialog(request, events, Open, lifecycle: null)
                : Application.ShowPortableModal(scope => service.ShowTaskDialog(request, events, Open, scope));
            return result == 0 ? (int)TaskDialogResult.Cancel : result;
        }
        finally
        {
            _portableDialog = null;
        }

        void Open(ILibreTaskDialog dialog) => _portableDialog = dialog;
    }

    private static LibreHandle GetPortableOwner(HWND owner)
    {
        if (owner.IsNull) return default;
        nint handle = Control.FromHandle(owner) is { } control
            ? (control.TopLevelControlInternal ?? control).Handle
            : (nint)owner;
        return new LibreHandle(handle, LibreHandleKind.Window);
    }

    private static string GetPortableCaption(string? caption)
        => TaskDialogPage.IsNativeStringNullOrEmpty(caption)
            ? Path.GetFileName(Environment.ProcessPath) ?? string.Empty
            : caption;

    private static unsafe LibreTaskDialogPage ReadConfig(TASKDIALOGCONFIG* config, TaskDialogPage page)
    {
        TASKDIALOG_FLAGS flags = config->dwFlags;
        List<LibreTaskDialogButton> buttons = [];
        for (int i = 0; i < config->cButtons; i++)
        {
            // Text after a line feed is the description of a command link.
            string[] text = config->pButtons[i].pszButtonText.ToString().Split('\n', 2);
            buttons.Add(new LibreTaskDialogButton(
                config->pButtons[i].nButtonID,
                text[0],
                text.Length > 1 ? text[1] : null,
                flags.HasFlag(TASKDIALOG_FLAGS.TDF_USE_COMMAND_LINKS)));
        }

        // Windows shows the standard buttons after the others and in this order, whatever the order of the program is.
        ReadOnlySpan<(TASKDIALOG_COMMON_BUTTON_FLAGS Flag, TaskDialogResult Result)> standardButtons =
        [
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_OK_BUTTON, TaskDialogResult.OK),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_YES_BUTTON, TaskDialogResult.Yes),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_NO_BUTTON, TaskDialogResult.No),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_ABORT_BUTTON, TaskDialogResult.Abort),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_RETRY_BUTTON, TaskDialogResult.Retry),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_CANCEL_BUTTON, TaskDialogResult.Cancel),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_IGNORE_BUTTON, TaskDialogResult.Ignore),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_TRYAGAIN_BUTTON, TaskDialogResult.TryAgain),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_CONTINUE_BUTTON, TaskDialogResult.Continue),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_CLOSE_BUTTON, TaskDialogResult.Close),
            (TASKDIALOG_COMMON_BUTTON_FLAGS.TDCBF_HELP_BUTTON, TaskDialogResult.Help),
        ];
        foreach ((TASKDIALOG_COMMON_BUTTON_FLAGS flag, TaskDialogResult result) in standardButtons)
        {
            if ((config->dwCommonButtons & flag) != 0) buttons.Add(new LibreTaskDialogButton((int)result, Text: null));
        }

        // As in Windows a dialog without a button gets an OK button.
        if (buttons.Count == 0) buttons.Add(new LibreTaskDialogButton((int)TaskDialogResult.OK, Text: null));

        List<LibreTaskDialogRadioButton> radioButtons = [];
        for (int i = 0; i < config->cRadioButtons; i++)
        {
            radioButtons.Add(new LibreTaskDialogRadioButton(
                config->pRadioButtons[i].nButtonID, config->pRadioButtons[i].pszButtonText.ToString()));
        }

        return new LibreTaskDialogPage
        {
            Caption = GetPortableCaption(config->pszWindowTitle.ToString()),
            Heading = config->pszMainInstruction.ToString() ?? string.Empty,
            Text = config->pszContent.ToString() ?? string.Empty,
            Icon = ToPortableIcon(page.Icon),
            Buttons = buttons,
            DefaultButtonId = config->nDefaultButton,
            RadioButtons = radioButtons,
            CheckedRadioButtonId = config->nDefaultRadioButton,
            VerificationText = config->pszVerificationText.ToString(),
            VerificationChecked = flags.HasFlag(TASKDIALOG_FLAGS.TDF_VERIFICATION_FLAG_CHECKED),
            ExpandedInformation = config->pszExpandedInformation.ToString(),
            ExpandedButtonText = config->pszExpandedControlText.ToString(),
            CollapsedButtonText = config->pszCollapsedControlText.ToString(),
            Expanded = flags.HasFlag(TASKDIALOG_FLAGS.TDF_EXPANDED_BY_DEFAULT),
            ExpandsAfterFootnote = flags.HasFlag(TASKDIALOG_FLAGS.TDF_EXPAND_FOOTER_AREA),
            Footnote = config->pszFooter.ToString(),
            FootnoteIcon = ToPortableIcon(page.Footnote?.Icon),
            HasProgressBar = (flags & (TASKDIALOG_FLAGS.TDF_SHOW_PROGRESS_BAR | TASKDIALOG_FLAGS.TDF_SHOW_MARQUEE_PROGRESS_BAR)) != 0,
            ProgressIsMarquee = flags.HasFlag(TASKDIALOG_FLAGS.TDF_SHOW_MARQUEE_PROGRESS_BAR),
            EnableLinks = flags.HasFlag(TASKDIALOG_FLAGS.TDF_ENABLE_HYPERLINKS),
            AllowCancel = flags.HasFlag(TASKDIALOG_FLAGS.TDF_ALLOW_DIALOG_CANCELLATION),
            AllowMinimize = flags.HasFlag(TASKDIALOG_FLAGS.TDF_CAN_BE_MINIMIZED),
            RightToLeft = flags.HasFlag(TASKDIALOG_FLAGS.TDF_RTL_LAYOUT),
        };
    }

    private static LibreTaskDialogIcon ToPortableIcon(TaskDialogIcon? icon)
    {
        if (icon is null) return default;
        if (icon.IsHandleIcon) return new LibreTaskDialogIcon(LibreTaskDialogIconKind.Picture, icon.GetPicture());
        return new LibreTaskDialogIcon(icon.StandardIcon switch
        {
            TaskDialogStandardIcon.Information => LibreTaskDialogIconKind.Information,
            TaskDialogStandardIcon.Warning => LibreTaskDialogIconKind.Warning,
            TaskDialogStandardIcon.Error => LibreTaskDialogIconKind.Error,
            TaskDialogStandardIcon.Shield => LibreTaskDialogIconKind.Shield,
            TaskDialogStandardIcon.ShieldBlueBar => LibreTaskDialogIconKind.ShieldBlueBar,
            TaskDialogStandardIcon.ShieldGrayBar => LibreTaskDialogIconKind.ShieldGrayBar,
            TaskDialogStandardIcon.ShieldWarningYellowBar => LibreTaskDialogIconKind.ShieldWarningYellowBar,
            TaskDialogStandardIcon.ShieldErrorRedBar => LibreTaskDialogIconKind.ShieldErrorRedBar,
            TaskDialogStandardIcon.ShieldSuccessGreenBar => LibreTaskDialogIconKind.ShieldSuccessGreenBar,
            _ => LibreTaskDialogIconKind.None,
        });
    }

    internal void UpdatePortableIcon(TASKDIALOG_ICON_ELEMENTS element, TaskDialogIcon? icon)
    {
        DenyIfDialogNotUpdatable();
        if (element == TASKDIALOG_ICON_ELEMENTS.TDIE_ICON_MAIN)
        {
            _portableDialog!.SetIcon(ToPortableIcon(icon));
        }
        else
        {
            _portableDialog!.SetFootnoteIcon(ToPortableIcon(icon));
        }
    }

    private unsafe void SendPortableMessage(ILibreTaskDialog dialog, TASKDIALOG_MESSAGES message, WPARAM wParam, LPARAM lParam)
    {
        int id = (int)(nuint)wParam;
        bool flag = lParam != 0;
        switch (message)
        {
            case TASKDIALOG_MESSAGES.TDM_NAVIGATE_PAGE:
                dialog.Navigate(ReadConfig((TASKDIALOGCONFIG*)(nint)lParam, _waitingNavigationPages.Last()));
                break;
            case TASKDIALOG_MESSAGES.TDM_CLICK_BUTTON:
                dialog.ClickButton(id);
                break;
            case TASKDIALOG_MESSAGES.TDM_CLICK_RADIO_BUTTON:
                dialog.ClickRadioButton(id);
                break;
            case TASKDIALOG_MESSAGES.TDM_CLICK_VERIFICATION:
                dialog.CheckVerification(id != 0);
                break;
            case TASKDIALOG_MESSAGES.TDM_ENABLE_BUTTON:
                dialog.SetButtonEnabled(id, flag);
                break;
            case TASKDIALOG_MESSAGES.TDM_ENABLE_RADIO_BUTTON:
                dialog.SetRadioButtonEnabled(id, flag);
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_BUTTON_ELEVATION_REQUIRED_STATE:
                dialog.SetButtonShield(id, flag);
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_MARQUEE_PROGRESS_BAR:
                dialog.SetProgressIsMarquee(id != 0);
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_PROGRESS_BAR_MARQUEE:
                dialog.SetMarqueeRunning(id != 0);
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_PROGRESS_BAR_RANGE:
                dialog.SetProgressRange((ushort)(nint)lParam, (ushort)((nint)lParam >> 16));
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_PROGRESS_BAR_POS:
                dialog.SetProgressValue(id);
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_PROGRESS_BAR_STATE:
                dialog.SetProgressState((uint)id switch
                {
                    PInvoke.PBST_PAUSED => LibreTaskDialogProgressState.Paused,
                    PInvoke.PBST_ERROR => LibreTaskDialogProgressState.Error,
                    _ => LibreTaskDialogProgressState.Normal,
                });
                break;
            case TASKDIALOG_MESSAGES.TDM_SET_ELEMENT_TEXT:
                dialog.SetText(
                    (TASKDIALOG_ELEMENTS)id switch
                    {
                        TASKDIALOG_ELEMENTS.TDE_MAIN_INSTRUCTION => LibreTaskDialogElement.Heading,
                        TASKDIALOG_ELEMENTS.TDE_CONTENT => LibreTaskDialogElement.Text,
                        TASKDIALOG_ELEMENTS.TDE_EXPANDED_INFORMATION => LibreTaskDialogElement.ExpandedInformation,
                        _ => LibreTaskDialogElement.Footnote,
                    },
                    new string((char*)(nint)lParam));
                break;
            default:
                throw new InvalidOperationException($"The portable task dialog does not know the message {message}.");
        }
    }

    /// <summary>Gives the events of the dialog to the handler of the native notifications, which catches every exception.</summary>
    private sealed unsafe class PortableEvents(TaskDialog owner) : ILibreTaskDialogEvents
    {
        public void Created() => Notify(TASKDIALOG_NOTIFICATIONS.TDN_CREATED);

        public void Navigated() => Notify(TASKDIALOG_NOTIFICATIONS.TDN_NAVIGATED);

        public void Destroyed() => Notify(TASKDIALOG_NOTIFICATIONS.TDN_DESTROYED);

        public bool ButtonClicked(int id) => Notify(TASKDIALOG_NOTIFICATIONS.TDN_BUTTON_CLICKED, id) == HRESULT.S_OK;

        public void RadioButtonClicked(int id) => Notify(TASKDIALOG_NOTIFICATIONS.TDN_RADIO_BUTTON_CLICKED, id);

        public void VerificationClicked(bool isChecked)
            => Notify(TASKDIALOG_NOTIFICATIONS.TDN_VERIFICATION_CLICKED, isChecked ? 1 : 0);

        public void ExpanderClicked(bool isExpanded)
            => Notify(TASKDIALOG_NOTIFICATIONS.TDN_EXPANDO_BUTTON_CLICKED, isExpanded ? 1 : 0);

        public void HelpRequested() => Notify(TASKDIALOG_NOTIFICATIONS.TDN_HELP);

        public void LinkClicked(string href)
        {
            fixed (char* text = href)
            {
                Notify(TASKDIALOG_NOTIFICATIONS.TDN_HYPERLINK_CLICKED, 0, (nint)text);
            }
        }

        private HRESULT Notify(TASKDIALOG_NOTIFICATIONS notification, int wParam = 0, nint lParam = 0)
            => owner.HandleTaskDialogCallback(
                (HWND)owner._portableDialog!.Handle.Value, notification, (WPARAM)(nuint)wParam, (LPARAM)lParam);
    }
#else
    private const bool IsPortableDialog = false;
    private const bool IsOnOtherThreadThanPortableDialog = false;
#endif
}
