// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using LibreWinForms.Platform;
using OpenAvalon.Dialogs;
using OpenAvalon.Dialogs.Hosting;

namespace LibreWinForms.ProGPU;

/// <summary>The pages of OpenAvalon.Dialogs that a program shows itself.</summary>
public sealed partial class ProGpuMessageBoxService : IDialogPresenter
{
    public bool IsOwner(object owner) => LibreDialogOwners.Current?.IsOwner(owner) == true;

    public bool HasActiveWindow => LibreDialogOwners.Current?.GetWindow(null).IsNull == false;

    public DialogButton? ShowModal(DialogPage page, object? owner, Action<DialogSession> opening)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(opening);
        VerifyAccess();
        // Before the first control there is no window to disable.
        if (LibreDialogOwners.Current is not { } owners) return Run(lifecycle: null, host => Show(host, default));
        LibreHandle window = owners.GetWindow(owner);
        return owners.ShowModal(lifecycle => Run(lifecycle, host => Show(host, window)));

        DialogButton? Show(Host host, LibreHandle window) => Dialog.ShowModal(
            host, page, CreateTheme(), window, DialogStrings.ForCulture(CultureInfo.CurrentUICulture), opening);
    }
}
