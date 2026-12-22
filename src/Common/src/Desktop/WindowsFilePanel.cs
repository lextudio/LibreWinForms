// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>What a Windows file dialog shows.</summary>
/// <param name="InitialName">The file name in the dialog, without a folder.</param>
/// <param name="FilterIndex">Which filter is selected, from 1; 0 for the first.</param>
internal sealed record WindowsFilePanelRequest(
    DesktopFileDialogKind Kind,
    string Title,
    string InitialDirectory,
    string InitialName,
    IReadOnlyList<DesktopFileDialogFilter> Filters,
    int FilterIndex,
    bool AllowsMultipleSelection)
{
    /// <summary>Without its dot; empty for none.</summary>
    public string DefaultExtension { get; init; } = string.Empty;

    /// <summary>Ask before a file that exists is replaced.</summary>
    public bool OverwritePrompt { get; init; } = true;

    public bool ShowsHiddenFiles { get; init; }

    /// <summary>False returns the shortcut itself rather than what it points to.</summary>
    public bool ResolvesLinks { get; init; } = true;

    /// <summary>The HWND the dialog is modal to; 0 for the active window of the thread.</summary>
    public nint OwnerWindow { get; init; }
}

/// <param name="FilterIndex">Which filter was selected, from 1.</param>
internal readonly record struct WindowsFilePanelResult(string[] Paths, int FilterIndex);

/// <summary>Selects files and folders with the common item dialogs of Windows, in this process.</summary>
internal static partial class WindowsFilePanel
{
    private const uint ClsctxInprocServer = 1;
    private const int ErrorCancelled = unchecked((int)0x800704C7);
    private const uint SigdnFileSystemPath = 0x80058000;

    internal const uint OverwritePrompt = 0x2;
    internal const uint NoChangeDirectory = 0x8;
    internal const uint PickFolders = 0x20;
    internal const uint ForceFileSystem = 0x40;
    internal const uint AllowMultiSelect = 0x200;
    internal const uint NoDereferenceLinks = 0x100000;
    internal const uint ForceShowHidden = 0x10000000;

    private static readonly Guid s_openDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid s_saveDialog = new("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");

    /// <returns>Null when the user cancelled.</returns>
    /// <exception cref="OperationCanceledException">The token was cancelled before or while the dialog was open.</exception>
    internal static WindowsFilePanelResult? Show(WindowsFilePanelRequest request, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The common item dialogs require Windows.");
        cancellationToken.ThrowIfCancellationRequested();
        if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("File dialogs must be shown on a thread of a single-threaded apartment (STAThread).");

        bool save = request.Kind == DesktopFileDialogKind.SaveFile;
        Guid classId = save ? s_saveDialog : s_openDialog;
        // Both classes implement IFileDialog; the open dialog's own interface follows it.
        Guid interfaceId = save ? typeof(IFileDialog).GUID : typeof(IFileOpenDialog).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(classId, 0, ClsctxInprocServer, interfaceId, out nint instance));
        IFileDialog dialog;
        var wrappers = new StrategyBasedComWrappers();
        try
        {
            dialog = (IFileDialog)wrappers.GetOrCreateObjectForComInstance(instance, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(instance);
        }

        try
        {
            Configure(dialog, request);
            nint owner = request.OwnerWindow != 0 ? request.OwnerWindow : GetActiveWindow();
            int result = dialog.Show(owner);
            cancellationToken.ThrowIfCancellationRequested();
            if (result == ErrorCancelled)
                return null;
            Marshal.ThrowExceptionForHR(result);

            dialog.GetFileTypeIndex(out uint filterIndex);
            return new WindowsFilePanelResult(ReadPaths(dialog, request.AllowsMultipleSelection && !save), checked((int)filterIndex));
        }
        finally
        {
            ((ComObject)(object)dialog).FinalRelease();
        }
    }

    internal static uint GetOptions(uint defaults, WindowsFilePanelRequest request)
    {
        // Whether an opened file must exist is checked by the framework, as with the dialogs of the other systems.
        const uint pathMustExist = 0x800, fileMustExist = 0x1000;
        uint options = defaults & ~(OverwritePrompt | pathMustExist | fileMustExist);
        options |= ForceFileSystem | NoChangeDirectory;
        if (request.Kind == DesktopFileDialogKind.SaveFile && request.OverwritePrompt)
            options |= OverwritePrompt;
        if (request.Kind == DesktopFileDialogKind.SelectFolder)
            options |= PickFolders;
        if (request.AllowsMultipleSelection && request.Kind != DesktopFileDialogKind.SaveFile)
            options |= AllowMultiSelect;
        if (request.ShowsHiddenFiles)
            options |= ForceShowHidden;
        if (!request.ResolvesLinks)
            options |= NoDereferenceLinks;
        return options;
    }

    private static unsafe void Configure(IFileDialog dialog, WindowsFilePanelRequest request)
    {
        dialog.GetOptions(out uint defaults);
        dialog.SetOptions(GetOptions(defaults, request));
        if (request.Title.Length > 0)
            dialog.SetTitle(request.Title);
        if (request.InitialName.Length > 0)
            dialog.SetFileName(request.InitialName);
        if (request.InitialDirectory.Length > 0 && Directory.Exists(request.InitialDirectory)
            && SHCreateItemFromParsingName(Path.GetFullPath(request.InitialDirectory), 0, typeof(IShellItem).GUID, out nint folder) >= 0)
        {
            try
            {
                dialog.SetFolder(folder);
            }
            finally
            {
                Marshal.Release(folder);
            }
        }

        if (request.Kind == DesktopFileDialogKind.SelectFolder)
            return;

        if (request.Filters.Count > 0)
        {
            var filters = new FilterSpec[request.Filters.Count];
            try
            {
                for (int i = 0; i < filters.Length; i++)
                {
                    filters[i].Name = Marshal.StringToCoTaskMemUni(request.Filters[i].Name);
                    filters[i].Pattern = Marshal.StringToCoTaskMemUni(string.Join(';', request.Filters[i].Patterns));
                }

                // The dialog copies them.
                fixed (FilterSpec* first = filters)
                    dialog.SetFileTypes((uint)filters.Length, (nint)first);
            }
            finally
            {
                foreach (FilterSpec filter in filters)
                {
                    Marshal.FreeCoTaskMem(filter.Name);
                    Marshal.FreeCoTaskMem(filter.Pattern);
                }
            }

            dialog.SetFileTypeIndex((uint)Math.Clamp(request.FilterIndex, 1, filters.Length));
        }

        if (request.DefaultExtension.Length > 0)
            dialog.SetDefaultExtension(request.DefaultExtension);
    }

    private static string[] ReadPaths(IFileDialog dialog, bool multiple)
    {
        if (!multiple)
        {
            dialog.GetResult(out IShellItem item);
            return [ReadPath(item)];
        }

        ((IFileOpenDialog)dialog).GetResults(out IShellItemArray items);
        items.GetCount(out uint count);
        string[] paths = new string[checked((int)count)];
        for (uint i = 0; i < count; i++)
        {
            items.GetItemAt(i, out IShellItem item);
            paths[i] = ReadPath(item);
        }

        return paths;
    }

    private static string ReadPath(IShellItem item)
    {
        item.GetDisplayName(SigdnFileSystemPath, out nint name);
        try
        {
            return Marshal.PtrToStringUni(name)
                ?? throw new InvalidOperationException("The file dialog returned an item without a path.");
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FilterSpec
    {
        public nint Name;
        public nint Pattern;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid interfaceId, out nint item);

    [LibraryImport("user32.dll")]
    private static partial nint GetActiveWindow();
}

// The members are in the order of the native tables, also those that nothing here calls.
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("42F85136-DB7E-439C-85F1-E4075D135FC8")]
internal partial interface IFileDialog
{
    // IModalWindow
    [PreserveSig]
    int Show(nint owner);

    void SetFileTypes(uint count, nint filters);
    void SetFileTypeIndex(uint index);
    void GetFileTypeIndex(out uint index);
    void Advise(nint events, out uint cookie);
    void Unadvise(uint cookie);
    void SetOptions(uint options);
    void GetOptions(out uint options);
    void SetDefaultFolder(nint folder);
    void SetFolder(nint folder);
    void GetFolder(out nint folder);
    void GetCurrentSelection(out nint item);
    void SetFileName(string name);
    void GetFileName(out nint name);
    void SetTitle(string title);
    void SetOkButtonLabel(string text);
    void SetFileNameLabel(string label);
    void GetResult(out IShellItem item);
    void AddPlace(nint item, int placement);
    void SetDefaultExtension(string extension);
    void Close(int result);
    void SetClientGuid(in Guid guid);
    void ClearClientData();
    void SetFilter(nint filter);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
internal partial interface IFileOpenDialog : IFileDialog
{
    void GetResults(out IShellItemArray items);
    void GetSelectedItems(out IShellItemArray items);
}

[GeneratedComInterface]
[Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
internal partial interface IShellItem
{
    void BindToHandler(nint bindContext, in Guid handler, in Guid interfaceId, out nint result);
    void GetParent(out nint parent);
    void GetDisplayName(uint form, out nint name);
    void GetAttributes(uint mask, out uint attributes);
    void Compare(nint item, uint hint, out int order);
}

[GeneratedComInterface]
[Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
internal partial interface IShellItemArray
{
    void BindToHandler(nint bindContext, in Guid handler, in Guid interfaceId, out nint result);
    void GetPropertyStore(int flags, in Guid interfaceId, out nint store);
    void GetPropertyDescriptionList(nint keyType, in Guid interfaceId, out nint list);
    void GetAttributes(uint flags, uint mask, out uint attributes);
    void GetCount(out uint count);
    void GetItemAt(uint index, out IShellItem item);
    void EnumItems(out nint enumerator);
}
