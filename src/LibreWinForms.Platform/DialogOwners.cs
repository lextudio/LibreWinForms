// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Platform;

/// <summary>What Windows Forms tells a dialog that a program shows without a class of Windows Forms.</summary>
public interface ILibreDialogOwnerService
{
    /// <summary>True for an object that Windows Forms accepts as the owner of a dialog.</summary>
    bool IsOwner(object owner);

    /// <summary>
    /// The top-level window of an owner. Without an owner, or with one that is not visible, that of the active form; null
    /// when there is none.
    /// </summary>
    LibreHandle GetWindow(object? owner);

    /// <summary>Runs a dialog while the windows of this thread are disabled.</summary>
    T ShowModal<T>(Func<ILibreMessageBoxModalLifecycle, T> show);
}

/// <summary>Set by Windows Forms with its first control. Null before that: then no form can own a dialog.</summary>
public static class LibreDialogOwners
{
    private static ILibreDialogOwnerService? s_current;

    public static ILibreDialogOwnerService? Current => Volatile.Read(ref s_current);

    public static void Register(ILibreDialogOwnerService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        Volatile.Write(ref s_current, service);
    }
}
