using System.Drawing;
using System.Numerics;
using ProGPU.Text;

namespace ProGPU.SystemDrawing;

/// <summary>
/// A text of several hard lines as one layout for each of them. A line is shaped, broken into rows and ordered without
/// regard to the others, so a changed text keeps the layouts of its unchanged lines. Positions and rows count over the
/// whole text, as those of one layout do.
/// </summary>
internal sealed class DrawingTextParagraphs
{
    // The layouts a thread made last, so that an edited text finds its previous lines. Their owners keep them alive.
    [ThreadStatic] private static WeakReference<DrawingTextParagraphs>?[]? t_recent;
    [ThreadStatic] private static int t_next;

    private readonly Key _key;
    private readonly string _text;
    private readonly DrawingTextLayout[] _lines;
    private readonly int[] _starts;
    private readonly float[] _tops;
    private readonly int[] _rows;

    /// <summary>All that the layout of a line depends on besides its text.</summary>
    internal readonly record struct Key(TtfFont Face, float FontSize, FontStyle Style, float DpiX, float DpiY, float Width,
        StringFormatFlags Flags, int? LineHeight, int? LineAscent, bool SourceGdiText, DrawingGdiFontQuality? Quality);

    private DrawingTextParagraphs(Key key, string text, DrawingTextLayout[] lines, int[] starts, float lineHeight)
    {
        _key = key;
        _text = text;
        _lines = lines;
        _starts = starts;
        _tops = new float[lines.Length];
        _rows = new int[lines.Length];
        float top = 0, width = 0;
        int row = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            _tops[i] = top;
            _rows[i] = row;
            int count = lines[i].RowCount;
            row += count;
            // One row after the other, as a single layout adds them up.
            for (int j = 0; j < count; j++) top += lineHeight;
            width = Math.Max(width, lines[i].ContentSize.Width);
        }

        RowCount = row;
        ContentSize = new SizeF(width, top);
    }

    internal int TextLength => _text.Length;
    internal int RowCount { get; }
    internal SizeF ContentSize { get; }

    internal static bool IsSplit(string text) => text.AsSpan().ContainsAny('\r', '\n');

    internal static DrawingTextParagraphs Create(Key key, string text, float lineHeight, Func<string, DrawingTextLayout> create)
    {
        var starts = new List<int>();
        for (int start = 0; ;)
        {
            starts.Add(start);
            int end = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (end < 0) break;
            end += start;
            // CRLF is one break.
            start = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }

        int[] all = starts.ToArray();
        var lines = new DrawingTextLayout[all.Length];
        DrawingTextParagraphs? previous = null;
        int first = 0, last = 0;
        foreach (WeakReference<DrawingTextParagraphs>? reference in t_recent ??= new WeakReference<DrawingTextParagraphs>?[4])
        {
            if (reference is null || !reference.TryGetTarget(out DrawingTextParagraphs? candidate) || candidate._key != key) continue;
            int most = Math.Min(all.Length, candidate._lines.Length), head = 0, tail = 0;
            while (head < most && GetLine(text, all, head).SequenceEqual(candidate.GetLine(head))) head++;
            while (tail < most - head && GetLine(text, all, all.Length - 1 - tail).SequenceEqual(
                candidate.GetLine(candidate._lines.Length - 1 - tail))) tail++;
            if (head + tail <= first + last) continue;
            (previous, first, last) = (candidate, head, tail);
        }

        for (int i = 0; i < lines.Length; i++)
        {
            lines[i] = i < first ? previous!._lines[i]
                : i >= lines.Length - last ? previous!._lines[previous._lines.Length - lines.Length + i]
                : create(GetLine(text, all, i).ToString());
        }

        var result = new DrawingTextParagraphs(key, text, lines, all, lineHeight);
        // The layout that was found is replaced, so that one edited text does not push out the others.
        int slot = previous is null ? t_next++ & 3 : Array.FindIndex(t_recent!,
            reference => reference is not null && reference.TryGetTarget(out DrawingTextParagraphs? target) && target == previous);
        t_recent![slot] = new WeakReference<DrawingTextParagraphs>(result);
        return result;
    }

    private ReadOnlySpan<char> GetLine(int index) => GetLine(_text, _starts, index);

    // Without its break. A later line begins behind it, so at least one character of break comes before that.
    private static ReadOnlySpan<char> GetLine(string text, int[] starts, int index)
    {
        if (index == starts.Length - 1) return text.AsSpan(starts[index]);
        int end = starts[index + 1] - 1;
        if (text[end] == '\n' && end > starts[index] && text[end - 1] == '\r') end--;
        return text.AsSpan(starts[index], end - starts[index]);
    }

    private int FindLine(int textPosition) => Math.Max(0, FindLast(_starts, textPosition));

    private int FindLine(float y) => Math.Max(0, FindLast(_tops, y));

    private static int FindLast<T>(T[] sorted, T value)
    {
        int found = Array.BinarySearch(sorted, value);
        return found >= 0 ? found : ~found - 1;
    }

    private void CheckPosition(int textPosition)
    {
        if ((uint)textPosition > (uint)TextLength) throw new ArgumentOutOfRangeException(nameof(textPosition));
    }

    internal int GetRowSourceStart(int rowIndex)
    {
        if ((uint)rowIndex >= (uint)RowCount) throw new ArgumentOutOfRangeException(nameof(rowIndex));
        int line = FindLast(_rows, rowIndex);
        return _starts[line] + _lines[line].GetRowSourceStart(rowIndex - _rows[line]);
    }

    internal int GetRowIndexFromTextPosition(int textPosition)
    {
        CheckPosition(textPosition);
        int line = FindLine(textPosition);
        // A break belongs to the row before it.
        return _rows[line] + _lines[line].GetRowIndexFromTextPosition(Math.Min(textPosition - _starts[line], _lines[line].TextLength));
    }

    internal int GetCaretRowIndex(int textPosition, bool trailingAffinity)
    {
        TextCaretStop caret = FindCaret(textPosition, trailingAffinity, out int line);
        return _rows[line] + _lines[line].GetCaretRowIndex(caret.TextPosition, trailingAffinity);
    }

    internal PointF GetSourcePositionPoint(int textPosition)
    {
        CheckPosition(textPosition);
        int line = FindLine(textPosition);
        return Translate(line, _lines[line].GetSourcePositionPoint(Math.Min(textPosition - _starts[line], _lines[line].TextLength)));
    }

    internal PointF GetEditSourcePositionPoint(int textPosition)
    {
        CheckPosition(textPosition);
        int line = FindLine(textPosition);
        return Translate(line, _lines[line].GetEditSourcePositionPoint(Math.Min(textPosition - _starts[line], _lines[line].TextLength)));
    }

    internal TextCaretStop GetCaretStop(int textPosition, bool trailingAffinity)
    {
        TextCaretStop caret = FindCaret(textPosition, trailingAffinity, out int line);
        return Translate(line, caret);
    }

    internal TextCaretStop GetEditCaretStop(int textPosition, bool trailingAffinity)
    {
        CheckPosition(textPosition);
        int line = FindLine(textPosition);
        if (textPosition - _starts[line] > _lines[line].TextLength)
            throw new NotSupportedException("The EDIT source endpoint has no retained owner in this generation.");
        return Translate(line, _lines[line].GetEditCaretStop(textPosition - _starts[line], trailingAffinity));
    }

    /// <summary>The caret nearest to a position, in the coordinates of its line. It can lie in a neighbour of the line.</summary>
    private TextCaretStop FindCaret(int textPosition, bool trailingAffinity, out int line)
    {
        int near = FindLine(textPosition);
        TextCaretStop best = default;
        long distance = long.MaxValue;
        line = near;
        for (int i = Math.Max(0, near - 1); i <= Math.Min(_lines.Length - 1, near + 1); i++)
        {
            int local = (int)Math.Clamp((long)textPosition - _starts[i], -1, (long)_lines[i].TextLength + 1);
            TextCaretStop caret = _lines[i].GetCaretStop(local, trailingAffinity);
            long next = Math.Abs((long)_starts[i] + caret.TextPosition - textPosition);
            if (next < distance || (next == distance && caret.IsTrailing == trailingAffinity && best.IsTrailing != trailingAffinity))
                (best, distance, line) = (caret, next, i);
        }

        return best;
    }

    internal TextCaretStop MoveCaretVisually(int textPosition, bool trailingAffinity, int direction)
    {
        TextCaretStop caret = FindCaret(textPosition, trailingAffinity, out int line);
        int step = Math.Sign(direction);
        TextCaretStop next = _lines[line].MoveCaretVisually(caret.TextPosition, trailingAffinity, step);
        if (next != caret || step == 0 || (uint)(line + step) >= (uint)_lines.Length) return Translate(line, next);
        line += step;
        ReadOnlySpan<TextCaretStop> stops = _lines[line].CaretStops;
        return Translate(line, step > 0 ? stops[0] : stops[^1]);
    }

    internal TextCaretStop GetRowBoundary(int textPosition, bool trailingAffinity, bool end)
    {
        TextCaretStop caret = FindCaret(textPosition, trailingAffinity, out int line);
        return Translate(line, _lines[line].GetRowBoundary(caret.TextPosition, trailingAffinity, end));
    }

    internal TextCaretStop MoveCaretVertically(int textPosition, bool trailingAffinity, int direction, float preferredX)
    {
        if (!float.IsFinite(preferredX)) throw new ArgumentOutOfRangeException(nameof(preferredX));
        TextCaretStop caret = FindCaret(textPosition, trailingAffinity, out int line);
        int step = Math.Sign(direction);
        int row = _lines[line].GetCaretRowIndex(caret.TextPosition, trailingAffinity) + step;
        if ((uint)row < (uint)_lines[line].RowCount || (uint)(line + step) >= (uint)_lines.Length)
            return Translate(line, _lines[line].MoveCaretVertically(caret.TextPosition, trailingAffinity, step, preferredX));

        // The nearest stop of the first or last row of the next line. All stops of a row have its top.
        line += step;
        ReadOnlySpan<TextCaretStop> stops = _lines[line].CaretStops;
        float top = stops[0].Position.Y;
        foreach (TextCaretStop stop in stops)
            top = step > 0 ? Math.Min(top, stop.Position.Y) : Math.Max(top, stop.Position.Y);
        TextCaretStop best = caret;
        double distance = double.PositiveInfinity;
        foreach (TextCaretStop stop in stops)
        {
            if (stop.Position.Y != top) continue;
            double next = Math.Abs((double)stop.Position.X - preferredX);
            if (next < distance || (next == distance && stop.IsTrailing == trailingAffinity && best.IsTrailing != trailingAffinity))
                (best, distance) = (stop, next);
        }

        return Translate(line, best);
    }

    internal TextHitTestResult HitTestPoint(PointF point)
    {
        int line = FindLine(point.Y);
        return Translate(line, _lines[line].HitTestPoint(point with { Y = point.Y - _tops[line] }));
    }

    internal TextClusterHitTestResult HitTestCluster(PointF point)
    {
        int line = FindLine(point.Y);
        TextClusterHitTestResult hit = _lines[line].HitTestCluster(point with { Y = point.Y - _tops[line] });
        return hit with { Hit = Translate(line, hit.Hit), ClusterStart = hit.ClusterStart + _starts[line] };
    }

    internal TextHitTestResult HitTestEditPoint(PointF point)
    {
        int line = FindLine(point.Y);
        return Translate(line, _lines[line].HitTestEditPoint(point with { Y = point.Y - _tops[line] }));
    }

    internal IReadOnlyList<TextBounds> GetSelectionRectangles(int textStart, int textLength, bool edit)
    {
        int start = Math.Clamp(Math.Min(textStart, textStart + textLength), 0, TextLength);
        int end = Math.Clamp(Math.Max(textStart, textStart + textLength), 0, TextLength);
        var result = new List<TextBounds>();
        for (int line = FindLine(start); line < _lines.Length && _starts[line] < end; line++)
        {
            int from = Math.Max(0, start - _starts[line]), to = Math.Min(_lines[line].TextLength, end - _starts[line]);
            if (from >= to) continue;
            foreach (TextBounds box in edit ? _lines[line].GetEditSelectionRectangles(from, to - from)
                : _lines[line].GetSelectionRectangles(from, to - from))
                result.Add(box with { Y = box.Y + _tops[line] });
        }

        return result;
    }

    /// <summary>The lines that reach into a band of the layout, with the place of each.</summary>
    internal IEnumerable<(DrawingTextLayout Line, float Top)> GetLines(float top, float bottom)
    {
        for (int i = FindLine(top); i < _lines.Length && _tops[i] <= bottom; i++)
            yield return (_lines[i], _tops[i]);
    }

    private PointF Translate(int line, PointF point) => point with { Y = point.Y + _tops[line] };

    private TextCaretStop Translate(int line, TextCaretStop caret) => caret with
    {
        TextPosition = caret.TextPosition + _starts[line],
        Position = caret.Position + new Vector2(0, _tops[line]),
    };

    private TextHitTestResult Translate(int line, TextHitTestResult hit) => hit with
    {
        TextPosition = hit.TextPosition + _starts[line],
        Bounds = hit.Bounds with { Y = hit.Bounds.Y + _tops[line] },
    };
}
