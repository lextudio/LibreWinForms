// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;

namespace LibreWinForms.Platform;

public enum LibreTaskDialogIconKind
{
    None,
    Information,
    Warning,
    Error,
    Shield,
    ShieldBlueBar,
    ShieldGrayBar,
    ShieldWarningYellowBar,
    ShieldErrorRedBar,
    ShieldSuccessGreenBar,

    /// <summary>The picture of the program in <see cref="LibreTaskDialogIcon.Picture"/>.</summary>
    Picture,
}

/// <param name="Picture">Belongs to the program, which keeps it as long as the dialog shows it.</param>
public readonly record struct LibreTaskDialogIcon(LibreTaskDialogIconKind Kind, Icon? Picture = null);

public enum LibreTaskDialogProgressState
{
    Normal,
    Paused,
    Error,
}

public enum LibreTaskDialogElement
{
    Heading,
    Text,
    ExpandedInformation,
    Footnote,
}

/// <param name="Id">The number of a standard button as in Windows, from 1 to 11, or the caller's own from 100.</param>
/// <param name="Text">The text of a button of the program; null for a standard button, which has one in the UI language.</param>
public sealed record LibreTaskDialogButton(int Id, string? Text, string? Description = null, bool IsCommandLink = false);

public sealed record LibreTaskDialogRadioButton(int Id, string Text);

/// <summary>The contents of a task dialog when it is shown or navigated. Later changes go through <see cref="ILibreTaskDialog"/>.</summary>
public sealed record LibreTaskDialogPage
{
    public string Caption { get; init; } = string.Empty;
    public string Heading { get; init; } = string.Empty;
    public string Text { get; init; } = string.Empty;
    public LibreTaskDialogIcon Icon { get; init; }

    /// <summary>In the order of the screen.</summary>
    public IReadOnlyList<LibreTaskDialogButton> Buttons { get; init; } = [];

    /// <summary>Zero for the first button.</summary>
    public int DefaultButtonId { get; init; }

    public IReadOnlyList<LibreTaskDialogRadioButton> RadioButtons { get; init; } = [];

    /// <summary>Zero for none.</summary>
    public int CheckedRadioButtonId { get; init; }

    public string? VerificationText { get; init; }
    public bool VerificationChecked { get; init; }
    public string? ExpandedInformation { get; init; }
    public string? ExpandedButtonText { get; init; }
    public string? CollapsedButtonText { get; init; }
    public bool Expanded { get; init; }
    public bool ExpandsAfterFootnote { get; init; }
    public string? Footnote { get; init; }
    public LibreTaskDialogIcon FootnoteIcon { get; init; }
    public bool HasProgressBar { get; init; }
    public bool ProgressIsMarquee { get; init; }
    public bool EnableLinks { get; init; }
    public bool AllowCancel { get; init; }
    public bool AllowMinimize { get; init; }
    public bool RightToLeft { get; init; }
}

/// <param name="Owner">The window that waits for the answer, or a null handle for a dialog that disables none.</param>
/// <param name="CenterOnOwner">Otherwise the dialog is in the center of the screen of its owner.</param>
public readonly record struct LibreTaskDialogRequest(LibreTaskDialogPage Page, LibreHandle Owner, bool CenterOnOwner);

/// <summary>Changes a task dialog that is shown. For the thread of the dialog only.</summary>
public interface ILibreTaskDialog
{
    LibreHandle Handle { get; }

    void Navigate(LibreTaskDialogPage page);

    /// <summary>Clicks a button, also one that the page does not have or that is disabled.</summary>
    void ClickButton(int id);

    void ClickRadioButton(int id);
    void CheckVerification(bool value);
    void SetButtonEnabled(int id, bool value);
    void SetButtonShield(int id, bool value);
    void SetRadioButtonEnabled(int id, bool value);
    void SetCaption(string text);
    void SetText(LibreTaskDialogElement element, string text);
    void SetIcon(LibreTaskDialogIcon icon);
    void SetFootnoteIcon(LibreTaskDialogIcon icon);
    void SetProgressIsMarquee(bool value);
    void SetMarqueeRunning(bool value);
    void SetProgressRange(int minimum, int maximum);
    void SetProgressValue(int value);
    void SetProgressState(LibreTaskDialogProgressState state);
}

/// <summary>What a task dialog tells. No method may throw.</summary>
public interface ILibreTaskDialogEvents
{
    void Created();

    void Navigated();

    /// <summary>The dialog is over; its window is still there.</summary>
    void Destroyed();

    /// <returns>True when the button may close the dialog.</returns>
    bool ButtonClicked(int id);

    void RadioButtonClicked(int id);
    void VerificationClicked(bool isChecked);
    void ExpanderClicked(bool isExpanded);
    void LinkClicked(string href);
    void HelpRequested();
}

/// <summary>
///  Shows task dialogs. A message-box service of <see cref="LibrePlatformServices"/> that can do it implements this too.
/// </summary>
public interface ILibreTaskDialogService
{
    /// <param name="opened">Gets the dialog before its first event.</param>
    /// <param name="lifecycle">The source modal frame, or null for a dialog that disables no window.</param>
    /// <returns>The number of the button that closed the dialog; zero when it ended without an answer.</returns>
    int ShowTaskDialog(
        in LibreTaskDialogRequest request,
        ILibreTaskDialogEvents events,
        Action<ILibreTaskDialog> opened,
        ILibreMessageBoxModalLifecycle? lifecycle);
}
