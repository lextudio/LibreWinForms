// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LeXtudio.UI.Hosting;
using LibreWinForms.Platform;
using Silk.NET.GLFW;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The clipboard of the system, which Windows Presentation Foundation in the same process uses too. Where only GLFW
/// reaches it, other programs get text; everything else stays available to this process.
/// </summary>
public sealed class ProGpuClipboardService : ILibreClipboardService
{
    private readonly ProGpuDispatcher _dispatcher;

    public ProGpuClipboardService(ProGpuDispatcher dispatcher)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        if (string.Equals(Environment.GetEnvironmentVariable("PROGPU_WPF_LINUX_WINDOWING"), "x11", StringComparison.OrdinalIgnoreCase))
        {
            ClipboardHost.UseX11Windows();
        }

        ClipboardHost.UseText(CreateText(ReadGlfwText, WriteGlfwText));
    }

    public bool IsSupported => true;

    public void Clear() => ClipboardHost.Clear();

    public ILibreDataTransfer? GetData() => ClipboardHost.Get() switch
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

        ClipboardHost.Set(data, values);
    }

    // GLFW belongs to the thread of the windows.
    internal TextClipboard CreateText(Func<string?> read, Action<string> write)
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
        // The clipboard can be used before the first window.
        SourceWindowFactory.EnsureSilkPlatformsRegistered();
        return GlfwProvider.GLFW.Value.GetClipboardString(window: null);
    }

    private static unsafe void WriteGlfwText(string text)
    {
        SourceWindowFactory.EnsureSilkPlatformsRegistered();
        GlfwProvider.GLFW.Value.SetClipboardString(window: null, text);
    }

    private sealed class SystemDataTransfer(ClipboardData data) : ILibreDataTransfer
    {
        private static readonly string[] s_imageFormats =
            ["Bitmap", "PNG", "System.Drawing.Bitmap", "System.Windows.Media.Imaging.BitmapSource"];

        public IReadOnlyList<string> Formats => data.Formats;

        public bool Contains(string format, bool autoConvert)
            => data.Formats.Contains(format, StringComparer.Ordinal)
                // An image has several names; the clipboard gives it under each of them.
                || (s_imageFormats.Contains(format) && data.Formats.Any(s_imageFormats.Contains));

        public object? GetData(string format, bool autoConvert)
            => Contains(format, autoConvert) ? data.Read(format) : null;
    }
}
