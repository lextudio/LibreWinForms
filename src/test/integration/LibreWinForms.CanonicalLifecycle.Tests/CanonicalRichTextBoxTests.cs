// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Rich text is laid out by the native paragraph engine.
#if LIBREWINFORMS_TEST_NATIVE_EDIT_RUNTIME
using System.Drawing;
using System.Numerics;
using System.Text;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using ProGPU.Scene;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableRichTextBoxKeepsContentSetBeforeItsHandle()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        UseHeadlessPlatform(autoCloseWindows: false);
        using RichTextBox editor = new() { Text = "one\r\ntwo", ForeColor = Color.Red };
        editor.IsHandleCreated.Should().BeFalse();
        editor.Select(1, 2);
        editor.Rtf.Should().StartWith(@"{\rtf1").And.Contain(@"\red255\green0\blue0");
        editor.Text.Should().Be("one\ntwo");
        editor.Lines.Should().Equal("one", "two");
        editor.TextLength.Should().Be(7);
        editor.SelectedText.Should().Be("ne");
        editor.SelectionColor.ToArgb().Should().Be(Color.Red.ToArgb());
        editor.Modified.Should().BeFalse();
        editor.CanUndo.Should().BeFalse();
    }

    [Fact]
    public void PortableRichTextBoxFormatsSelectionsThroughPublicProperties()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        UseHeadlessPlatform(autoCloseWindows: false);
        using Font baseFont = new(FontFamily.GenericSansSerif, 10f);
        using Font bold = new(baseFont, FontStyle.Bold | FontStyle.Underline);
        using RichTextBox editor = new() { Font = baseFont, Text = "plain strong\nlast", BulletIndent = 20 };
        editor.Select(6, 6);
        editor.SelectionFont = bold;
        editor.SelectionColor = Color.Blue;
        editor.SelectionBackColor = Color.Yellow;
        editor.SelectionCharOffset = 4;
        editor.SelectionProtected = true;
        editor.SelectionAlignment = HorizontalAlignment.Center;
        editor.SelectionBullet = true;
        editor.SelectionIndent = 30;
        editor.SelectionRightIndent = 15;
        editor.SelectionTabs = [40, 80];

        editor.SelectionFont!.Bold.Should().BeTrue();
        editor.SelectionFont.Underline.Should().BeTrue();
        editor.SelectionFont.SizeInPoints.Should().Be(10f);
        editor.SelectionColor.ToArgb().Should().Be(Color.Blue.ToArgb());
        editor.SelectionBackColor.ToArgb().Should().Be(Color.Yellow.ToArgb());
        editor.SelectionCharOffset.Should().Be(4);
        editor.SelectionProtected.Should().BeTrue();
        editor.SelectionAlignment.Should().Be(HorizontalAlignment.Center);
        editor.SelectionBullet.Should().BeTrue();
        editor.SelectionHangingIndent.Should().Be(20);
        editor.SelectionIndent.Should().Be(30);
        editor.SelectionRightIndent.Should().Be(15);
        editor.SelectionTabs.Should().Equal(40, 80);

        editor.SelectionBackColor = Color.Empty;
        editor.SelectionBackColor.Should().Be(editor.BackColor);
        editor.Select(0, 12);
        editor.SelectionColor.Should().Be(Color.Empty, "the range mixes two colors");
        editor.Select(14, 1);
        editor.SelectionBullet.Should().BeFalse();
        editor.SelectionAlignment.Should().Be(HorizontalAlignment.Left);
        editor.Font.Should().Be(baseFont);
    }

    [Fact]
    public void PortableRichTextBoxAppliesColorChosenAtTheCaretToAppendedText()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        UseHeadlessPlatform(autoCloseWindows: false);
        using RichTextBox editor = new();
        foreach ((string text, Color color) in new[] { ("error\n", Color.Red), ("fine\n", Color.Green) })
        {
            editor.SelectionStart = editor.TextLength;
            editor.SelectionLength = 0;
            editor.SelectionColor = color;
            editor.SelectionColor.ToArgb().Should().Be(color.ToArgb());
            editor.AppendText(text);
        }

        editor.Text.Should().Be("error\nfine\n");
        editor.Select(0, 5);
        editor.SelectionColor.ToArgb().Should().Be(Color.Red.ToArgb());
        editor.Select(6, 4);
        editor.SelectionColor.ToArgb().Should().Be(Color.Green.ToArgb());
    }

    [Fact]
    public void PortableRichTextBoxRoundTripsRtfAndFiles()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        UseHeadlessPlatform(autoCloseWindows: false);
        using RichTextBox source = new() { Text = "naïve 中文 🙂\nsecond" };
        source.Select(0, 5);
        source.SelectionColor = Color.Red;
        source.Select(source.TextLength, 0);
        source.SelectionAlignment = HorizontalAlignment.Right;
        string rtf = source.Rtf!;

        using RichTextBox target = new();
        int changes = 0;
        target.TextChanged += (_, _) => changes++;
        target.Rtf = rtf;
        changes.Should().Be(1);
        target.Text.Should().Be(source.Text);
        target.Rtf.Should().Be(rtf, "loading and writing again must not add or lose anything");
        target.Select(1, 1);
        target.SelectionColor.ToArgb().Should().Be(Color.Red.ToArgb());
        target.Select(target.TextLength, 0);
        target.SelectionAlignment.Should().Be(HorizontalAlignment.Right);

        foreach (RichTextBoxStreamType type in new[] { RichTextBoxStreamType.RichText, RichTextBoxStreamType.PlainText, RichTextBoxStreamType.UnicodePlainText })
        {
            using MemoryStream stream = new();
            source.SaveFile(stream, type);
            stream.Position = 0;
            target.Clear();
            target.LoadFile(stream, type);
            target.Text.Should().Be(source.Text, "{0} must keep the text", type);
        }

        // Bytes outside ASCII are in the code page that the document names.
        using MemoryStream legacy = new([.. Encoding.ASCII.GetBytes(@"{\rtf1\ansi\ansicpg936 "), 0xD6, 0xD0, 0xCE, 0xC4, (byte)'}']);
        target.LoadFile(legacy, RichTextBoxStreamType.RichText);
        target.Text.Should().Be("中文");

        target.Select(0, 1);
        target.SelectedRtf = @"{\rtf1 {\b x}y}";
        target.Text.Should().Be("xy文");
        target.Select(0, 1);
        target.SelectionFont!.Bold.Should().BeTrue();
        Action invalid = () => target.Rtf = "not rich text";
        invalid.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void PortableRichTextBoxFindsText()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        UseHeadlessPlatform(autoCloseWindows: false);
        using RichTextBox editor = new() { Text = "cat concat Cat" };
        editor.Find("cat").Should().Be(0);
        editor.SelectedText.Should().Be("cat");
        editor.Find("cat", 1, RichTextBoxFinds.None).Should().Be(7);
        editor.Find("cat", 1, RichTextBoxFinds.WholeWord).Should().Be(11);
        editor.Find("Cat", 0, RichTextBoxFinds.MatchCase).Should().Be(11);
        editor.Find("cat", 0, 11, RichTextBoxFinds.Reverse).Should().Be(7);
        editor.Find("dog").Should().Be(-1);
        editor.Find(['o', 'n']).Should().Be(5);
    }

    [Fact]
    public void PortableRichTextBoxEditsWithTheKeyboard() => RunRichTextEditor((platform, _, editor) =>
    {
        List<string> changes = [];
        int selections = 0;
        editor.TextChanged += (_, _) => changes.Add(editor.Text);
        editor.SelectionChanged += (_, _) => selections++;
        editor.Type("abc");
        editor.Press(LibreKey.Enter);
        editor.Type("de");
        editor.Text.Should().Be("abc\nde");
        changes.Should().HaveCount(6);
        selections.Should().Be(6);
        editor.UndoActionName.Should().NotBeEmpty();

        editor.Press(LibreKey.Up);
        editor.SelectionStart.Should().Be(2);
        editor.Press(LibreKey.End);
        editor.SelectionStart.Should().Be(3);
        editor.Press(LibreKey.Delete);
        editor.Text.Should().Be("abcde");
        editor.Press(LibreKey.Backspace);
        editor.Text.Should().Be("abde");
        editor.Press(LibreKey.Left, LibreInputModifiers.Shift);
        editor.SelectedText.Should().Be("b");
        editor.Type("X");
        editor.Text.Should().Be("aXde");

        while (editor.CanUndo) editor.Undo();
        editor.Text.Should().BeEmpty();
        while (editor.CanRedo) editor.Redo();
        editor.Text.Should().Be("aXde");
        editor.Press(LibreKey.A, LibreInputModifiers.Control);
        editor.SelectedText.Should().Be("aXde");

        editor.ReadOnly = true;
        editor.Type("no");
        editor.Press(LibreKey.Delete);
        editor.Text.Should().Be("aXde");
        editor.ReadOnly = false;
        editor.MaxLength = 5;
        editor.Select(4, 0);
        editor.Type("12");
        editor.Text.Should().Be("aXde1");
        editor.Select(4, 1);
        platform.SendInput(LibreInputEventKind.TextInput, text: "\U0001F642");
        editor.Text.Should().Be("aXde1", "there is no room for a surrogate pair");
        editor.MaxLength = 6;
        platform.SendInput(LibreInputEventKind.TextInput, text: "\U0001F642");
        editor.Text.Should().Be("aXde\U0001F642");
        editor.Undo();
        editor.Text.Should().Be("aXde1");
        editor.Select(0, 2);
        editor.SelectionProtected = true;
        int refused = 0;
        editor.Protected += (_, _) => refused++;
        editor.Press(LibreKey.Delete);
        editor.Text.Should().Be("aXde1");
        refused.Should().Be(1);
    });

    [Fact]
    public void PortableRichTextBoxKeepsFormatsOnTheClipboard() => RunRichTextEditor((platform, _, editor) =>
    {
        editor.Text = "red plain";
        editor.Select(0, 3);
        editor.SelectionColor = Color.Red;
        editor.Copy();
        Clipboard.GetText().Should().Be("red");
        Clipboard.ContainsText(TextDataFormat.Rtf).Should().BeTrue();
        editor.Select(9, 0);
        editor.CanPaste(DataFormats.GetFormat(DataFormats.Rtf)).Should().BeTrue();
        editor.Paste();
        editor.Text.Should().Be("red plainred");
        editor.SelectionStart.Should().Be(12);
        editor.Select(9, 3);
        editor.SelectionColor.ToArgb().Should().Be(Color.Red.ToArgb());
        editor.Paste(DataFormats.GetFormat(DataFormats.UnicodeText));
        editor.Select(0, 4);
        editor.Cut();
        editor.Text.Should().Be("plainred");
        editor.Undo();
        editor.Text.Should().Be("red plainred");
    });

    [Fact]
    public void PortableRichTextBoxPaintsRunsSelectionAndCaret() => RunRichTextEditor((platform, _, editor) =>
    {
        editor.Text = "red plain";
        editor.Select(0, 3);
        editor.SelectionColor = Color.Red;
        editor.Select(9, 0);
        List<RenderCommand> commands = [.. editor.Record().Commands];
        List<RenderCommand> text = commands.FindAll(static c => c.Type == RenderCommandType.DrawGlyphRun);
        text.Sum(static c => c.GlyphIndices!.Length).Should().Be(9);
        text.Should().HaveCount(2, "each color is its own run");
        commands.Count(static c => c.Type == RenderCommandType.DrawRect).Should().Be(1, "only the caret is filled");
        Point end = editor.GetPositionFromCharIndex(9);
        commands.Single(static c => c.Type == RenderCommandType.DrawRect).Rect.X.Should().BeApproximately(end.X, 1f);

        editor.SelectAll();
        commands = [.. editor.Record().Commands];
        commands.Count(static c => c.Type == RenderCommandType.DrawGlyphRun).Should().Be(4, "selected text is drawn over");
        commands.Count(static c => c.Type == RenderCommandType.DrawRect).Should().Be(1, "only the selection is filled");
    });

    [Fact]
    public void PortableRichTextBoxSelectsWithThePointer() => RunRichTextEditor((platform, _, editor) =>
    {
        editor.Text = "alpha beta\ngamma";
        editor.Record();
        Point At(int index) => editor.GetPositionFromCharIndex(index) + new Size(1, 4);
        editor.Pointer(LibreInputEventKind.PointerDown, At(2));
        editor.SelectionStart.Should().Be(2);
        editor.Pointer(LibreInputEventKind.PointerMove, At(13));
        editor.SelectedText.Should().Be("pha beta\nga");
        editor.Pointer(LibreInputEventKind.PointerUp, At(13));
        editor.Pointer(LibreInputEventKind.PointerMove, At(0));
        editor.SelectedText.Should().Be("pha beta\nga", "the button is up");
        editor.GetCharIndexFromPosition(At(7)).Should().Be(7);
        editor.GetLineFromCharIndex(12).Should().Be(1);
        editor.GetFirstCharIndexFromLine(1).Should().Be(11);
        editor.GetFirstCharIndexFromLine(2).Should().Be(-1);
    });

    [Fact]
    public void PortableRichTextBoxScrollsItsOwnContent() => RunRichTextEditor((platform, _, editor) =>
    {
        int scrolls = 0;
        editor.VScroll += (_, _) => scrolls++;
        editor.Text = string.Join('\n', Enumerable.Range(0, 100).Select(static i => $"line {i}"));
        editor.Select(0, 0);
        int top = editor.GetPositionFromCharIndex(0).Y;
        top.Should().BeInRange(0, 2);
        editor.Wheel(-120);
        editor.GetPositionFromCharIndex(0).Y.Should().BeLessThan(top);
        scrolls.Should().Be(1);
        editor.Press(LibreKey.End, LibreInputModifiers.Control);
        editor.GetPositionFromCharIndex(editor.TextLength).Y.Should().BeInRange(0, editor.ClientSize.Height);
        editor.Press(LibreKey.PageUp);
        editor.GetLineFromCharIndex(editor.SelectionStart).Should().BeInRange(90, 98);

        // The thumb is below the arrow at the top of the bar once the content is back at its start.
        editor.Press(LibreKey.Home, LibreInputModifiers.Control);
        editor.GetPositionFromCharIndex(0).Y.Should().Be(top);
        int bar = editor.ClientSize.Width - 3;
        editor.Pointer(LibreInputEventKind.PointerDown, new Point(bar, SystemInformation.VerticalScrollBarWidth + 4));
        editor.Pointer(LibreInputEventKind.PointerMove, new Point(bar, editor.ClientSize.Height + 50));
        editor.Pointer(LibreInputEventKind.PointerUp, new Point(bar, editor.ClientSize.Height + 50));
        editor.SelectionStart.Should().Be(0);
        editor.GetPositionFromCharIndex(editor.TextLength).Y.Should().BeInRange(0, editor.ClientSize.Height);
    });

    [Fact]
    public void PortableRichTextBoxZoomsWrapsAndReportsItsContentSize() => RunRichTextEditor((platform, _, editor) =>
    {
        List<int> heights = [];
        editor.ContentsResized += (_, e) => heights.Add(e.NewRectangle.Height);
        editor.Text = string.Join(' ', Enumerable.Repeat("word", 30));
        int lines = editor.GetLineFromCharIndex(editor.TextLength) + 1;
        lines.Should().BeGreaterThan(1);
        editor.ZoomFactor = 2f;
        editor.ZoomFactor.Should().Be(2f);
        editor.GetLineFromCharIndex(editor.TextLength).Should().BeGreaterThanOrEqualTo(lines);
        heights.Should().HaveCount(2);
        heights[1].Should().BeGreaterThan(heights[0]);
        editor.SelectionFont!.SizeInPoints.Should().Be(editor.Font.SizeInPoints, "zoom does not change formats");

        editor.Select(5, 4);
        editor.SelectionColor = Color.Red;
        editor.WordWrap = false;
        editor.GetLineFromCharIndex(editor.TextLength).Should().Be(0);
        editor.SelectionColor.ToArgb().Should().Be(Color.Red.ToArgb(), "a new window keeps formats and selection");
        editor.RightMargin = 60;
        editor.GetLineFromCharIndex(editor.TextLength).Should().BeGreaterThan(5);
    });

    private static void RunRichTextEditor(Action<HeadlessPlatform, Form, RichTextEditor> action,
        [System.Runtime.CompilerServices.CallerMemberName] string method = "")
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true, method: method)) return;
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        platform.BorderSizeValue = new(1, 1);
        using Form owner = new() { ShowIcon = false, AutoScaleMode = AutoScaleMode.None };
        using RichTextEditor editor = new(platform, owner) { Bounds = new(8, 8, 240, 80) };
        owner.Controls.Add(editor);
        owner.Shown += (_, _) => platform.Post(() =>
        {
            try
            {
                platform.SendFormInput(owner, LibreInputEventKind.FocusGained);
                editor.Focus().Should().BeTrue();
                action(platform, owner, editor);
            }
            finally { owner.Close(); }
        });
        Application.Run(owner);
    }

    private sealed class RichTextEditor(HeadlessPlatform platform, Form owner) : RichTextBox
    {
        internal DrawingContext Record()
        {
            DrawingContext context = new();
            using Graphics graphics = Graphics.FromProGpuDrawingContext(context, new(0, 0, Width, Height), Matrix4x4.Identity, 96, 96);
            OnPaint(new PaintEventArgs(graphics, ClientRectangle));
            return context;
        }

        internal void Type(string text)
        {
            foreach (char character in text) platform.SendInput(LibreInputEventKind.TextInput, text: character.ToString());
        }

        internal void Press(LibreKey key, LibreInputModifiers modifiers = LibreInputModifiers.None)
        {
            platform.SendInput(LibreInputEventKind.KeyDown, modifiers: modifiers, key: key);
            platform.SendInput(LibreInputEventKind.KeyUp, modifiers: modifiers, key: key);
        }

        internal void Wheel(int delta) => OnMouseWheel(new MouseEventArgs(MouseButtons.None, 0, 5, 5, delta));

        internal void Pointer(LibreInputEventKind kind, Point point)
        {
            Point position = owner.PointToClient(PointToScreen(point));
            platform.SendControlInput(owner, new(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null,
                new(position.X, position.Y), default, LibrePointerButton.Primary));
        }
    }
}
#endif
