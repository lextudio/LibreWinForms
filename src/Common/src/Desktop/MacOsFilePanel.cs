// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>What a file dialog selects.</summary>
internal enum DesktopFileDialogKind
{
    OpenFile,
    SaveFile,
    SelectFolder,
}

/// <summary>What an AppKit file panel shows.</summary>
/// <param name="AllowedExtensions">Without their dot; empty for all files.</param>
internal sealed record MacOsFilePanelRequest(
    DesktopFileDialogKind Kind,
    string Title,
    string InitialDirectory,
    string InitialName,
    IReadOnlyList<string> AllowedExtensions,
    bool AllowsMultipleSelection)
{
    public string Message { get; init; } = string.Empty;

    public bool ShowsHiddenFiles { get; init; }

    public bool ResolvesAliases { get; init; } = true;

    public bool CanCreateDirectories { get; init; } = true;

    /// <summary>The NSWindow the panel is a sheet of; 0 for a panel of the whole application.</summary>
    public nint OwnerWindow { get; init; }
}

/// <summary>Selects files and folders with AppKit's panels, on the main thread of the application.</summary>
internal static unsafe class MacOsFilePanel
{
    private const nint NSModalResponseOk = 1;
    private static readonly Lock s_frameworkLock = new();
    private static nint s_appKit;
    private static nint s_uniformTypeIdentifiers;
    private static nint s_blockIsa;

    /// <returns>The selected paths, or null when the user cancelled.</returns>
    /// <exception cref="OperationCanceledException">The token closed the panel.</exception>
    internal static string[]? Show(MacOsFilePanelRequest request, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("The AppKit file-dialog adapter requires macOS.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        EnsureFrameworksLoaded();
        if (!ObjectiveC.SendBool(ObjectiveC.GetClass("NSThread"), Selectors.IsMainThread))
        {
            throw new InvalidOperationException("AppKit file dialogs must run on the macOS main thread.");
        }

        nint pool = ObjectiveC.Send(ObjectiveC.Send(ObjectiveC.GetClass("NSAutoreleasePool"), Selectors.Alloc), Selectors.Init);
        nint panel = 0;
        nint nameDelegate = 0;
        try
        {
            // A panel of its own, so that a cancellation that is still queued cannot close a later one.
            panel = ObjectiveC.Send(ObjectiveC.Send(ObjectiveC.GetClass(
                request.Kind == DesktopFileDialogKind.SaveFile ? "NSSavePanel" : "NSOpenPanel"), Selectors.Alloc), Selectors.Init);
            if (panel == 0)
            {
                throw new InvalidOperationException("AppKit did not create a file panel.");
            }

            nameDelegate = Configure(panel, request);
            using CancellationTokenRegistration registration = cancellationToken.Register(
                static state => QueueCancel((nint)state!), panel);
            cancellationToken.ThrowIfCancellationRequested();
            nint response = request.OwnerWindow == 0
                ? ObjectiveC.Send(panel, Selectors.RunModal)
                : RunOwnedSheet(panel, request.OwnerWindow);
            cancellationToken.ThrowIfCancellationRequested();
            return response == NSModalResponseOk ? ReadSelectedPaths(panel, request.Kind) : null;
        }
        finally
        {
            if (panel != 0)
            {
                ObjectiveC.SendVoid(panel, Selectors.OrderOut, 0);
                ObjectiveC.SendVoid(panel, Selectors.SetDelegate, 0);
                ObjectiveC.SendVoid(panel, Selectors.Release);
            }

            if (nameDelegate != 0)
            {
                MacOsSavePanelNames.Release(nameDelegate);
            }

            if (pool != 0)
            {
                ObjectiveC.SendVoid(pool, Selectors.Drain);
            }
        }
    }

    internal static void VerifyRuntimeBindings()
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("The AppKit binding check requires macOS.");
        }

        EnsureFrameworksLoaded();
        nint openPanel = ObjectiveC.GetClass("NSOpenPanel");
        nint savePanel = ObjectiveC.GetClass("NSSavePanel");
        nint uniformType = ObjectiveC.GetClass("UTType");
        if (openPanel == 0 || savePanel == 0 || uniformType == 0)
        {
            throw new InvalidOperationException("Required AppKit or Uniform Type Identifiers classes are unavailable.");
        }

        if (!ObjectiveC.HasClassMethod(uniformType, Selectors.TypeWithFilenameExtension)
            || !ObjectiveC.HasInstanceMethod(savePanel, Selectors.SetAllowedContentTypes)
            || !ObjectiveC.HasInstanceMethod(savePanel, Selectors.BeginSheetModalForWindow)
            || !ObjectiveC.HasInstanceMethod(savePanel, Selectors.RunModal))
        {
            throw new InvalidOperationException("Required modern AppKit file-panel selectors are unavailable.");
        }
    }

    /// <returns>The delegate that completes the name to save, which must outlive the panel; 0 without one.</returns>
    private static nint Configure(nint panel, MacOsFilePanelRequest request)
    {
        if (request.Title.Length > 0)
        {
            ObjectiveC.SendVoid(panel, Selectors.SetTitle, ObjectiveC.CreateString(request.Title));
        }

        if (request.Message.Length > 0)
        {
            ObjectiveC.SendVoid(panel, Selectors.SetMessage, ObjectiveC.CreateString(request.Message));
        }

        if (request.InitialDirectory.Length > 0)
        {
            nint path = ObjectiveC.CreateString(request.InitialDirectory);
            nint url = ObjectiveC.Send(
                ObjectiveC.GetClass("NSURL"),
                Selectors.FileUrlWithPathIsDirectory,
                path,
                true);
            ObjectiveC.SendVoid(panel, Selectors.SetDirectoryUrl, url);
        }

        if (request.InitialName.Length > 0)
        {
            ObjectiveC.SendVoid(
                panel,
                Selectors.SetNameFieldStringValue,
                ObjectiveC.CreateString(request.InitialName));
        }

        ObjectiveC.SendVoid(panel, Selectors.SetShowsHiddenFiles, request.ShowsHiddenFiles);
        ObjectiveC.SendVoid(panel, Selectors.SetCanCreateDirectories, request.CanCreateDirectories);
        nint nameDelegate = 0;
        if (request.AllowedExtensions.Count > 0)
        {
            nint[] types = CreateContentTypes(request.AllowedExtensions);
            if (request.Kind == DesktopFileDialogKind.SaveFile
                && !Array.TrueForAll(types, static type => ObjectiveC.SendBool(type, Selectors.IsDeclared)))
            {
                // AppKit does not recognize an extension that no application declares: with .sln allowed it saves
                // App.sln as App.sln.sln, and asks about replacing that file.
                nameDelegate = MacOsSavePanelNames.Create(request.AllowedExtensions);
                ObjectiveC.SendVoid(panel, Selectors.SetDelegate, nameDelegate);
            }
            else
            {
                ObjectiveC.SendVoid(panel, Selectors.SetAllowedContentTypes, ObjectiveC.CreateObjectArray(types));
            }
        }

        if (request.Kind != DesktopFileDialogKind.SaveFile)
        {
            bool folders = request.Kind == DesktopFileDialogKind.SelectFolder;
            ObjectiveC.SendVoid(panel, Selectors.SetCanChooseFiles, !folders);
            ObjectiveC.SendVoid(panel, Selectors.SetCanChooseDirectories, folders);
            ObjectiveC.SendVoid(panel, Selectors.SetAllowsMultipleSelection, request.AllowsMultipleSelection);
            ObjectiveC.SendVoid(panel, Selectors.SetResolvesAliases, request.ResolvesAliases);
        }

        return nameDelegate;
    }

    private static nint RunOwnedSheet(nint panel, nint owner)
    {
        nint application = ObjectiveC.Send(ObjectiveC.GetClass("NSApplication"), Selectors.SharedApplication);
        SheetContext context = new(application);
        GCHandle handle = GCHandle.Alloc(context);
        try
        {
            BlockLiteral block = new()
            {
                Isa = s_blockIsa,
                Flags = 1 << 30,
                Invoke = &SheetCompleted,
                Descriptor = BlockMetadata.Descriptor,
                Context = GCHandle.ToIntPtr(handle),
            };
            ObjectiveC.SendVoid(panel, Selectors.BeginSheetModalForWindow, owner, (nint)(&block));
            nint modalResult = ObjectiveC.Send(application, Selectors.RunModalForWindow, panel);
            return context.Completed ? context.Response : modalResult;
        }
        finally
        {
            handle.Free();
        }
    }

    /// <summary>Closes a panel from any thread, also while it runs modally.</summary>
    private static void QueueCancel(nint panel)
    {
        nint pool = ObjectiveC.Send(ObjectiveC.Send(ObjectiveC.GetClass("NSAutoreleasePool"), Selectors.Alloc), Selectors.Init);
        try
        {
            nint foundation = NativeLibrary.Load("/System/Library/Frameworks/Foundation.framework/Foundation");
            nint modes = ObjectiveC.CreateObjectArray(
            [
                Marshal.ReadIntPtr(NativeLibrary.GetExport(s_appKit, "NSModalPanelRunLoopMode")),
                Marshal.ReadIntPtr(NativeLibrary.GetExport(foundation, "NSDefaultRunLoopMode")),
            ]);
            // Foundation keeps the panel and the modes until the main thread has run the selector.
            ObjectiveC.PerformOnMainThread(panel, Selectors.Cancel, modes);
        }
        finally
        {
            ObjectiveC.SendVoid(pool, Selectors.Drain);
        }
    }

    private static nint[] CreateContentTypes(IReadOnlyList<string> extensions)
    {
        nint typeClass = ObjectiveC.GetClass("UTType");
        if (typeClass == 0)
        {
            throw new PlatformNotSupportedException(
                "The AppKit file-dialog adapter requires Uniform Type Identifiers support.");
        }

        nint[] types = new nint[extensions.Count];
        for (int index = 0; index < extensions.Count; index++)
        {
            types[index] = ObjectiveC.Send(
                typeClass,
                Selectors.TypeWithFilenameExtension,
                ObjectiveC.CreateString(extensions[index]));
            if (types[index] == 0)
            {
                throw new InvalidOperationException(
                    $"Uniform Type Identifiers rejected the filename extension '{extensions[index]}'.");
            }
        }

        return types;
    }

    [UnmanagedCallersOnly]
    private static void SheetCompleted(nint blockPointer, nint response)
    {
        BlockLiteral* block = (BlockLiteral*)blockPointer;
        SheetContext context = (SheetContext)GCHandle.FromIntPtr(block->Context).Target!;
        context.Response = response;
        context.Completed = true;
        ObjectiveC.SendVoid(context.Application, Selectors.StopModalWithCode, response);
    }

    private static string[] ReadSelectedPaths(nint panel, DesktopFileDialogKind kind)
    {
        if (kind == DesktopFileDialogKind.SaveFile)
        {
            nint url = ObjectiveC.Send(panel, Selectors.Url);
            return url == 0 ? [] : [ObjectiveC.ReadPath(url)];
        }

        nint urls = ObjectiveC.Send(panel, Selectors.Urls);
        nuint count = ObjectiveC.SendUnsigned(urls, Selectors.Count);
        string[] paths = new string[checked((int)count)];
        for (nuint index = 0; index < count; index++)
        {
            paths[checked((int)index)] = ObjectiveC.ReadPath(
                ObjectiveC.Send(urls, Selectors.ObjectAtIndex, index));
        }

        return paths;
    }

    internal static void EnsureFrameworksLoaded()
    {
        if (Volatile.Read(ref s_appKit) != 0)
        {
            return;
        }

        lock (s_frameworkLock)
        {
            if (s_appKit == 0)
            {
                s_appKit = NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
                s_uniformTypeIdentifiers = NativeLibrary.Load(
                    "/System/Library/Frameworks/UniformTypeIdentifiers.framework/UniformTypeIdentifiers");
                nint system = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
                s_blockIsa = NativeLibrary.GetExport(system, "_NSConcreteStackBlock");
            }
        }
    }

    private sealed class SheetContext(nint application)
    {
        internal nint Application { get; } = application;

        internal bool Completed { get; set; }

        internal nint Response { get; set; }
    }

#pragma warning disable IDE1006 // Native ABI field names mirror the Objective-C block layout.
    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral
    {
        internal nint Isa;
        internal int Flags;
        internal int Reserved;
        internal delegate* unmanaged<nint, nint, void> Invoke;
        internal nint Descriptor;
        internal nint Context;
    }

    private static class BlockMetadata
    {
        internal static readonly nint Descriptor = CreateDescriptor();

        private static nint CreateDescriptor()
        {
            nint signature = AllocateUtf8("v@?q");
            BlockDescriptor* descriptor = (BlockDescriptor*)RuntimeHelpers.AllocateTypeAssociatedMemory(
                typeof(BlockMetadata),
                sizeof(BlockDescriptor));
            descriptor->Reserved = 0;
            descriptor->Size = (nuint)sizeof(BlockLiteral);
            descriptor->Signature = signature;
            return (nint)descriptor;
        }

        private static nint AllocateUtf8(string value)
        {
            int length = Encoding.UTF8.GetByteCount(value);
            byte* buffer = (byte*)RuntimeHelpers.AllocateTypeAssociatedMemory(
                typeof(BlockMetadata),
                length + 1);
            Span<byte> destination = new(buffer, length + 1);
            Encoding.UTF8.GetBytes(value, destination);
            destination[length] = 0;
            return (nint)buffer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlockDescriptor
        {
            internal nuint Reserved;
            internal nuint Size;
            internal nint Signature;
        }
    }

    private static class Selectors
    {
        internal static readonly nint Alloc = ObjectiveC.GetSelector("alloc");
        internal static readonly nint Init = ObjectiveC.GetSelector("init");
        internal static readonly nint Drain = ObjectiveC.GetSelector("drain");
        internal static readonly nint IsMainThread = ObjectiveC.GetSelector("isMainThread");
        internal static readonly nint Release = ObjectiveC.GetSelector("release");
        internal static readonly nint OrderOut = ObjectiveC.GetSelector("orderOut:");
        internal static readonly nint Cancel = ObjectiveC.GetSelector("cancel:");
        internal static readonly nint SetTitle = ObjectiveC.GetSelector("setTitle:");
        internal static readonly nint SetMessage = ObjectiveC.GetSelector("setMessage:");
        internal static readonly nint SetDirectoryUrl = ObjectiveC.GetSelector("setDirectoryURL:");
        internal static readonly nint SetNameFieldStringValue = ObjectiveC.GetSelector("setNameFieldStringValue:");
        internal static readonly nint SetDelegate = ObjectiveC.GetSelector("setDelegate:");
        internal static readonly nint IsDeclared = ObjectiveC.GetSelector("isDeclared");
        internal static readonly nint SetAllowedContentTypes = ObjectiveC.GetSelector("setAllowedContentTypes:");
        internal static readonly nint TypeWithFilenameExtension = ObjectiveC.GetSelector("typeWithFilenameExtension:");
        internal static readonly nint SetCanChooseFiles = ObjectiveC.GetSelector("setCanChooseFiles:");
        internal static readonly nint SetCanChooseDirectories = ObjectiveC.GetSelector("setCanChooseDirectories:");
        internal static readonly nint SetAllowsMultipleSelection = ObjectiveC.GetSelector("setAllowsMultipleSelection:");
        internal static readonly nint SetResolvesAliases = ObjectiveC.GetSelector("setResolvesAliases:");
        internal static readonly nint SetShowsHiddenFiles = ObjectiveC.GetSelector("setShowsHiddenFiles:");
        internal static readonly nint SetCanCreateDirectories = ObjectiveC.GetSelector("setCanCreateDirectories:");
        internal static readonly nint FileUrlWithPathIsDirectory = ObjectiveC.GetSelector("fileURLWithPath:isDirectory:");
        internal static readonly nint RunModal = ObjectiveC.GetSelector("runModal");
        internal static readonly nint BeginSheetModalForWindow = ObjectiveC.GetSelector("beginSheetModalForWindow:completionHandler:");
        internal static readonly nint SharedApplication = ObjectiveC.GetSelector("sharedApplication");
        internal static readonly nint RunModalForWindow = ObjectiveC.GetSelector("runModalForWindow:");
        internal static readonly nint StopModalWithCode = ObjectiveC.GetSelector("stopModalWithCode:");
        internal static readonly nint Url = ObjectiveC.GetSelector("URL");
        internal static readonly nint Urls = ObjectiveC.GetSelector("URLs");
        internal static readonly nint Count = ObjectiveC.GetSelector("count");
        internal static readonly nint ObjectAtIndex = ObjectiveC.GetSelector("objectAtIndex:");
    }
#pragma warning restore IDE1006
}

/// <summary>
/// The delegate of a save panel that completes the name with an extension. AppKit asks it when the user confirms the
/// name and before it asks whether to replace a file.
/// </summary>
internal static unsafe class MacOsSavePanelNames
{
    internal static nint UserEnteredFilename { get; } = ObjectiveC.GetSelector("panel:userEnteredFilename:confirmed:");
    private static readonly Dictionary<nint, IReadOnlyList<string>> s_extensions = [];
    private static readonly Lock s_lock = new();
    private static nint s_class;

    /// <summary>The name with the first extension, unless it ends with one of them.</summary>
    internal static string Complete(string name, IReadOnlyList<string> extensions)
    {
        foreach (string extension in extensions)
        {
            if (name.Length > extension.Length + 1
                && name[^(extension.Length + 1)] == '.'
                && name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return extensions.Count == 0 ? name : $"{name}.{extensions[0]}";
    }

    internal static nint Create(IReadOnlyList<string> extensions)
    {
        lock (s_lock)
        {
            if (s_class == 0)
            {
                // More than one assembly can hold this file, and a process has one namespace of classes.
                s_class = ObjectiveC.CreateClass(
                    $"OpenAvalonSavePanelNames{Guid.NewGuid():N}",
                    UserEnteredFilename,
                    (nint)(delegate* unmanaged<nint, nint, nint, nint, byte, nint>)&CompleteEnteredName,
                    "@@:@@B");
            }

            nint instance = ObjectiveC.Send(
                ObjectiveC.Send(s_class, ObjectiveC.GetSelector("alloc")),
                ObjectiveC.GetSelector("init"));
            s_extensions[instance] = extensions;
            return instance;
        }
    }

    internal static void Release(nint instance)
    {
        lock (s_lock)
        {
            s_extensions.Remove(instance);
        }

        ObjectiveC.SendVoid(instance, ObjectiveC.GetSelector("release"));
    }

    [UnmanagedCallersOnly]
    private static nint CompleteEnteredName(nint self, nint selector, nint panel, nint name, byte confirmed)
    {
        try
        {
            IReadOnlyList<string>? extensions;
            lock (s_lock)
            {
                s_extensions.TryGetValue(self, out extensions);
            }

            return extensions is null
                ? name
                : ObjectiveC.CreateString(Complete(ObjectiveC.ReadString(name), extensions));
        }
        catch (Exception)
        {
            // Nothing may unwind into AppKit: the name stays as it was typed.
            return name;
        }
    }
}

/// <summary>The Objective-C calls of <see cref="MacOsFilePanel"/>.</summary>
internal static unsafe partial class ObjectiveC
{
    private const string Library = "/usr/lib/libobjc.A.dylib";
    private static readonly nint s_stringWithUtf8 = GetSelector("stringWithUTF8String:");
    private static readonly nint s_arrayWithObjectsCount = GetSelector("arrayWithObjects:count:");
    private static readonly nint s_performOnMainThread = GetSelector("performSelectorOnMainThread:withObject:waitUntilDone:modes:");
    private static readonly nint s_path = GetSelector("path");
    private static readonly nint s_utf8String = GetSelector("UTF8String");

    internal static nint GetClass(string name) => ObjcGetClass(name);

    internal static nint GetSelector(string name) => SelRegisterName(name);

    internal static bool HasClassMethod(nint classObject, nint selector)
        => ClassGetClassMethod(classObject, selector) != 0;

    internal static bool HasInstanceMethod(nint classObject, nint selector)
        => ClassGetInstanceMethod(classObject, selector) != 0;

    internal static nint CreateString(string value)
        => Send(ObjectiveC.GetClass("NSString"), s_stringWithUtf8, value);

    internal static nint CreateObjectArray(IReadOnlyList<nint> values)
    {
        nint* objects = stackalloc nint[values.Count];
        for (int index = 0; index < values.Count; index++)
        {
            objects[index] = values[index];
        }

        return Send(ObjectiveC.GetClass("NSArray"), s_arrayWithObjectsCount, objects, (nuint)values.Count);
    }

    internal static string ReadString(nint value)
        => Marshal.PtrToStringUTF8(Send(value, s_utf8String)) ?? string.Empty;

    /// <summary>A class derived from NSObject with one method.</summary>
    internal static nint CreateClass(string name, nint selector, nint implementation, string types)
    {
        nint created = ObjcAllocateClassPair(GetClass("NSObject"), name, 0);
        if (created == 0 || ClassAddMethod(created, selector, implementation, types) == 0)
        {
            throw new InvalidOperationException($"The Objective-C class {name} could not be created.");
        }

        ObjcRegisterClassPair(created);
        return created;
    }

    internal static nint Send(nint receiver, nint selector, nint value, nint value2, bool value3)
        => ObjcMsgSendNIntNIntBool(receiver, selector, value, value2, value3 ? (byte)1 : (byte)0);

    internal static string ReadPath(nint url)
    {
        nint path = Send(url, s_path);
        nint utf8 = Send(path, s_utf8String);
        return utf8 == 0
            ? throw new InvalidOperationException("AppKit returned a URL without a filesystem path.")
            : Marshal.PtrToStringUTF8(utf8)
                ?? throw new InvalidOperationException("AppKit returned an invalid filesystem path.");
    }

    internal static nint Send(nint receiver, nint selector) => ObjcMsgSend(receiver, selector);

    internal static nint Send(nint receiver, nint selector, nint value)
        => ObjcMsgSendNInt(receiver, selector, value);

    internal static nint Send(nint receiver, nint selector, nuint value)
        => ObjcMsgSendNUInt(receiver, selector, value);

    internal static nint Send(nint receiver, nint selector, string value)
        => ObjcMsgSendString(receiver, selector, value);

    internal static nint Send(nint receiver, nint selector, nint value, bool value2)
        => ObjcMsgSendNIntBool(receiver, selector, value, value2 ? (byte)1 : (byte)0);

    internal static nint Send(nint receiver, nint selector, nint* objects, nuint count)
        => ObjcMsgSendObjectsCount(receiver, selector, objects, count);

    internal static bool SendBool(nint receiver, nint selector)
        => ObjcMsgSendBool(receiver, selector) != 0;

    internal static nuint SendUnsigned(nint receiver, nint selector)
        => ObjcMsgSendUnsigned(receiver, selector);

    internal static void SendVoid(nint receiver, nint selector)
        => ObjcMsgSendVoid(receiver, selector);

    internal static void SendVoid(nint receiver, nint selector, nint value)
        => ObjcMsgSendVoidNInt(receiver, selector, value);

    internal static void PerformOnMainThread(nint receiver, nint action, nint modes)
        => ObjcPerformOnMainThread(receiver, s_performOnMainThread, action, 0, 0, modes);

    internal static void SendVoid(nint receiver, nint selector, bool value)
        => ObjcMsgSendVoidBool(receiver, selector, value ? (byte)1 : (byte)0);

    internal static void SendVoid(nint receiver, nint selector, nint value, nint value2)
        => ObjcMsgSendVoidNIntNInt(receiver, selector, value, value2);

    [LibraryImport(Library, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ObjcGetClass(string name);

    [LibraryImport(Library, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint SelRegisterName(string name);

    [LibraryImport(Library, EntryPoint = "objc_allocateClassPair", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ObjcAllocateClassPair(nint superclass, string name, nuint extraBytes);

    [LibraryImport(Library, EntryPoint = "objc_registerClassPair")]
    private static partial void ObjcRegisterClassPair(nint classObject);

    [LibraryImport(Library, EntryPoint = "class_addMethod", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte ClassAddMethod(nint classObject, nint selector, nint implementation, string types);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSendNIntNIntBool(nint receiver, nint selector, nint value, nint value2, byte value3);

    [LibraryImport(Library, EntryPoint = "class_getClassMethod")]
    private static partial nint ClassGetClassMethod(nint classObject, nint selector);

    [LibraryImport(Library, EntryPoint = "class_getInstanceMethod")]
    private static partial nint ClassGetInstanceMethod(nint classObject, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSend(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSendNInt(nint receiver, nint selector, nint value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSendNUInt(nint receiver, nint selector, nuint value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint ObjcMsgSendString(nint receiver, nint selector, string value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSendNIntBool(nint receiver, nint selector, nint value, byte value2);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nint ObjcMsgSendObjectsCount(
        nint receiver,
        nint selector,
        nint* objects,
        nuint count);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial byte ObjcMsgSendBool(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial nuint ObjcMsgSendUnsigned(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void ObjcMsgSendVoid(nint receiver, nint selector);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void ObjcMsgSendVoidNInt(nint receiver, nint selector, nint value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void ObjcMsgSendVoidBool(nint receiver, nint selector, byte value);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void ObjcPerformOnMainThread(
        nint receiver,
        nint selector,
        nint action,
        nint argument,
        byte wait,
        nint modes);

    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    private static partial void ObjcMsgSendVoidNIntNInt(
        nint receiver,
        nint selector,
        nint value,
        nint value2);
}
