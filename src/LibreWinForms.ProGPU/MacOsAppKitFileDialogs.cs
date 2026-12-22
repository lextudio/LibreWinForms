// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

internal readonly record struct MacOsFileDialogNativeRequest(
    LibreFileDialogKind Kind,
    string Title,
    string Message,
    string InitialDirectory,
    string InitialName,
    IReadOnlyList<string> AllowedExtensions,
    bool AllowsMultipleSelection,
    bool ShowsHiddenFiles,
    bool ResolvesAliases,
    bool CanCreateDirectories,
    nint OwnerWindow);

internal readonly record struct MacOsFileDialogNativeResult(
    bool Accepted,
    IReadOnlyList<string> SelectedPaths);

internal interface IMacOsFileDialogNative
{
    bool IsAvailable { get; }

    MacOsFileDialogNativeResult Show(in MacOsFileDialogNativeRequest request);
}

internal interface IMacOsFileDialogOwnerResolver
{
    nint Resolve(LibreHandle owner);
}

internal sealed class ProGpuMacOsFileDialogOwnerResolver : IMacOsFileDialogOwnerResolver
{
    private readonly ILibreHandleRegistry _handles;

    internal ProGpuMacOsFileDialogOwnerResolver(ILibreHandleRegistry handles)
    {
        _handles = handles ?? throw new ArgumentNullException(nameof(handles));
    }

    public nint Resolve(LibreHandle owner)
    {
        if (owner.IsNull)
        {
            return 0;
        }

        if (!_handles.TryGet(owner, out SilkLibreWindow? window))
        {
            throw new ArgumentException("The file-dialog owner must be a live Silk.NET window.", nameof(owner));
        }

        NativeWindowHandle native = window.NativeHandle;
        if (native.Kind != NativeWindowKind.Cocoa || !native.IsValid)
        {
            throw new ArgumentException("The file-dialog owner must expose a live NSWindow.", nameof(owner));
        }

        return native.Handle;
    }
}

/// <summary>Selects files and folders with native AppKit panels on the owning UI thread.</summary>
public sealed class MacOsAppKitFileDialogService : ILibreFileDialogService
{
    private readonly ILibreDispatcher _dispatcher;
    private readonly IMacOsFileDialogNative _native;
    private readonly IMacOsFileDialogOwnerResolver _owners;

    public MacOsAppKitFileDialogService(
        ILibreDispatcher dispatcher,
        ILibreHandleRegistry handles)
        : this(
            dispatcher,
            AppKitMacOsFileDialogNative.Instance,
            new ProGpuMacOsFileDialogOwnerResolver(handles))
    {
    }

    internal MacOsAppKitFileDialogService(
        ILibreDispatcher dispatcher,
        IMacOsFileDialogNative native,
        IMacOsFileDialogOwnerResolver owners)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _native = native ?? throw new ArgumentNullException(nameof(native));
        _owners = owners ?? throw new ArgumentNullException(nameof(owners));
    }

    public LibreFileDialogResult Show(in LibreFileDialogRequest request)
    {
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("File dialogs must be shown on the owning dispatcher thread.");
        }

        if (!_native.IsAvailable)
        {
            throw new PlatformNotSupportedException("The AppKit file-dialog adapter requires macOS.");
        }

        LibreFileDialogRequestValidator.Validate(request);
        if (request.Options.HasFlag(LibreFileDialogOptions.ShowHelp)
            && request.HelpRequested is not null)
        {
            throw new PlatformNotSupportedException(
                "AppKit file panels do not provide the canonical WinForms Help callback.");
        }

        nint owner = _owners.Resolve(request.Owner);
        MacOsFileDialogNativeRequest nativeRequest = CreateNativeRequest(request, owner);
        MacOsFileDialogNativeResult nativeResult = _native.Show(nativeRequest);
        if (!nativeResult.Accepted)
        {
            return new(
                false,
                [.. request.SelectedPaths],
                request.FilterIndex,
                request.Options.HasFlag(LibreFileDialogOptions.ReadOnlyChecked));
        }

        ArgumentNullException.ThrowIfNull(nativeResult.SelectedPaths);
        string[] paths = [.. nativeResult.SelectedPaths];
        if (paths.Length == 0 || paths.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException("AppKit accepted the dialog without returning a filesystem path.");
        }

        if (!request.Options.HasFlag(LibreFileDialogOptions.MultiSelect) && paths.Length != 1)
        {
            throw new InvalidOperationException("AppKit returned multiple paths for a single-selection dialog.");
        }

        return new(
            true,
            paths,
            request.FilterIndex,
            request.Options.HasFlag(LibreFileDialogOptions.ReadOnlyChecked));
    }

    internal static MacOsFileDialogNativeRequest CreateNativeRequest(
        in LibreFileDialogRequest request,
        nint ownerWindow)
    {
        (string directory, string name) = ResolveInitialLocation(request);
        return new(
            request.Kind,
            request.Title.Length > 0 ? request.Title : request.Description,
            request.Title.Length > 0 ? request.Description : string.Empty,
            directory,
            name,
            ResolveAllowedExtensions(request),
            request.Kind == LibreFileDialogKind.OpenFile
                && request.Options.HasFlag(LibreFileDialogOptions.MultiSelect),
            request.Options.HasFlag(LibreFileDialogOptions.ShowHiddenFiles),
            request.Options.HasFlag(LibreFileDialogOptions.DereferenceLinks),
            request.Kind != LibreFileDialogKind.OpenFile
                && request.Options.HasFlag(LibreFileDialogOptions.ShowNewFolderButton),
            ownerWindow);
    }

    private static (string Directory, string Name) ResolveInitialLocation(
        in LibreFileDialogRequest request)
    {
        string selected = request.SelectedPaths.FirstOrDefault(
            static path => !string.IsNullOrWhiteSpace(path)) ?? string.Empty;
        if (selected.Length > 0
            && !Path.IsPathFullyQualified(selected)
            && request.InitialDirectory.Length > 0)
        {
            selected = Path.Join(request.InitialDirectory, selected);
        }

        if (request.Kind == LibreFileDialogKind.SelectFolder)
        {
            return (selected.Length > 0 ? selected : request.InitialDirectory, string.Empty);
        }

        if (selected.Length == 0)
        {
            return (request.InitialDirectory, string.Empty);
        }

        return (Path.GetDirectoryName(selected) ?? request.InitialDirectory, Path.GetFileName(selected));
    }

    private static List<string> ResolveAllowedExtensions(
        in LibreFileDialogRequest request)
    {
        if (request.Kind == LibreFileDialogKind.SelectFolder || request.Filters.Count == 0)
        {
            return [];
        }

        LibreFileDialogFilter filter = request.Filters[request.FilterIndex - 1];
        List<string> extensions = [];
        foreach (string pattern in filter.Patterns)
        {
            string trimmed = pattern.Trim();
            if (trimmed is "*" or "*.*")
            {
                return [];
            }

            string extension;
            if (trimmed.StartsWith("*.", StringComparison.Ordinal))
            {
                extension = trimmed[2..];
            }
            else if (!trimmed.Contains('*') && !trimmed.Contains('?')
                && !trimmed.Contains(Path.DirectorySeparatorChar)
                && !trimmed.Contains(Path.AltDirectorySeparatorChar))
            {
                extension = trimmed.TrimStart('.');
            }
            else
            {
                throw new PlatformNotSupportedException(
                    $"AppKit cannot represent the file-dialog wildcard pattern '{pattern}'.");
            }

            if (extension.Length > 0 && !extensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                extensions.Add(extension);
            }
        }

        return extensions;
    }
}

/// <summary>The AppKit panel that Windows Presentation Foundation shows too.</summary>
internal sealed class AppKitMacOsFileDialogNative : IMacOsFileDialogNative
{
    internal static AppKitMacOsFileDialogNative Instance { get; } = new();

    private AppKitMacOsFileDialogNative()
    {
    }

    public bool IsAvailable => OperatingSystem.IsMacOS();

    public MacOsFileDialogNativeResult Show(in MacOsFileDialogNativeRequest request)
    {
        string[]? paths = MacOsFilePanel.Show(new MacOsFilePanelRequest(
            DesktopFileDialogMapping.ToDesktop(request.Kind), request.Title, request.InitialDirectory, request.InitialName,
            request.AllowedExtensions, request.AllowsMultipleSelection)
        {
            Message = request.Message,
            ShowsHiddenFiles = request.ShowsHiddenFiles,
            ResolvesAliases = request.ResolvesAliases,
            CanCreateDirectories = request.CanCreateDirectories,
            OwnerWindow = request.OwnerWindow,
        });
        return paths is null ? new(false, []) : new(true, paths);
    }

    internal static void VerifyRuntimeBindings() => MacOsFilePanel.VerifyRuntimeBindings();
}
