// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using Silk.NET.GLFW;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The clipboard of the system, which Windows Presentation Foundation in the same process uses too. Where only GLFW
/// reaches it, other programs get text; everything else stays available to this process.
/// </summary>
public sealed partial class ProGpuClipboardService : ILibreClipboardService
{
    private readonly ProGpuDispatcher _dispatcher;
    // Null for the ones of this desktop.
    private readonly ISystemClipboard[]? _systems;

    public ProGpuClipboardService(ProGpuDispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        DesktopClipboard.UseText(CreateText(ReadGlfwText, WriteGlfwText));
    }

    internal ProGpuClipboardService(
        ProGpuDispatcher dispatcher,
        Func<string?> readSystemText,
        Action<string> writeSystemText)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _systems = [CreateText(readSystemText, writeSystemText)];
    }

    public bool IsSupported => true;

    public void Clear() => Set(source: null, []);

    public ILibreDataTransfer? GetData() => (_systems is null ? DesktopClipboard.Get() : DesktopClipboard.Get(_systems)) switch
    {
        null => null,
        { Source: ILibreDataTransfer own } => own,
        { } data => new SystemDataTransfer(data),
    };

    public void SetData(ILibreDataTransfer data, bool persist, int retryTimes, int retryDelay)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(retryTimes);
        ArgumentOutOfRangeException.ThrowIfNegative(retryDelay);

        List<KeyValuePair<string, object>> values = [];
        foreach (string format in data.Formats)
        {
            if (data.GetData(format, autoConvert: false) is { } value)
            {
                values.Add(new(format, value));
            }
        }

        Set(data, values);
    }

    private void Set(object? source, IEnumerable<KeyValuePair<string, object>> values)
    {
        if (_systems is null)
        {
            DesktopClipboard.Set(source, values);
        }
        else
        {
            DesktopClipboard.Set(ClipboardFormats.CreateCopy(source, values), _systems);
        }
    }

    // GLFW belongs to the thread of the windows.
    private TextClipboard CreateText(Func<string?> read, Action<string> write)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        return new TextClipboard(
            () =>
            {
                string? text = null;
                Send(() => text = read());
                return text;
            },
            text => Send(() => write(text)),
            IsClipboardUnavailable);
    }

    private void Send(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.Send(action);
        }
    }

    private static bool IsClipboardUnavailable(Exception exception)
        => exception is DllNotFoundException
            or EntryPointNotFoundException
            or GlfwException
            or InvalidOperationException;

    private static unsafe string? ReadGlfwText()
    {
        if (OperatingSystem.IsWindows())
        {
            return ReadWindowsText();
        }

        // The clipboard can be used before the first window.
        SourceWindowFactory.EnsureSilkPlatformsRegistered();
        return GlfwProvider.GLFW.Value.GetClipboardString(window: null);
    }

    /// <summary>
    /// GLFW reports a clipboard without text while it has it open, and Silk.NET throws from that report: GLFW never
    /// closes the clipboard then, and no other program can use it until this process ends.
    /// </summary>
    internal static unsafe string? ReadWindowsText()
    {
        const uint UnicodeText = 13;

        // Without opening the clipboard, which another program may hold at the moment.
        if (!IsClipboardFormatAvailable(UnicodeText))
        {
            return null;
        }

        for (int attempt = 0; !OpenClipboard(0); attempt++)
        {
            if (attempt == 5)
            {
                throw new InvalidOperationException("Another program holds the clipboard.");
            }

            Thread.Sleep(5);
        }

        try
        {
            nint handle = GetClipboardData(UnicodeText);
            char* text = handle == 0 ? null : (char*)GlobalLock(handle);
            if (text is null)
            {
                return null;
            }

            try
            {
                // The block may lack the terminating null.
                ReadOnlySpan<char> block = new(text, checked((int)(GlobalSize(handle) / sizeof(char))));
                int end = block.IndexOf('\0');
                return new string(end < 0 ? block : block[..end]);
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint newOwner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    private static partial nint GetClipboardData(uint format);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(nint memory);

    private static unsafe void WriteGlfwText(string text)
    {
        SourceWindowFactory.EnsureSilkPlatformsRegistered();
        GlfwProvider.GLFW.Value.SetClipboardString(window: null, text);
    }

    private sealed class SystemDataTransfer(DesktopClipboardData data) : ILibreDataTransfer
    {
        public IReadOnlyList<string> Formats => data.Formats;

        public bool Contains(string format, bool autoConvert)
            => data.Formats.Contains(format, StringComparer.Ordinal)
                || (ClipboardFormats.IsImage(format) && data.Formats.Any(ClipboardFormats.IsImage));

        public object? GetData(string format, bool autoConvert)
            => Contains(format, autoConvert) ? data.Read(format) : null;
    }
}
