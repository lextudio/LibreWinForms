// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LibreWinForms.Platform;

namespace LibreWinForms.ProGPU;

/// <summary>Copies a part of the Windows desktop with GDI, as Microsoft's Graphics.CopyFromScreen does.</summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsDesktopCaptureService : ILibreDesktopCaptureService
{
    private const uint SourceCopy = 0x00CC0020;

    /// <summary>The service of this system: only Windows lets a program read the desktop without asking the user.</summary>
    internal static ILibreDesktopCaptureService CreateDefault()
        => OperatingSystem.IsWindows() ? new WindowsDesktopCaptureService() : UnsupportedLibreDesktopCaptureService.Instance;

    public void Capture(LibreRectangle sourceRectangle, Span<byte> destinationRgba)
    {
        int width = sourceRectangle.Width;
        int height = sourceRectangle.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int length = checked(width * height * 4);
        if (destinationRgba.Length != length)
        {
            throw new ArgumentException("The destination does not have the size of the rectangle.", nameof(destinationRgba));
        }

        nint screen = 0, memory = 0, bitmap = 0, previous = 0;
        try
        {
            screen = Check(GetDC(0));
            memory = Check(CreateCompatibleDC(screen));
            // 32 bits, uncompressed; a negative height puts the first row at the top.
            BitmapInfoHeader header = new() { Size = sizeof(BitmapInfoHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            bitmap = Check(CreateDIBSection(memory, &header, 0, out byte* bits, 0, 0));
            previous = Check(SelectObject(memory, bitmap));
            if (!BitBlt(memory, 0, 0, width, height, screen, sourceRectangle.X, sourceRectangle.Y, SourceCopy))
            {
                throw new Win32Exception();
            }

            GdiFlush();
            CopyBgrToRgba(new ReadOnlySpan<byte>(bits, length), destinationRgba);
        }
        finally
        {
            if (previous != 0)
                SelectObject(memory, previous);
            if (bitmap != 0)
                DeleteObject(bitmap);
            if (memory != 0)
                DeleteDC(memory);
            if (screen != 0)
                ReleaseDC(0, screen);
        }

        static nint Check(nint handle) => handle != 0 ? handle : throw new Win32Exception();
    }

    /// <summary>GDI leaves the fourth byte undefined; the desktop is opaque.</summary>
    internal static void CopyBgrToRgba(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        for (int i = 0; i < source.Length; i += 4)
        {
            destination[i] = source[i + 2];
            destination[i + 1] = source[i + 1];
            destination[i + 2] = source[i];
            destination[i + 3] = byte.MaxValue;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ColorsUsed;
        public int ColorsImportant;
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint context);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial nint CreateCompatibleDC(nint context);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    private static partial nint CreateDIBSection(nint context, BitmapInfoHeader* info, uint usage, out byte* bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint context, nint value);

    [LibraryImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GdiFlush();

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint value);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint context);
}
