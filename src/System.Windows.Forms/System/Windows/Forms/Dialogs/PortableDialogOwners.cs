// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;

namespace System.Windows.Forms;

/// <summary>The windows and the modal state of Windows Forms, for the dialogs of OpenAvalon.Dialogs.</summary>
internal sealed class PortableDialogOwners : ILibreDialogOwnerService
{
    private static readonly PortableDialogOwners s_default = new();

    internal static void EnsureRegistered()
    {
        if (LibreDialogOwners.Current is null) LibreDialogOwners.Register(s_default);
    }

    public bool IsOwner(object owner) => owner is IWin32Window;

    public LibreHandle GetWindow(object? owner)
    {
        if (owner is Control control)
        {
            Control window = control.TopLevelControlInternal ?? control;
            owner = window.Visible ? window : null;
        }

        nint handle = ((IWin32Window?)owner ?? Form.ActiveForm)?.Handle ?? 0;
        return handle == 0 ? default : new LibreHandle(handle, LibreHandleKind.Window);
    }

    public T ShowModal<T>(Func<ILibreMessageBoxModalLifecycle, T> show) => Application.ShowPortableModal(show);
}
#endif
