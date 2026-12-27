// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Platform;

public enum LibreMessageBoxButtons
{
    OK,
    OKCancel,
    AbortRetryIgnore,
    YesNoCancel,
    YesNo,
    RetryCancel,
    CancelTryContinue,
}

public enum LibreMessageBoxIcon
{
    None,
    Error,
    Question,
    Warning,
    Information,
}

public enum LibreMessageBoxDefaultButton
{
    Button1,
    Button2,
    Button3,
    Button4,
}

[Flags]
public enum LibreMessageBoxOptions
{
    None = 0,
    DefaultDesktopOnly = 1,
    RightAlign = 2,
    RightToLeftReading = 4,
    ServiceNotification = 8,
}

public enum LibreMessageBoxResult
{
    None,
    OK,
    Cancel,
    Abort,
    Retry,
    Ignore,
    Yes,
    No,
    TryAgain,
    Continue,
}

/// <summary>Backend-neutral data for one synchronous message box.</summary>
public readonly record struct LibreMessageBoxRequest(
    string Text,
    string Caption,
    LibreMessageBoxButtons Buttons,
    LibreMessageBoxIcon Icon,
    LibreMessageBoxDefaultButton DefaultButton,
    LibreMessageBoxOptions Options,
    bool ShowHelp,
    LibreHandle Owner);

/// <summary>Displays modal messages without exposing native dialog handles or backend objects.</summary>
public interface ILibreMessageBoxService
{
    LibreMessageBoxResult Show(in LibreMessageBoxRequest request);
}

/// <summary>Explicit default for hosts that have not supplied portable modal dialogs.</summary>
public sealed class UnsupportedLibreMessageBoxService : ILibreMessageBoxService
{
    public static UnsupportedLibreMessageBoxService Instance { get; } = new();

    private UnsupportedLibreMessageBoxService()
    {
    }

    public LibreMessageBoxResult Show(in LibreMessageBoxRequest request)
        => throw new PlatformNotSupportedException(
            "This LibreWinForms host does not provide portable message boxes.");
}
