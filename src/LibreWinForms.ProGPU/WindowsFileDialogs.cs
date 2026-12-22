// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

/// <summary>Selects files and folders with the common item dialogs of Windows, which Windows Presentation Foundation shows too.</summary>
internal sealed class WindowsLibreFileDialogService : ILibreFileDialogService
{
    private readonly ILibreDispatcher _dispatcher;
    private readonly Func<LibreHandle, nint> _resolveOwner;
    private readonly Func<WindowsFilePanelRequest, WindowsFilePanelResult?> _show;

    internal WindowsLibreFileDialogService(ILibreDispatcher dispatcher, ILibreHandleRegistry handles)
        : this(dispatcher, owner => ResolveOwner(handles, owner), static request => WindowsFilePanel.Show(request))
    {
    }

    internal WindowsLibreFileDialogService(ILibreDispatcher dispatcher, Func<LibreHandle, nint> resolveOwner,
        Func<WindowsFilePanelRequest, WindowsFilePanelResult?> show)
    {
        _dispatcher = dispatcher;
        _resolveOwner = resolveOwner;
        _show = show;
    }

    public LibreFileDialogResult Show(in LibreFileDialogRequest request)
    {
        if (!_dispatcher.CheckAccess())
            throw new InvalidOperationException("File dialogs must be shown on the owning dispatcher thread.");
        LibreFileDialogRequestValidator.Validate(request);
        if (request.Options.HasFlag(LibreFileDialogOptions.ShowHelp) && request.HelpRequested is not null)
            throw new PlatformNotSupportedException("The common item dialogs of Windows have no Help callback.");

        bool readOnly = request.Options.HasFlag(LibreFileDialogOptions.ReadOnlyChecked);
        return _show(CreateRequest(request, _resolveOwner(request.Owner))) is { } result
            ? new(true, result.Paths, request.Filters.Count == 0 ? request.FilterIndex : result.FilterIndex, readOnly)
            : new(false, [.. request.SelectedPaths], request.FilterIndex, readOnly);
    }

    internal static WindowsFilePanelRequest CreateRequest(in LibreFileDialogRequest request, nint owner)
    {
        string selected = request.SelectedPaths.FirstOrDefault(static path => !string.IsNullOrWhiteSpace(path)) ?? string.Empty;
        string directory = request.InitialDirectory;
        string name = string.Empty;
        if (request.Kind == LibreFileDialogKind.SelectFolder)
        {
            if (selected.Length > 0)
                directory = selected;
        }
        else if (selected.Length > 0)
        {
            name = Path.GetFileName(selected);
            if (Path.GetDirectoryName(selected) is { Length: > 0 } folder)
                directory = Path.Join(Path.IsPathFullyQualified(selected) ? string.Empty : directory, folder);
        }

        return new WindowsFilePanelRequest(
            DesktopFileDialogMapping.ToDesktop(request.Kind),
            request.Title.Length > 0 ? request.Title : request.Description,
            directory,
            name,
            DesktopFileDialogMapping.ToDesktop(request.Filters),
            request.FilterIndex,
            request.Options.HasFlag(LibreFileDialogOptions.MultiSelect))
        {
            DefaultExtension = request.Options.HasFlag(LibreFileDialogOptions.AddExtension) ? request.DefaultExtension : string.Empty,
            // SaveFileDialog asks after the dialog has returned.
            OverwritePrompt = false,
            ShowsHiddenFiles = request.Options.HasFlag(LibreFileDialogOptions.ShowHiddenFiles),
            ResolvesLinks = request.Kind == LibreFileDialogKind.SelectFolder
                || request.Options.HasFlag(LibreFileDialogOptions.DereferenceLinks),
            OwnerWindow = owner,
        };
    }

    private static nint ResolveOwner(ILibreHandleRegistry handles, LibreHandle owner)
    {
        if (owner.IsNull)
            return 0;
        if (!handles.TryGet(owner, out SilkLibreWindow? window))
            throw new ArgumentException("The file-dialog owner must be a live Silk.NET window.", nameof(owner));
        NativeWindowHandle native = window.NativeHandle;
        return native.Kind == NativeWindowKind.Win32 && native.IsValid ? native.Handle : 0;
    }
}
