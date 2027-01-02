using System.Numerics;
using System.Text;
using ProGPU.Scene;
using ProGPU.SystemDrawing;
using ProGPU.Text;
using Xunit;

namespace System.Drawing.Tests;

/// <summary>A text laid out line by line answers as the same text in one layout.</summary>
public sealed class DrawingTextParagraphsTests
{
    private static readonly string[] s_pieces =
    [
        "a", "W", "i", " ", "  ", "word ", "\r\n", "\n", "\r", "\r\n\r\n", "\t", "é", "e\u0301", "中文", "\U0001F469\u200D\U0001F4BB",
        "\u05D0\u05D1 ", "fi", ".",
    ];

    [Theory]
    [InlineData(1, true)] [InlineData(2, true)] [InlineData(3, true)]
    [InlineData(4, false)] [InlineData(5, false)] [InlineData(6, false)]
    public void RandomEditsAnswerAsOneLayout(int seed, bool wrap)
    {
        var random = new Random(seed);
        using Graphics graphics = Graphics.FromProGpuDrawingContext(new DrawingContext());
        using var font = new Font(FontFamily.GenericSansSerif, 11, GraphicsUnit.Pixel);
        using StringFormat format = MakeFormat(wrap);
        var size = new SizeF(60, 200);
        var text = new StringBuilder("one\r\ntwo\r\n\r\nthree four five six");
        int split = 0;
        for (int edit = 0; edit < 120; edit++)
        {
            int at = random.Next(text.Length + 1);
            if (random.Next(3) == 0) text.Remove(at, Math.Min(random.Next(6), text.Length - at));
            else text.Insert(at, s_pieces[random.Next(s_pieces.Length)]);
            string source = text.ToString();
            DrawingTextLayout actual = graphics.CreateRetainedTextLayout(source, font, size, format);
            DrawingTextLayout expected = graphics.CreateRetainedTextLayout(source, font, size, format, splitLines: false);
            if (actual.Paragraphs is null) continue;
            split++;
            AssertSame(expected, actual, random);
        }

        Assert.True(split > 60);
    }

    [Fact]
    public void AnEditKeepsTheOtherLinesAndOtherTextKeepsItsOwn()
    {
        using Graphics graphics = Graphics.FromProGpuDrawingContext(new DrawingContext());
        using var font = new Font(FontFamily.GenericSansSerif, 11, GraphicsUnit.Pixel);
        using StringFormat format = MakeFormat(wrap: false);
        DrawingTextLayout[] Lines(string text, out DrawingTextLayout owner)
        {
            owner = graphics.CreateRetainedTextLayout(text, font, new SizeF(300, 100), format);
            return owner.Paragraphs!.GetLines(0, 10000).Select(static line => line.Line).ToArray();
        }

        DrawingTextLayout[] first = Lines("a\r\nb\r\nc", out DrawingTextLayout one);
        DrawingTextLayout[] other = Lines("x\r\ny", out DrawingTextLayout two);
        DrawingTextLayout[] second = Lines("a\r\nb1\r\nnew\r\nc", out DrawingTextLayout three);
        Assert.Same(first[0], second[0]);
        Assert.NotSame(first[1], second[1]);
        Assert.Same(first[2], second[3]);
        Assert.Same(other[1], Lines("x!\r\ny", out DrawingTextLayout four)[1]);

        // A font of another size shares nothing.
        using var larger = new Font(FontFamily.GenericSansSerif, 13, GraphicsUnit.Pixel);
        DrawingTextLayout big = graphics.CreateRetainedTextLayout("a\r\nb", larger, new SizeF(300, 100), format);
        Assert.NotSame(second[0], big.Paragraphs!.GetLines(0, 1).First().Line);
        GC.KeepAlive((one, two, three, four));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void TheSameGlyphsAreDrawnAndNoneFarOutsideTheBitmap(bool small)
    {
        using var font = new Font(FontFamily.GenericSansSerif, 11, GraphicsUnit.Pixel);
        using StringFormat format = MakeFormat(wrap: false);
        string text = string.Join("\r\n", Enumerable.Range(0, 60).Select(static i => $"line {i}"));
        List<(Vector2 At, ushort Glyph)> Draw(bool split)
        {
            var context = new DrawingContext();
            using Bitmap? bitmap = small ? new Bitmap(300, 50) : null;
            using var graphics = new Graphics(context, bitmap);
            using var brush = new SolidBrush(Color.Black);
            graphics.CreateRetainedTextLayout(text, font, new SizeF(300, 2000), format, splitLines: split)
                .Draw(graphics, brush, new PointF(3, -120));
            return context.Commands.Where(static c => c.Type == RenderCommandType.DrawGlyphRun).SelectMany(static c =>
                c.GlyphPositions!.Zip(c.GlyphIndices!, (at, glyph) => (c.Position + at, glyph))).ToList();
        }

        List<(Vector2 At, ushort Glyph)> expected = Draw(split: false), actual = Draw(split: true);
        if (small)
        {
            Assert.True(actual.Count < expected.Count / 2);
            expected = expected.Where(glyph => actual.Any(other => Vector2.Distance(other.At, glyph.At) < 0.01f)).ToList();
            Assert.True(actual.Min(static glyph => glyph.At.Y) < 0 && actual.Max(static glyph => glyph.At.Y) > 50);
        }

        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Glyph, actual[i].Glyph);
            Assert.True(Vector2.Distance(expected[i].At, actual[i].At) < 0.01f);
        }
    }

    [Fact]
    public void OtherAlignmentsKeepTheOneLayout()
    {
        using Graphics graphics = Graphics.FromProGpuDrawingContext(new DrawingContext());
        using var font = new Font(FontFamily.GenericSansSerif, 11, GraphicsUnit.Pixel);
        foreach (Action<StringFormat> change in new Action<StringFormat>[]
        {
            static format => format.Alignment = StringAlignment.Center,
            static format => format.LineAlignment = StringAlignment.Far,
            static format => format.FormatFlags |= StringFormatFlags.DirectionRightToLeft,
            static format => format.SetTabStops(0, [20]),
        })
        {
            using StringFormat format = MakeFormat(wrap: true);
            change(format);
            Assert.Null(graphics.CreateRetainedTextLayout("a\nb", font, new SizeF(100, 100), format).Paragraphs);
        }
    }

    private static StringFormat MakeFormat(bool wrap)
    {
        var format = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.None };
        format.FormatFlags &= ~StringFormatFlags.LineLimit;
        if (!wrap) format.FormatFlags |= StringFormatFlags.NoWrap;
        format.SetDigitSubstitution(0, StringDigitSubstitute.None);
        return format;
    }

    private static void AssertSame(DrawingTextLayout expected, DrawingTextLayout actual, Random random)
    {
        Assert.Equal(expected.TextLength, actual.TextLength);
        Assert.Equal(expected.RowCount, actual.RowCount);
        Near(expected.ContentSize.Width, actual.ContentSize.Width);
        Near(expected.ContentSize.Height, actual.ContentSize.Height);
        for (int row = 0; row < expected.RowCount; row++)
            Assert.Equal(expected.GetRowSourceStart(row), actual.GetRowSourceStart(row));
        for (int position = 0; position <= expected.TextLength; position++)
        {
            Assert.Equal(expected.GetRowIndexFromTextPosition(position), actual.GetRowIndexFromTextPosition(position));
            Same(expected.GetSourcePositionPoint(position), actual.GetSourcePositionPoint(position));
            Edit(() => expected.GetEditSourcePositionPoint(position), () => actual.GetEditSourcePositionPoint(position), Same);
            foreach (bool trailing in new[] { false, true })
            {
                Same(expected.GetCaretStop(position, trailing), actual.GetCaretStop(position, trailing));
                Edit(() => expected.GetEditCaretStop(position, trailing), () => actual.GetEditCaretStop(position, trailing), Same);
                Assert.Equal(expected.GetCaretRowIndex(position, trailing), actual.GetCaretRowIndex(position, trailing));
                float x = random.Next(70);
                for (int direction = -1; direction <= 1; direction++)
                {
                    Same(expected.MoveCaretVisually(position, trailing, direction), actual.MoveCaretVisually(position, trailing, direction));
                    Same(expected.MoveCaretVertically(position, trailing, direction, x), actual.MoveCaretVertically(position, trailing, direction, x));
                }

                Same(expected.GetRowBoundary(position, trailing, false), actual.GetRowBoundary(position, trailing, false));
                Same(expected.GetRowBoundary(position, trailing, true), actual.GetRowBoundary(position, trailing, true));
            }
        }

        for (int i = 0; i < 40; i++)
        {
            var point = new PointF(random.Next(-10, 90), random.Next(-10, (int)expected.ContentSize.Height + 20) + 0.3f);
            Same(expected.HitTestPoint(point), actual.HitTestPoint(point));
            TextClusterHitTestResult cluster = expected.HitTestCluster(point), other = actual.HitTestCluster(point);
            Assert.Equal((cluster.ClusterStart, cluster.ClusterLength), (other.ClusterStart, other.ClusterLength));
            Edit(() => expected.HitTestEditPoint(point), () => actual.HitTestEditPoint(point), Same);
            int start = random.Next(-2, expected.TextLength + 2), length = random.Next(-8, 20);
            Same(expected.GetSelectionRectangles(start, length), actual.GetSelectionRectangles(start, length));
            Edit(() => expected.GetEditSelectionRectangles(start, length), () => actual.GetEditSelectionRectangles(start, length), Same);
        }
    }

    // One line without EDIT owners fails the whole of one layout, but only itself when the lines are apart.
    private static void Edit<T>(Func<T> expected, Func<T> actual, Action<T, T> same)
    {
        T value;
        try { value = expected(); }
        catch (NotSupportedException) { return; }
        same(value, actual());
    }

    private static void Near(float expected, float actual) => Assert.True(Math.Abs(expected - actual) < 0.01f, $"{expected} {actual}");

    private static void Same(PointF expected, PointF actual)
    {
        Near(expected.X, actual.X);
        Near(expected.Y, actual.Y);
    }

    private static void Same(TextCaretStop expected, TextCaretStop actual)
    {
        Assert.Equal((expected.TextPosition, expected.IsTrailing, expected.BidiLevel), (actual.TextPosition, actual.IsTrailing, actual.BidiLevel));
        Near(expected.Position.X, actual.Position.X);
        Near(expected.Position.Y, actual.Position.Y);
        Near(expected.Height, actual.Height);
    }

    private static void Same(TextBounds expected, TextBounds actual)
    {
        Near(expected.X, actual.X);
        Near(expected.Y, actual.Y);
        Near(expected.Width, actual.Width);
        Near(expected.Height, actual.Height);
    }

    private static void Same(TextHitTestResult expected, TextHitTestResult actual)
    {
        Assert.Equal((expected.TextPosition, expected.IsTrailingHit, expected.IsInside, expected.BidiLevel),
            (actual.TextPosition, actual.IsTrailingHit, actual.IsInside, actual.BidiLevel));
        Same(expected.Bounds, actual.Bounds);
    }

    private static void Same(IReadOnlyList<TextBounds> expected, IReadOnlyList<TextBounds> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++) Same(expected[i], actual[i]);
    }
}
