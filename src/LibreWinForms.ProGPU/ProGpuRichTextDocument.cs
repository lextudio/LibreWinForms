// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using LibreWinForms.Platform;
using ProGPU.RichText;
using ProGPU.RichText.Native;
using ProGPU.SystemDrawing;
using ProGPU.Text;

namespace LibreWinForms.ProGPU;

/// <summary>Adapts the shared ProGPU rich-text document and layout to the WinForms platform contract.</summary>
internal sealed class ProGpuRichTextDocument : ILibreRichTextDocument
{
    private readonly RichTextDocument _document = new();
    private readonly NativeRichParagraphFormatter _formatter = new(DrawingFontResolver.Instance);
    private readonly RichTextDocumentLayout _layout;

    public ProGpuRichTextDocument() => _layout = new RichTextDocumentLayout(_document, _formatter);

    public string Text => _document.Text;
    public int TextLength => _document.Length;
    public LibreRichTextFormat DefaultFormat => ToPlatform(_document.DefaultFormat);

    public string GetText(int start, int length) => _document.GetText(start, length);

    // RTF ends every paragraph with \par, the last one included, and loading drops that final break again.
    public string GetRtf() => Encode(_document.GetContent(0, _document.Length), includeFinalBreak: true);

    public string GetRtf(int start, int length) => Encode(_document.GetContent(start, length), includeFinalBreak: false);

    private static string Encode(RichTextContent content, bool includeFinalBreak)
        => RtfCodec.Encode(content.Runs, content.Paragraphs, includeFinalBreak);

    public void SetDefaultFormat(LibreRichTextFormat format)
    {
        _document.DefaultFormat = Apply(_document.DefaultFormat, format);
        if (_document.Length != 0) return;
        _document.SetFormat(0, 0, current => Apply(current, format));
        _document.History.Clear();
    }

    public void LoadText(string text)
        => _document.Load(new RichTextContent { Runs = [new RichTextRun(text, _document.DefaultFormat)], Paragraphs = [] });

    public void LoadRtf(string rtf)
    {
        RichTextContent content = RtfCodec.Decode(rtf, _document.DefaultFormat);
        _document.Load(WithoutFinalBreak(content));
    }

    private static RichTextContent WithoutFinalBreak(RichTextContent content)
    {
        // A break that \line wrote is text. Only \par leaves an empty last paragraph behind it.
        if (content.Runs.Length == 0 || content.Paragraphs.Length < 2 || content.Paragraphs[^1].Length != 0)
            return content;
        RichTextRun last = content.Runs[^1];
        if (!last.Text.EndsWith('\n')) return content;
        return new RichTextContent
        {
            // An empty last run would lose the format of an empty paragraph, so keep it there.
            Runs = last.Text.Length == 1 && content.Runs.Length > 1
                ? content.Runs[..^1]
                : [.. content.Runs[..^1], last with { Text = last.Text[..^1] }],
            Paragraphs = content.Paragraphs[..^1],
            DefaultFormat = content.DefaultFormat,
            DefaultParagraphFormat = content.DefaultParagraphFormat,
        };
    }

    public int ReplaceText(int start, int length, string text, LibreRichTextFormat? format, LibreRichTextAction action)
    {
        _document.History.Label = action;
        RichTextFormat surrounding = length > 0 ? _document.GetFormatAt(start) : _document.GetInsertionFormat(start);
        return _document.Replace(start, length, text, format is null ? surrounding : Apply(surrounding, format));
    }

    public int ReplaceRtf(int start, int length, string rtf, LibreRichTextAction action)
    {
        _document.History.Label = action;
        return _document.Replace(start, length, RtfCodec.Decode(rtf, _document.DefaultFormat));
    }

    public LibreRichTextFormat GetFormat(int start, int length)
    {
        return new LibreRichTextFormat
        {
            FontFamily = Get(static format => format.FontFamily ?? string.Empty, out string family) ? family : null,
            FontSize = Get(static format => format.FontSize, out float size) ? size : null,
            Bold = Get(static format => format.IsBold, out bool bold) ? bold : null,
            Italic = Get(static format => format.IsItalic, out bool italic) ? italic : null,
            Underline = Get(static format => format.IsUnderline, out bool underline) ? underline : null,
            Strikeout = Get(static format => format.IsStrikethrough, out bool strikeout) ? strikeout : null,
            Protected = Get(static format => format.IsProtected, out bool isProtected) ? isProtected : null,
            ForeColor = Get(static format => format.Foreground, out uint? foreColor) ? ToColor(foreColor) : null,
            BackColor = Get(static format => format.Background, out uint? backColor) ? ToColor(backColor) : null,
            BaselineOffset = Get(static format => format.BaselineOffset, out float offset) ? offset : null,
        };

        bool Get<T>(Func<RichTextFormat, T> selector, out T value)
            => _document.TryGetUniform(start, length, selector, out value);
    }

    public void SetFormat(int start, int length, LibreRichTextFormat format)
    {
        _document.History.Label = LibreRichTextAction.Unknown;
        _document.SetFormat(start, length, current => Apply(current, format));
    }

    private static LibreRichTextFormat ToPlatform(RichTextFormat format) => new()
    {
        FontFamily = format.FontFamily ?? string.Empty,
        FontSize = format.FontSize,
        Bold = format.IsBold,
        Italic = format.IsItalic,
        Underline = format.IsUnderline,
        Strikeout = format.IsStrikethrough,
        Protected = format.IsProtected,
        ForeColor = ToColor(format.Foreground),
        BackColor = ToColor(format.Background),
        BaselineOffset = format.BaselineOffset,
    };

    private static RichTextFormat Apply(RichTextFormat current, LibreRichTextFormat change)
    {
        bool underline = change.Underline ?? current.IsUnderline;
        return current with
        {
            FontFamily = change.FontFamily ?? current.FontFamily,
            FontSize = change.FontSize ?? current.FontSize,
            IsBold = change.Bold ?? current.IsBold,
            IsItalic = change.Italic ?? current.IsItalic,
            IsUnderline = underline,
            Underline = underline == current.IsUnderline ? current.Underline
                : underline ? RichTextUnderline.Single : RichTextUnderline.None,
            IsStrikethrough = change.Strikeout ?? current.IsStrikethrough,
            IsProtected = change.Protected ?? current.IsProtected,
            Foreground = change.ForeColor is { } foreColor ? ToArgb(foreColor) : current.Foreground,
            Background = change.BackColor is { } backColor ? ToArgb(backColor) : current.Background,
            BaselineOffset = change.BaselineOffset ?? current.BaselineOffset,
        };
    }

    private static Color ToColor(uint? argb) => argb is { } value ? Color.FromArgb(unchecked((int)value)) : Color.Empty;

    private static uint? ToArgb(Color color) => color.IsEmpty ? null : unchecked((uint)PortableSystemColor.Resolve(color).ToArgb());

    public LibreRichTextParagraphFormat GetParagraphFormat(int start, int length)
    {
        int first = _document.FindParagraph(start);
        int last = length == 0 ? first : _document.FindParagraph(start + length - 1);
        LibreRichTextParagraphFormat result = ToPlatform(_document.GetParagraph(first).Format);
        for (int index = first + 1; index <= last; index++)
        {
            LibreRichTextParagraphFormat other = ToPlatform(_document.GetParagraph(index).Format);
            result = new LibreRichTextParagraphFormat
            {
                Alignment = result.Alignment == other.Alignment ? result.Alignment : null,
                Bullet = result.Bullet == other.Bullet ? result.Bullet : null,
                RightToLeft = result.RightToLeft == other.RightToLeft ? result.RightToLeft : null,
                StartIndent = result.StartIndent == other.StartIndent ? result.StartIndent : null,
                HangingIndent = result.HangingIndent == other.HangingIndent ? result.HangingIndent : null,
                RightIndent = result.RightIndent == other.RightIndent ? result.RightIndent : null,
                Tabs = result.Tabs is { } tabs && tabs.SequenceEqual(other.Tabs!) ? tabs : null,
            };
        }

        return result;
    }

    public void SetParagraphFormat(int start, int length, LibreRichTextParagraphFormat format)
    {
        _document.History.Label = LibreRichTextAction.Unknown;
        _document.SetParagraphFormat(start, length, current =>
        {
            if (format.Alignment is { } alignment)
            {
                current.Alignment = alignment switch
                {
                    LibreRichTextAlignment.Right => RichTextAlignment.Right,
                    LibreRichTextAlignment.Center => RichTextAlignment.Center,
                    LibreRichTextAlignment.Justify => RichTextAlignment.Justify,
                    _ => RichTextAlignment.Left,
                };
            }

            if (format.Bullet is { } bullet) current.ListType = bullet ? RichTextMarker.Bullet : RichTextMarker.None;
            if (format.RightToLeft is { } rightToLeft)
                current.RightToLeft = rightToLeft ? RichTextToggle.On : RichTextToggle.Off;
            if (format.RightIndent is { } rightIndent) current.RightIndent = rightIndent;
            if (format.StartIndent is not null || format.HangingIndent is not null)
            {
                float startIndent = format.StartIndent ?? current.LeftIndent + current.FirstLineIndent;
                float hangingIndent = format.HangingIndent ?? -current.FirstLineIndent;
                current.LeftIndent = startIndent + hangingIndent;
                current.FirstLineIndent = -hangingIndent;
            }

            if (format.Tabs is { } tabs)
            {
                current.Tabs.Clear();
                foreach (float position in tabs.Order())
                    current.Tabs.Add(new RichTextTabStop(position, RichTextTabAlignment.Left, RichTextTabLeader.Spaces));
            }
        });
    }

    private static LibreRichTextParagraphFormat ToPlatform(RichParagraphFormat format) => new()
    {
        Alignment = format.Alignment switch
        {
            RichTextAlignment.Right => LibreRichTextAlignment.Right,
            RichTextAlignment.Center => LibreRichTextAlignment.Center,
            RichTextAlignment.Justify => LibreRichTextAlignment.Justify,
            _ => LibreRichTextAlignment.Left,
        },
        Bullet = format.ListType == RichTextMarker.Bullet,
        RightToLeft = format.RightToLeft == RichTextToggle.On,
        StartIndent = format.LeftIndent + format.FirstLineIndent,
        HangingIndent = -format.FirstLineIndent,
        RightIndent = format.RightIndent,
        Tabs = [.. format.Tabs.Select(static tab => tab.Position)],
    };

    public LibreRichTextAction? UndoAction
        => _document.History.CanUndo ? _document.History.UndoLabel as LibreRichTextAction? ?? LibreRichTextAction.Unknown : null;

    public LibreRichTextAction? RedoAction
        => _document.History.CanRedo ? _document.History.RedoLabel as LibreRichTextAction? ?? LibreRichTextAction.Unknown : null;

    public (int Start, int Length)? Undo() => _document.History.Undo();
    public (int Start, int Length)? Redo() => _document.History.Redo();
    public void ClearUndo() => _document.History.Clear();
    public void BreakTyping() => _document.History.BreakTyping();

    public void SetLayout(float width, float scale, bool wordWrap)
    {
        _layout.Width = width;
        _layout.Scale = scale;
        _layout.WordWrap = wordWrap;
    }

    public float ContentWidth => _layout.ContentWidth;
    public float ContentHeight => _layout.ContentHeight;
    public int LineCount => _layout.LineCount;

    public LibreRichTextLine GetLine(int line)
    {
        RichTextLine source = _layout.GetLine(line);
        return new(source.Start, source.End, new RectangleF(source.Left, source.Top, source.Width, source.Height));
    }

    public int GetLineFromCaret(LibreRichTextCaret caret) => _layout.GetLineFromCaret(FromPlatform(caret));

    public RectangleF GetCaretBounds(LibreRichTextCaret caret) => ToRectangle(_layout.GetCaretBounds(FromPlatform(caret)));

    public LibreRichTextCaret HitTest(PointF point) => ToPlatform(_layout.HitTest(point.X, point.Y));

    public LibreRichTextCaret Move(LibreRichTextCaret caret, LibreRichTextMovement movement, ref float? preferredX)
        => ToPlatform(_layout.Move(FromPlatform(caret), movement switch
        {
            LibreRichTextMovement.Left => RichTextMovement.Left,
            LibreRichTextMovement.Right => RichTextMovement.Right,
            LibreRichTextMovement.Up => RichTextMovement.Up,
            LibreRichTextMovement.Down => RichTextMovement.Down,
            LibreRichTextMovement.LineStart => RichTextMovement.LineStart,
            LibreRichTextMovement.LineEnd => RichTextMovement.LineEnd,
            _ => throw new ArgumentOutOfRangeException(nameof(movement)),
        }, ref preferredX));

    private static RichTextCaret FromPlatform(LibreRichTextCaret caret) => new(caret.Position, caret.Trailing);
    private static LibreRichTextCaret ToPlatform(RichTextCaret caret) => new(caret.Position, caret.Trailing);
    private static RectangleF ToRectangle(RichTextRectangle bounds) => new(bounds.X, bounds.Y, bounds.Width, bounds.Height);

    public void Draw(Graphics graphics, PointF origin, RectangleF clip, Color foreColor, LibreRichTextSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        if (clip.Width <= 0 || clip.Height <= 0) return;
        (int first, int count) = _layout.GetParagraphsBetween(clip.Top - origin.Y, clip.Bottom - origin.Y);
        for (int index = first; index < first + count; index++) DrawBackgrounds(graphics, index, origin, clip);

        List<RichTextRectangle> selected = [];
        if (selection is { Length: > 0 } range)
        {
            for (int index = first; index < first + count; index++)
            {
                int start = _document.GetParagraphStart(index);
                _layout.AddSelection(index, range.Start - start, range.Start + range.Length - start, selected);
            }

            using SolidBrush highlight = new(range.BackColor);
            foreach (RichTextRectangle bounds in selected) graphics.FillRectangle(highlight, Place(bounds, origin));
        }

        for (int index = first; index < first + count; index++) DrawText(graphics, index, origin, clip, foreColor, null);
        if (selected.Count == 0 || selection!.Value.ForeColor.IsEmpty) return;

        // A glyph can be partly selected, so its selected part is drawn again instead of splitting the run.
        GraphicsState state = graphics.Save();
        try
        {
            using Region region = new();
            region.MakeEmpty();
            foreach (RichTextRectangle bounds in selected) region.Union(Place(bounds, origin));
            graphics.SetClip(region, CombineMode.Intersect);
            for (int index = first; index < first + count; index++)
                DrawText(graphics, index, origin, clip, foreColor, selection.Value.ForeColor);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private static RectangleF Place(RichTextRectangle bounds, PointF origin)
        => new(bounds.X + origin.X, bounds.Y + origin.Y, bounds.Width, bounds.Height);

    private void DrawBackgrounds(Graphics graphics, int index, PointF origin, RectangleF clip)
    {
        foreach ((RichGlyphRun run, RichTextLine line, PointF place) in GetVisibleRuns(index, origin, clip))
        {
            if (run.Format.Background is null || run.Format.IsHidden) continue;
            using SolidBrush brush = new(ToColor(run.Format.Background));
            graphics.FillRectangle(brush, run.X + place.X, line.Top + place.Y, run.Width, line.Height);
        }
    }

    private void DrawText(Graphics graphics, int index, PointF origin, RectangleF clip, Color automatic, Color? replacement)
    {
        foreach ((RichGlyphRun run, _, PointF place) in GetVisibleRuns(index, origin, clip))
        {
            if (run.Format.IsHidden) continue;
            using SolidBrush brush = new(replacement ?? (run.Format.Foreground is null ? automatic : ToColor(run.Format.Foreground)));
            DrawingGlyphs.Draw(graphics, run.Face.Font, run.FontSize, run.GlyphIndices, run.Positions, brush, place,
                run.Face.SyntheticBold, run.Face.SyntheticItalic);
            TtfFont font = run.Face.Font;
            if (font.UnitsPerEm <= 0 || run.Width <= 0) continue;
            float scale = run.FontSize / font.UnitsPerEm;
            if (run.Format.IsUnderline)
                DrawLine(font.UnderlinePosition ?? -font.UnitsPerEm / 10, font.UnderlineThickness);
            if (run.Format.IsStrikethrough)
                DrawLine(font.StrikeoutPosition ?? font.UnitsPerEm / 3, font.StrikeoutThickness);

            void DrawLine(int position, short? thickness) => graphics.FillRectangle(brush, run.X + place.X,
                run.Baseline + place.Y - position * scale, run.Width, Math.Max(1f, Math.Abs(thickness ?? 0) * scale));
        }
    }

    private IEnumerable<(RichGlyphRun Run, RichTextLine Line, PointF Place)> GetVisibleRuns(int index, PointF origin, RectangleF clip)
    {
        (IRichParagraphLayout paragraph, float top) = _layout.GetParagraph(index);
        PointF place = new(origin.X, origin.Y + top);
        foreach (RichGlyphRun run in ((NativeRichParagraph)paragraph).GlyphRuns)
        {
            RichTextLine line = paragraph.Lines[run.Line];
            if (line.Top + place.Y < clip.Bottom && line.Top + line.Height + place.Y > clip.Top) yield return (run, line, place);
        }
    }

    public void Dispose()
    {
        _layout.Dispose();
        _formatter.Dispose();
    }

    /// <summary>Uses the faces that System.Drawing draws with, so rich and plain text with one font look the same.</summary>
    private sealed class DrawingFontResolver : IRichTextFontResolver
    {
        internal static DrawingFontResolver Instance { get; } = new();

        private readonly ConcurrentDictionary<(string? Family, bool Bold, bool Italic), RichTextFontFace> _faces = new();
        private readonly Lazy<RichTextFontResolver> _fallback = new(() => new(DrawingGlyphs.GetTypeface(SystemFonts.DefaultFont)));

        public RichTextFontFace Resolve(RichTextFormat format)
            => _faces.GetOrAdd((format.FontFamily, format.IsBold, format.IsItalic), static key =>
            {
                FontStyle style = (key.Bold ? FontStyle.Bold : 0) | (key.Italic ? FontStyle.Italic : 0);
                Font system = SystemFonts.DefaultFont;
                // System fonts can have a family that cannot be found by name.
                using Font font = string.IsNullOrEmpty(key.Family) || key.Family == system.FontFamily.Name
                    ? new Font(system, style)
                    : new Font(key.Family, 12f, style);
                TtfFont face = DrawingGlyphs.GetTypeface(font);
                return new RichTextFontFace(face, key.Bold && face.WeightClass < 600, key.Italic && !face.IsItalic);
            });

        public RichTextFontFace? ResolveFallback(RichTextFormat format, RichTextFontFace requested, int codePoint)
            => _fallback.Value.ResolveFallback(format, requested, codePoint);
    }
}
