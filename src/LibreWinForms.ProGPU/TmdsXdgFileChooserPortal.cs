// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using OpenAvalon.Desktop;

namespace LibreWinForms.ProGPU;

/// <summary>The XDG FileChooser portal that Windows Presentation Foundation uses too.</summary>
public sealed class TmdsXdgFileChooserPortal : IXdgFileChooserPortal, IDisposable
{
    private readonly DesktopFilePortal _portal = new();

    public XdgFileChooserResult Show(in XdgFileChooserRequest request)
    {
        DesktopFilePortalResult result = _portal.Show(DesktopFileDialogMapping.ToDesktop(request));
        return new((XdgPortalResponse)result.Response, result.Uris, result.FilterIndex, result.ReadOnlyChecked);
    }

    public void Dispose() => _portal.Dispose();
}

/// <summary>Turns the file dialog requests of Windows Forms into those of the shared desktop services.</summary>
internal static class DesktopFileDialogMapping
{
    internal static DesktopFileDialogKind ToDesktop(LibreFileDialogKind kind) => kind switch
    {
        LibreFileDialogKind.OpenFile => DesktopFileDialogKind.OpenFile,
        LibreFileDialogKind.SaveFile => DesktopFileDialogKind.SaveFile,
        LibreFileDialogKind.SelectFolder => DesktopFileDialogKind.SelectFolder,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    internal static DesktopFileDialogFilter[] ToDesktop(IReadOnlyList<LibreFileDialogFilter> filters)
        => [.. filters.Select(static filter => new DesktopFileDialogFilter(filter.Name, filter.Patterns))];

    internal static DesktopFilePortalRequest ToDesktop(in XdgFileChooserRequest request) => new(
        ToDesktop(request.Kind),
        request.ParentWindow,
        request.Title,
        request.InitialDirectory,
        request.SelectedPaths,
        ToDesktop(request.Filters),
        request.FilterIndex,
        request.Multiple,
        request.ShowReadOnly,
        request.ReadOnlyChecked);
}
