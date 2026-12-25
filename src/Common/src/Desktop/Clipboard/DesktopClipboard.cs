// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>What is on the clipboard, under the format names of Windows.</summary>
internal abstract class DesktopClipboardData
{
    /// <summary>The object given with a copy of this process; null for what another program copied.</summary>
    internal virtual object? Source => null;

    internal abstract IReadOnlyList<string> Formats { get; }

    /// <returns>A string, a string array (files), or bytes (a PNG file for an image); null when there is none.</returns>
    internal abstract object? Read(string format);
}

/// <summary>What the system clipboard holds, as bytes under MIME types.</summary>
internal interface ISystemClipboard
{
    /// <summary>Replaces the contents; an empty copy clears them.</summary>
    /// <returns>False when the system does not take it now.</returns>
    bool TrySet(ClipboardCopy copy);

    /// <param name="contents">
    /// The copy itself while it is still what the system holds, what another program offers, or null for nothing.
    /// </param>
    /// <returns>False when the system does not say.</returns>
    bool TryGet(out IClipboardContents? contents);

    /// <summary>The process ends: the system, or a program that stays, is to keep what it can of the copy.</summary>
    void Flush()
    {
    }
}

internal interface IClipboardContents
{
    IReadOnlyCollection<string> Types { get; }

    byte[]? Read(string type);
}

/// <summary>What this process copied, as it was at that moment.</summary>
internal sealed class ClipboardCopy(object? source, IReadOnlyDictionary<string, byte[]> data) : IClipboardContents
{
    internal object? Source => source;

    internal IReadOnlyDictionary<string, byte[]> Data => data;

    public IReadOnlyCollection<string> Types { get; } = [.. data.Keys];

    public byte[]? Read(string type) => data.TryGetValue(type, out byte[]? value) ? value : null;
}

/// <summary>
/// The clipboard outside Windows, for Windows Presentation Foundation and Windows Forms together. The system says what
/// is on it at every request; what this process copied is given back as the object it was only while it is still there.
/// </summary>
internal static class DesktopClipboard
{
    private static readonly Lock s_lock = new();
    private static ISystemClipboard[]? s_systems;
    // What the system refused, or only a lesser way to it took, such as one for text: this process still has all of it.
    private static ClipboardCopy? s_ownOnly;
    // What the system held right after that. Anything else there later is newer than the copy.
    private static IClipboardContents? s_beforeAnother;
    private static ISystemClipboard? s_host;
    private static ISystemClipboard? s_waylandWindows;
    private static ISystemClipboard? s_tools;
    private static ISystemClipboard? s_text;

    static DesktopClipboard()
    {
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => Flush();
    }

    /// <summary>The clipboard of a phone or a page; there is no other one then.</summary>
    internal static void UseHost(ISystemClipboard clipboard) => Change(ref s_host, clipboard);

    /// <summary>The clipboard of the Wayland windows of Windows Presentation Foundation.</summary>
    internal static void UseWayland(ISystemClipboard clipboard) => Change(ref s_waylandWindows, clipboard);

    /// <summary>
    /// The programs of the desktop that copy text for others. Wayland takes a copy only from the program the user works
    /// with; they have a way around that.
    /// </summary>
    internal static void UseTools(ISystemClipboard clipboard) => Change(ref s_tools, clipboard);

    /// <summary>A clipboard for text alone, where there is no better one.</summary>
    internal static void UseText(ISystemClipboard clipboard) => Change(ref s_text, clipboard);

    internal static void Set(object? source, IEnumerable<KeyValuePair<string, object>> data) =>
        Set(ClipboardFormats.CreateCopy(source, data), Systems);

    internal static void Set(ClipboardCopy copy, IReadOnlyList<ISystemClipboard> systems)
    {
        int taker = 0;
        while (taker < systems.Count && !systems[taker].TrySet(copy))
        {
            taker++;
        }

        bool isWhole = taker == 0 && systems.Count > 0;
        IClipboardContents? held = null;
        if (!isWhole)
        {
            TryGet(systems, out held);
        }

        lock (s_lock)
        {
            s_ownOnly = isWhole ? null : copy;
            s_beforeAnother = held;
        }
    }

    internal static void Clear() => Set(source: null, []);

    /// <returns>Null when nothing is on the clipboard.</returns>
    internal static DesktopClipboardData? Get() => Get(Systems);

    internal static DesktopClipboardData? Get(IReadOnlyList<ISystemClipboard> systems)
    {
        bool known = TryGet(systems, out IClipboardContents? contents);
        lock (s_lock)
        {
            if (s_ownOnly is { } own)
            {
                if (!known || contents is null || ReferenceEquals(contents, s_beforeAnother))
                {
                    return Wrap(own);
                }

                s_ownOnly = null;
                s_beforeAnother = null;
            }
        }

        return Wrap(contents);
    }

    private static bool TryGet(IReadOnlyList<ISystemClipboard> systems, out IClipboardContents? contents)
    {
        foreach (ISystemClipboard system in systems)
        {
            if (system.TryGet(out contents))
            {
                return true;
            }
        }

        contents = null;
        return false;
    }

    internal static void Flush()
    {
        foreach (ISystemClipboard system in s_systems ?? [])
        {
            system.Flush();
        }
    }

    private static ClipboardFormats.Contents? Wrap(IClipboardContents? contents) => contents switch
    {
        null or ClipboardCopy { Source: null, Data.Count: 0 } => null,
        _ => new ClipboardFormats.Contents(contents),
    };

    private static ISystemClipboard[] Systems
    {
        get
        {
            lock (s_lock)
            {
                return s_systems ??= [.. Create()];
            }
        }
    }

    private static IEnumerable<ISystemClipboard> Create()
    {
        if (s_host is { } host)
        {
            yield return host;
            yield break;
        }

        if (OperatingSystem.IsMacOS())
        {
            yield return MacOsClipboard.Instance;
            yield break;
        }

        if (OperatingSystem.IsLinux())
        {
            if (UsesX11())
            {
                yield return X11Clipboard.Instance;
            }
            else if (s_waylandWindows is { } wayland)
            {
                yield return wayland;
            }

            if (s_tools is { } tools)
            {
                yield return tools;
            }
        }

        if (s_text is { } text)
        {
            yield return text;
        }
    }

    /// <summary>Whether the windows of this process are X11's; the clipboard of the other desktop needs the other windows.</summary>
    private static bool UsesX11() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
        (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ||
         string.Equals(Environment.GetEnvironmentVariable("PROGPU_WPF_LINUX_WINDOWING"), "x11", StringComparison.OrdinalIgnoreCase));

    private static void Change(ref ISystemClipboard? place, ISystemClipboard clipboard)
    {
        lock (s_lock)
        {
            place = clipboard;
            s_systems = null;
        }
    }
}

/// <summary>A clipboard that holds text alone, such as GLFW's.</summary>
internal sealed class TextClipboard(Func<string?> read, Action<string> write, Func<Exception, bool> isUnavailable) : ISystemClipboard
{
    private ClipboardCopy? _copy;
    private string _written = string.Empty;

    public bool TrySet(ClipboardCopy copy)
    {
        string text = ClipboardFormats.DecodeText(copy.Read(ClipboardFormats.Text)) ?? string.Empty;
        try
        {
            // Also without text: what was there before is replaced.
            write(text);
        }
        catch (Exception exception) when (isUnavailable(exception))
        {
            return false;
        }

        (_copy, _written) = (copy, text);
        return true;
    }

    public bool TryGet(out IClipboardContents? contents)
    {
        contents = null;
        string text;
        try
        {
            text = read() ?? string.Empty;
        }
        catch (Exception exception) when (isUnavailable(exception))
        {
            contents = _copy;
            return _copy is not null;
        }

        if (_copy is not null && string.Equals(text, _written, StringComparison.Ordinal))
        {
            contents = _copy;
        }
        else if (text.Length > 0)
        {
            contents = new ClipboardCopy(null, new Dictionary<string, byte[]>
            {
                [ClipboardFormats.Text] = ClipboardFormats.EncodeText(text),
            });
        }

        return true;
    }
}
