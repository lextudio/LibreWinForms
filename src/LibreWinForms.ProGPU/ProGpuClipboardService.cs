// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using LeXtudio.UI.Hosting;
using LibreWinForms.Platform;

namespace LibreWinForms.ProGPU;

/// <summary>
/// The clipboard of the system, which Windows Presentation Foundation in the same process uses too.
/// </summary>
public sealed class ProGpuClipboardService : ILibreClipboardService
{
    public ProGpuClipboardService()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("PROGPU_WPF_LINUX_WINDOWING"), "x11", StringComparison.OrdinalIgnoreCase))
        {
            ClipboardHost.UseX11Windows();
        }
    }

    public bool IsSupported => true;

    public void Clear() => ClipboardHost.Clear();

    public ILibreDataTransfer? GetData() => ClipboardHost.Get() switch
    {
        null => null,
        { } data => ToTransfer(data),
    };

    internal static ILibreDataTransfer ToTransfer(ClipboardData data) => data.Source as ILibreDataTransfer ?? new SystemDataTransfer(data);

    public void SetData(ILibreDataTransfer data, bool persist, int retryTimes, int retryDelay)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentOutOfRangeException.ThrowIfNegative(retryTimes);
        ArgumentOutOfRangeException.ThrowIfNegative(retryDelay);
        ClipboardHost.Set(data, ReadAll(data));
    }

    internal static List<KeyValuePair<string, object>> ReadAll(ILibreDataTransfer data)
    {
        List<KeyValuePair<string, object>> values = [];
        foreach (string format in data.Formats)
        {
            if (data.GetData(format, autoConvert: false) is { } value)
            {
                values.Add(new(format, value));
            }
        }

        return values;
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
