// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LibreWinForms.Platform;
using OpenAvalon.Desktop;
using Silk.NET.GLFW;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The clipboard of the system, which Windows Presentation Foundation in the same process uses too. Where only GLFW
/// reaches it, other programs get text; everything else stays available to this process.
/// </summary>
public sealed class ProGpuClipboardService : ILibreClipboardService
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
        // The clipboard can be used before the first window.
        SourceWindowFactory.EnsureSilkPlatformsRegistered();
        return GlfwProvider.GLFW.Value.GetClipboardString(window: null);
    }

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
