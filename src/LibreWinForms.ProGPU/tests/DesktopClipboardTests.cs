// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Text;
using FluentAssertions;
using OpenAvalon.Desktop;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public sealed partial class DesktopClipboardTests
{
    private static readonly byte[] s_png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    [Fact]
    public void ReadWindowsText_LeavesTheClipboardToOthers()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // A number for private use, so without text.
        PutOnWindowsClipboard(format: 0x0200, "picture");
        ProGpuClipboardService.ReadWindowsText().Should().BeNull();
        CanAnotherThreadOpenTheClipboard().Should().BeTrue();

        PutOnWindowsClipboard(format: 13, "text");
        ProGpuClipboardService.ReadWindowsText().Should().Be("text");
        CanAnotherThreadOpenTheClipboard().Should().BeTrue();
    }

    private static void PutOnWindowsClipboard(uint format, string text)
    {
        OpenWindowsClipboard().Should().BeTrue();
        try
        {
            EmptyClipboard().Should().BeTrue();
            SetClipboardData(format, Marshal.StringToHGlobalUni(text)).Should().NotBe(0);
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static bool CanAnotherThreadOpenTheClipboard()
    {
        bool opened = false;
        Thread other = new(() =>
        {
            opened = OpenWindowsClipboard();
            if (opened)
            {
                CloseClipboard();
            }
        });
        other.Start();
        other.Join();
        return opened;
    }

    // The clipboard history of Windows opens it for a moment after every change.
    private static bool OpenWindowsClipboard()
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            if (OpenClipboard(0))
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return false;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint newOwner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial nint SetClipboardData(uint format, nint memory);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [Fact]
    public void Get_GivesTheSourceOnlyWhileItIsOnTheClipboard()
    {
        FakeClipboard system = new();
        object source = new();
        DesktopClipboard.Set(Copy(source, ("UnicodeText", "mine")), [system]);

        DesktopClipboard.Get([system])!.Source.Should().BeSameAs(source);

        // Another program copies the very same text.
        system.Contents = Copy(null, ("UnicodeText", "mine"));

        DesktopClipboardData other = DesktopClipboard.Get([system])!;
        other.Source.Should().BeNull();
        other.Read("UnicodeText").Should().Be("mine");
    }

    [Fact]
    public void Set_WithoutAnyPartOthersUnderstandIsStillACopy()
    {
        FakeClipboard system = new();
        object source = new();

        DesktopClipboard.Set(Copy(source, ("Mine", new object())), [system]);

        DesktopClipboard.Get([system])!.Source.Should().BeSameAs(source);
        DesktopClipboard.Set(Copy(null), [system]);
        DesktopClipboard.Get([system]).Should().BeNull();
    }

    [Fact]
    public void Set_ThatTheSystemDoesNotTakeLastsUntilSomethingElseIsCopied()
    {
        FakeClipboard system = new() { Contents = Copy(null, ("UnicodeText", "before")), Takes = false };
        object source = new();

        DesktopClipboard.Set(Copy(source, ("UnicodeText", "mine")), [system]);
        DesktopClipboard.Get([system])!.Source.Should().BeSameAs(source);

        system.Contents = Copy(null, ("UnicodeText", "after"));
        DesktopClipboard.Get([system])!.Read("Text").Should().Be("after");

        system.Contents = null;
        DesktopClipboard.Get([system]).Should().BeNull();
    }

    [Fact]
    public void Formats_ComeBackUnderTheNamesOfWindows()
    {
        string[] files = ["/tmp/a b.txt", "/tmp/50%/ü#1.txt"];
        ClipboardFormats.Contents contents = new(Copy(
            null,
            ("UnicodeText", "text"), ("Text", "second"), ("System.Drawing.Bitmap", s_png), ("FileDrop", files),
            ("Rich Text Format", @"{\rtf1 a}"), ("CSV", "a,b"), ("My text", "own"), ("My/bytes;x", new byte[] { 1, 2 }),
            ("My object", new object())));

        contents.Formats.Should().BeEquivalentTo(
            "UnicodeText", "Text", "System.String", "OEMText", "Bitmap", "FileDrop", "Rich Text Format", "CSV", "My text", "My/bytes;x");
        contents.Read("Text").Should().Be("text");
        contents.Read("Bitmap").Should().BeEquivalentTo(s_png);
        contents.Read("FileDrop").Should().BeEquivalentTo(files);
        contents.Read("Rich Text Format").Should().Be(@"{\rtf1 a}");
        contents.Read("My text").Should().Be("own");
        contents.Read("My/bytes;x").Should().BeEquivalentTo(new byte[] { 1, 2 });
        contents.Read("My object").Should().BeNull();
    }

    [Theory]
    [InlineData("<b>größer</b>")]
    [InlineData("<html><body class='x'><b>größer</b></body></html>")]
    [InlineData("<html><body><!--StartFragment--><b>größer</b><!--EndFragment--></body></html>")]
    public void Html_GetsAHeaderWhoseOffsetsCountBytes(string html)
    {
        string windows = ClipboardFormats.HtmlToWindows(html);

        byte[] bytes = Encoding.UTF8.GetBytes(windows);
        int start = Offset("StartFragment:");
        Encoding.UTF8.GetString(bytes, start, Offset("EndFragment:") - start).Should().Be("<b>größer</b>");
        Encoding.UTF8.GetString(bytes, Offset("StartHTML:"), 5).Should().Be("<html");
        Offset("EndHTML:").Should().Be(bytes.Length);
        ClipboardFormats.HtmlToWindows(windows).Should().Be(windows);
        ClipboardFormats.HtmlFromWindows(windows).Should().StartWith("<html").And.Contain("<b>größer</b>");

        int Offset(string name) => int.Parse(windows.AsSpan(windows.IndexOf(name, StringComparison.Ordinal) + name.Length, 10));
    }

    [Fact]
    public void Files_OfOtherProgramsAreRead()
    {
        ClipboardFormats.DecodeFiles("# a comment\r\nfile:///tmp/a%20b\r\nfile://host/tmp/c\nhttps://example.com/d\n"u8.ToArray())
            .Should().Equal("/tmp/a b", "/tmp/c");
    }

    [Fact]
    public void MacOs_KeepsEveryFormatAndNoticesTheCopyOfAnother()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        // A pasteboard of the test's own, not the one of the user.
        string name = "openavalon-test-" + Guid.NewGuid();
        MacOsClipboard mine = new(name);
        MacOsClipboard another = new(name);
        object source = new();
        string[] files = ["/tmp/a b.txt", "/tmp/c.txt"];
        ClipboardCopy copy = Copy(
            source, ("UnicodeText", "grüße"), ("HTML Format", "<b>a</b>"), ("Bitmap", s_png), ("Mine", "own"), ("FileDrop", files));

        mine.TrySet(copy).Should().BeTrue();

        mine.TryGet(out IClipboardContents? own).Should().BeTrue();
        own.Should().BeSameAs(copy);
        another.TryGet(out IClipboardContents? seen).Should().BeTrue();
        ClipboardFormats.Contents contents = new(seen!);
        contents.Source.Should().BeNull();
        contents.Read("UnicodeText").Should().Be("grüße");
        ((string)contents.Read("HTML Format")!).Should().Contain("<!--StartFragment--><b>a</b><!--EndFragment-->");
        contents.Read("Bitmap").Should().BeEquivalentTo(s_png);
        contents.Read("Mine").Should().Be("own");
        contents.Read("FileDrop").Should().BeEquivalentTo(files);

        another.TrySet(Copy(null, ("UnicodeText", "newer"))).Should().BeTrue();
        mine.TryGet(out IClipboardContents? newer).Should().BeTrue();
        newer.Should().NotBeSameAs(copy);
        new ClipboardFormats.Contents(newer!).Read("UnicodeText").Should().Be("newer");
    }

    [Fact]
    public void X11_KeepsEveryFormatAndNoticesTheCopyOfAnother()
    {
        X11Clipboard mine = new();
        X11Clipboard another = new();
        if (!OperatingSystem.IsLinux() || !mine.TryGet(out _))
        {
            return;
        }

        object source = new();
        // Larger than one part, so it goes in several.
        byte[] large = [.. Enumerable.Range(0, 1_000_003).Select(static index => (byte)(index % 251))];
        ClipboardCopy copy = Copy(source, ("UnicodeText", "grüße"), ("HTML Format", "<b>a</b>"), ("Bitmap", s_png), ("Large", large));

        mine.TrySet(copy).Should().BeTrue();

        mine.TryGet(out IClipboardContents? own).Should().BeTrue();
        own.Should().BeSameAs(copy);
        another.TryGet(out IClipboardContents? seen).Should().BeTrue();
        ClipboardFormats.Contents contents = new(seen!);
        contents.Read("UnicodeText").Should().Be("grüße");
        contents.Read("Bitmap").Should().BeEquivalentTo(s_png);
        ((byte[])contents.Read("Large")!).AsSpan().SequenceEqual(large).Should().BeTrue();

        another.TrySet(Copy(null, ("UnicodeText", "newer"))).Should().BeTrue();
        mine.TryGet(out IClipboardContents? newer).Should().BeTrue();
        new ClipboardFormats.Contents(newer!).Read("UnicodeText").Should().Be("newer");
        // What was there before cannot be read any more, and is not mistaken for the new contents.
        contents.Read("UnicodeText").Should().NotBe("newer");
    }

    private static ClipboardCopy Copy(object? source, params (string Format, object Value)[] data)
        => ClipboardFormats.CreateCopy(source, data.Select(static entry => KeyValuePair.Create(entry.Format, entry.Value)));

    private sealed class FakeClipboard : ISystemClipboard
    {
        internal IClipboardContents? Contents { get; set; }

        internal bool Takes { get; init; } = true;

        public bool TrySet(ClipboardCopy copy)
        {
            if (Takes)
            {
                Contents = copy;
            }

            return Takes;
        }

        public bool TryGet(out IClipboardContents? contents)
        {
            contents = Contents;
            return true;
        }
    }
}
