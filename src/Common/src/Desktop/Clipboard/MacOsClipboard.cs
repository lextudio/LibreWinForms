// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>A macOS pasteboard. Its change count says whether what this process copied is still there.</summary>
internal sealed unsafe class MacOsClipboard(string? name = null) : ISystemClipboard
{
    private const string FileUrl = "public.file-url";
    private const string Tiff = "public.tiff";
    // The names of a program's own formats must be made of the letters a uniform type identifier may have.
    private const string OwnType = "org.openavalon.format.";

    private static readonly (string Mime, string Type)[] s_types =
    [
        (ClipboardFormats.Text, "public.utf8-plain-text"),
        (ClipboardFormats.Html, "public.html"),
        (ClipboardFormats.Rtf, "public.rtf"),
        (ClipboardFormats.Csv, "public.comma-separated-values-text"),
        (ClipboardFormats.Png, "public.png"),
        (ClipboardFormats.Wave, "com.microsoft.waveform-audio"),
    ];

    private readonly Lock _lock = new();
    private ClipboardCopy? _copy;
    private nint _copyCount;
    private Contents? _contents;

    internal static MacOsClipboard Instance { get; } = new();

    public bool TrySet(ClipboardCopy copy)
    {
        using var pool = new Pool();
        if (Pasteboard is not (not 0 and nint pasteboard))
        {
            return false;
        }

        nint items = Send(Send(Class("NSMutableArray"), "alloc"), "init");
        try
        {
            string[] files = ClipboardFormats.DecodeFiles(copy.Read(ClipboardFormats.Files));
            // One item for each file, as Finder has them; the other forms of the contents go with the first.
            for (int index = 0; index < Math.Max(files.Length, 1); index++)
            {
                nint item = Send(Send(Class("NSPasteboardItem"), "alloc"), "init");
                if (index < files.Length)
                {
                    nint url = Send(Class("NSURL"), "fileURLWithPath:", String(files[index]));
                    SetData(item, FileUrl, Encoding.UTF8.GetBytes(ObjectiveC.ReadString(Send(url, "absoluteString"))));
                }

                if (index == 0)
                {
                    foreach ((string mime, byte[] data) in copy.Data)
                    {
                        if (ToType(mime) is { } type)
                        {
                            SetData(item, type, data);
                        }
                    }
                }

                Send(items, "addObject:", item);
                Send(item, "release");
            }

            lock (_lock)
            {
                Send(pasteboard, "clearContents");
                if (copy.Data.Count > 0)
                {
                    Send(pasteboard, "writeObjects:", items);
                }

                _copy = copy;
                _copyCount = Send(pasteboard, "changeCount");
                _contents = null;
            }

            return true;
        }
        finally
        {
            Send(items, "release");
        }
    }

    public bool TryGet(out IClipboardContents? contents)
    {
        contents = null;
        using var pool = new Pool();
        if (Pasteboard is not (not 0 and nint pasteboard))
        {
            return false;
        }

        nint count = Send(pasteboard, "changeCount");
        lock (_lock)
        {
            if (_copy is not null && _copyCount == count)
            {
                contents = _copy;
                return true;
            }

            _copy = null;
            if (_contents?.Count != count)
            {
                _contents = new Contents(this, count, ReadTypes(pasteboard));
            }

            contents = _contents.Types.Count > 0 ? _contents : null;
            return true;
        }
    }

    private nint Pasteboard
    {
        get
        {
            MacOsFilePanel.EnsureFrameworksLoaded();
            nint type = Class("NSPasteboard");
            return name is null ? Send(type, "generalPasteboard") : Send(type, "pasteboardWithName:", String(name));
        }
    }

    private static HashSet<string> ReadTypes(nint pasteboard)
    {
        var types = new HashSet<string>(StringComparer.Ordinal);
        nint array = Send(pasteboard, "types");
        for (nint index = 0, count = Send(array, "count"); index < count; index++)
        {
            string type = ObjectiveC.ReadString(Send(array, "objectAtIndex:", index));
            if (type == Tiff)
            {
                types.Add(ClipboardFormats.Png);
            }
            else if (type == FileUrl)
            {
                types.Add(ClipboardFormats.Files);
            }
            else if (type.StartsWith(OwnType, StringComparison.Ordinal))
            {
                try
                {
                    types.Add(Encoding.UTF8.GetString(Convert.FromHexString(type[OwnType.Length..])));
                }
                catch (FormatException)
                {
                }
            }
            else if (s_types.FirstOrDefault(known => known.Type == type).Mime is { } mime)
            {
                types.Add(mime);
            }
        }

        return types;
    }

    private byte[]? Read(string mime, nint count)
    {
        using var pool = new Pool();
        nint pasteboard = Pasteboard;
        if (Send(pasteboard, "changeCount") != count)
        {
            // Something else was copied since; it is not what was asked about.
            return null;
        }

        if (mime == ClipboardFormats.Files)
        {
            var files = new List<string>();
            nint items = Send(pasteboard, "pasteboardItems");
            for (nint index = 0, length = Send(items, "count"); index < length; index++)
            {
                nint text = Send(Send(items, "objectAtIndex:", index), "stringForType:", String(FileUrl));
                nint url = text == 0 ? 0 : Send(Class("NSURL"), "URLWithString:", text);
                // Finder names files by their number on the disk.
                nint path = url == 0 ? 0 : Send(Send(url, "filePathURL"), "path");
                if (path != 0)
                {
                    files.Add(ObjectiveC.ReadString(path));
                }
            }

            return ClipboardFormats.EncodeFiles(files);
        }

        byte[]? data = ToType(mime) is { } type ? ReadData(Send(pasteboard, "dataForType:", String(type))) : null;
        if (data is null && mime == ClipboardFormats.Png)
        {
            nint tiff = Send(pasteboard, "dataForType:", String(Tiff));
            nint image = tiff == 0 ? 0 : Send(Class("NSBitmapImageRep"), "imageRepWithData:", tiff);
            const nint NSBitmapImageFileTypePng = 4;
            data = image == 0 ? null
                : ReadData(Send(image, "representationUsingType:properties:", NSBitmapImageFileTypePng, Send(Class("NSDictionary"), "dictionary")));
        }

        return data;
    }

    private static string? ToType(string mime) =>
        s_types.FirstOrDefault(known => known.Mime == mime).Type ??
        (mime.StartsWith("application/x-openavalon-", StringComparison.Ordinal)
            ? OwnType + Convert.ToHexString(Encoding.UTF8.GetBytes(mime)).ToLowerInvariant()
            : null);

    private static void SetData(nint item, string type, byte[] data)
    {
        fixed (byte* bytes = data)
        {
            nint value = Send(Class("NSData"), "dataWithBytes:length:", (nint)bytes, data.Length);
            Send(item, "setData:forType:", value, String(type));
        }
    }

    private static byte[]? ReadData(nint data)
    {
        if (data == 0)
        {
            return null;
        }

        byte[] result = new byte[Send(data, "length")];
        if (result.Length > 0)
        {
            Marshal.Copy(Send(data, "bytes"), result, 0, result.Length);
        }

        return result;
    }

    private static nint Class(string className) => ObjectiveC.GetClass(className);

    private static nint String(string value) => ObjectiveC.CreateString(value);

    private static nint Send(nint receiver, string selector, nint value = 0, nint value2 = 0) =>
        MessageSend(receiver, ObjectiveC.GetSelector(selector), value, value2);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern nint MessageSend(nint receiver, nint selector, nint value, nint value2);

    private sealed class Contents(MacOsClipboard owner, nint count, HashSet<string> types) : IClipboardContents
    {
        internal nint Count => count;

        public IReadOnlyCollection<string> Types => types;

        public byte[]? Read(string type) => types.Contains(type) ? owner.Read(type, count) : null;
    }

    private readonly ref struct Pool
    {
        private readonly nint _pool;

        public Pool() => _pool = Send(Send(Class("NSAutoreleasePool"), "alloc"), "init");

        public void Dispose() => Send(_pool, "drain");
    }
}
