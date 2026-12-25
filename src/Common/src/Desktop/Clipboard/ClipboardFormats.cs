// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>Turns the clipboard formats of Windows into MIME types and back.</summary>
internal static class ClipboardFormats
{
    internal const string Text = "text/plain;charset=utf-8";
    internal const string Html = "text/html";
    internal const string Rtf = "text/rtf";
    internal const string Csv = "text/csv";
    internal const string Png = "image/png";
    internal const string Files = "text/uri-list";
    internal const string Wave = "audio/wav";

    // Formats of a program's own, which only another program of this framework asks for.
    internal const string OwnText = "application/x-openavalon-text;format=";
    internal const string OwnBytes = "application/x-openavalon-bytes;format=";

    private static readonly string[] s_textFormats = ["UnicodeText", "Text", "System.String", "OEMText"];
    private static readonly string[] s_imageFormats =
        ["Bitmap", "PNG", "System.Drawing.Bitmap", "System.Windows.Media.Imaging.BitmapSource"];

    private static readonly (string Format, string Type)[] s_others =
    [
        ("HTML Format", Html), ("Rich Text Format", Rtf), ("CSV", Csv), ("FileDrop", Files), ("WaveAudio", Wave),
    ];

    internal static bool IsImage(string format) => s_imageFormats.Contains(format, StringComparer.Ordinal);

    internal static ClipboardCopy CreateCopy(object? source, IEnumerable<KeyValuePair<string, object>> data)
    {
        var types = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach ((string format, object value) in data)
        {
            if (Encode(format, value) is { } encoded)
            {
                // The first of several names for the same thing is the one the program set itself.
                types.TryAdd(encoded.Type, encoded.Bytes);
            }
        }

        return new ClipboardCopy(source, types);
    }

    private static (string Type, byte[] Bytes)? Encode(string format, object value)
    {
        string? known = s_others.FirstOrDefault(other => other.Format == format).Type;
        return value switch
        {
            string text when s_textFormats.Contains(format, StringComparer.Ordinal) => (Text, EncodeText(text)),
            string html when known == Html => (Html, EncodeText(HtmlFromWindows(html))),
            string text when known is Rtf or Csv => (known, EncodeText(text)),
            string text when known is null && !IsImage(format) => (OwnText + Uri.EscapeDataString(format), EncodeText(text)),
            string[] files when known == Files => EncodeFiles(files) is { Length: > 0 } list ? (Files, list) : null,
            byte[] image when IsImage(format) => (Png, image),
            byte[] bytes when known is Rtf or Csv or Wave => (known, bytes),
            byte[] bytes when known is null => (OwnBytes + Uri.EscapeDataString(format), bytes),
            _ => null,
        };
    }

    internal static byte[] EncodeText(string text) => Encoding.UTF8.GetBytes(text);

    internal static string? DecodeText(byte[]? data) =>
        data is null ? null
        : data is [0xFF, 0xFE, ..] ? Encoding.Unicode.GetString(data, 2, data.Length - 2).TrimEnd('\0')
        : Encoding.UTF8.GetString(data).TrimEnd('\0').TrimStart('\uFEFF');

    /// <summary>The URIs of local files, as RFC 2483 lists them. A relative path has none.</summary>
    internal static byte[] EncodeFiles(IEnumerable<string?> files) =>
        EncodeText(string.Concat(files.OfType<string>().Where(Path.IsPathFullyQualified)
            .Select(static file => new Uri("file://" + Uri.EscapeDataString(file).Replace("%2F", "/")).AbsoluteUri + "\r\n")));

    internal static string[] DecodeFiles(byte[]? data)
    {
        var files = new List<string>();
        foreach (string line in (DecodeText(data) ?? string.Empty)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // The host in file://host/path names this computer.
            if (line[0] != '#' && Uri.TryCreate(line, UriKind.Absolute, out Uri? uri) && uri.IsFile)
            {
                files.Add(Uri.UnescapeDataString(uri.AbsolutePath));
            }
        }

        return [.. files];
    }

    private const string StartFragment = "<!--StartFragment-->";
    private const string EndFragment = "<!--EndFragment-->";

    /// <summary>The markup without the header that Windows' HTML Format begins with.</summary>
    internal static string HtmlFromWindows(string html)
    {
        if (!html.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
        {
            return html;
        }

        // The header counts bytes; it ends where the markup begins.
        int start = html.IndexOf('<');
        return start < 0 ? string.Empty : html[start..];
    }

    /// <summary>The markup with the header of Windows' HTML Format, whose offsets count UTF-8 bytes.</summary>
    internal static string HtmlToWindows(string html)
    {
        if (html.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
        {
            return html;
        }

        int fragment = html.IndexOf(StartFragment, StringComparison.Ordinal);
        int end = fragment < 0 ? -1 : html.IndexOf(EndFragment, fragment, StringComparison.Ordinal);
        if (end < 0)
        {
            int body = FindBody(html, out int bodyEnd);
            html = body < 0
                ? $"<html><body>{StartFragment}{html}{EndFragment}</body></html>"
                : string.Concat(html.AsSpan(0, body), StartFragment, html.AsSpan(body, bodyEnd - body), EndFragment) + html[bodyEnd..];
            fragment = html.IndexOf(StartFragment, StringComparison.Ordinal);
            end = html.LastIndexOf(EndFragment, StringComparison.Ordinal);
        }

        const string Header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        int offset = string.Format(CultureInfo.InvariantCulture, Header, 0, 0, 0, 0).Length;
        int startFragment = offset + Encoding.UTF8.GetByteCount(html.AsSpan(0, fragment + StartFragment.Length));
        int endFragment = offset + Encoding.UTF8.GetByteCount(html.AsSpan(0, end));
        return string.Format(CultureInfo.InvariantCulture, Header, offset, offset + Encoding.UTF8.GetByteCount(html), startFragment, endFragment) + html;
    }

    private static int FindBody(string html, out int end)
    {
        end = html.LastIndexOf("</body", StringComparison.OrdinalIgnoreCase);
        int tag = html.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
        int start = tag < 0 ? -1 : html.IndexOf('>', tag) + 1;
        return start > 0 && end >= start ? start : -1;
    }

    internal sealed class Contents(IClipboardContents contents) : DesktopClipboardData
    {
        private string[]? _formats;

        internal override object? Source => (contents as ClipboardCopy)?.Source;

        internal override IReadOnlyList<string> Formats => _formats ??= [.. List()];

        private IEnumerable<string> List()
        {
            IReadOnlyCollection<string> types = contents.Types;
            if (types.Contains(Text))
            {
                foreach (string format in s_textFormats)
                {
                    yield return format;
                }
            }

            if (types.Contains(Png))
            {
                yield return s_imageFormats[0];
            }

            foreach ((string format, string type) in s_others)
            {
                if (types.Contains(type))
                {
                    yield return format;
                }
            }

            foreach (string type in types)
            {
                if (type.StartsWith(OwnText, StringComparison.Ordinal))
                {
                    yield return Uri.UnescapeDataString(type[OwnText.Length..]);
                }
                else if (type.StartsWith(OwnBytes, StringComparison.Ordinal))
                {
                    yield return Uri.UnescapeDataString(type[OwnBytes.Length..]);
                }
            }
        }

        internal override object? Read(string format)
        {
            if (s_textFormats.Contains(format, StringComparer.Ordinal))
            {
                return DecodeText(contents.Read(Text));
            }

            if (IsImage(format))
            {
                return contents.Read(Png);
            }

            string? known = s_others.FirstOrDefault(other => other.Format == format).Type;
            byte[]? data;
            switch (known)
            {
                case Html:
                    return DecodeText(contents.Read(Html)) is { } html ? HtmlToWindows(html) : null;
                case Files:
                    return DecodeFiles(contents.Read(Files)) is { Length: > 0 } files ? files : null;
                case Wave:
                    return contents.Read(Wave);
                case null:
                    data = contents.Read(OwnText + Uri.EscapeDataString(format));
                    return data is not null ? Encoding.UTF8.GetString(data) : contents.Read(OwnBytes + Uri.EscapeDataString(format));
                default:
                    return DecodeText(contents.Read(known));
            }
        }
    }
}
