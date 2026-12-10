// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;

namespace LibreWinForms.Platform;

/// <summary>
/// Optional capability of the text renderer: editable rich text. The document owns text, formats, RTF, undo and
/// layout; the source <c>RichTextBox</c> owns the selection, input and scrolling.
/// </summary>
public interface ILibreRichTextService
{
    ILibreRichTextDocument CreateRichTextDocument();
}

public enum LibreRichTextAlignment { Left, Right, Center, Justify }

public enum LibreRichTextMovement { Left, Right, Up, Down, LineStart, LineEnd }

/// <summary>What an edit did, with the values that <c>EM_GETUNDONAME</c> reports.</summary>
public enum LibreRichTextAction { Unknown, Typing, Delete, DragDrop, Cut, Paste }

/// <summary>
/// Character format of a range. When reading, null means that the range mixes values; when writing, null leaves the
/// property as it is. <see cref="Color.Empty"/> is the automatic color. Lengths are points.
/// </summary>
public sealed record LibreRichTextFormat
{
    public string? FontFamily { get; init; }
    public float? FontSize { get; init; }
    public bool? Bold { get; init; }
    public bool? Italic { get; init; }
    public bool? Underline { get; init; }
    public bool? Strikeout { get; init; }
    public bool? Protected { get; init; }
    public Color? ForeColor { get; init; }
    public Color? BackColor { get; init; }

    /// <summary>Distance above the baseline; negative values lower the text.</summary>
    public float? BaselineOffset { get; init; }
}

/// <summary>
/// Paragraph format of a range, with null as in <see cref="LibreRichTextFormat"/>. Lengths are points.
/// </summary>
public sealed record LibreRichTextParagraphFormat
{
    public LibreRichTextAlignment? Alignment { get; init; }
    public bool? Bullet { get; init; }
    public bool? RightToLeft { get; init; }

    /// <summary>Indent of the first line.</summary>
    public float? StartIndent { get; init; }

    /// <summary>Indent of the other lines relative to the first one.</summary>
    public float? HangingIndent { get; init; }

    public float? RightIndent { get; init; }
    public IReadOnlyList<float>? Tabs { get; init; }
}

/// <summary>
/// A caret position. Where one position has two places, as at the end of a wrapped line, <paramref name="Trailing"/>
/// selects the place after the preceding character.
/// </summary>
public readonly record struct LibreRichTextCaret(int Position, bool Trailing = false);

/// <summary>One visual line. <paramref name="End"/> excludes the paragraph break.</summary>
public readonly record struct LibreRichTextLine(int Start, int End, RectangleF Bounds);

/// <summary>Colors inside the selection. An empty <paramref name="ForeColor"/> keeps each run's own color.</summary>
public readonly record struct LibreRichTextSelection(int Start, int Length, Color BackColor, Color ForeColor);

/// <summary>
/// One rich-text document and its layout. Positions are UTF-16 offsets into <see cref="Text"/>, where every
/// paragraph break is one '\n'. Layout coordinates are pixels from the top left of the document.
/// </summary>
public interface ILibreRichTextDocument : IDisposable
{
    string Text { get; }
    int TextLength { get; }
    string GetText(int start, int length);

    /// <summary>Writes the whole document as RTF that <see cref="LoadRtf"/> reads back.</summary>
    string GetRtf();

    /// <summary>Writes a range as RTF, with a final paragraph break only when the range has one.</summary>
    string GetRtf(int start, int length);

    /// <summary>The format of new text in an empty document, and of RTF that names none.</summary>
    LibreRichTextFormat DefaultFormat { get; }

    void SetDefaultFormat(LibreRichTextFormat format);

    /// <summary>Replaces everything and clears the undo history.</summary>
    void LoadText(string text);

    /// <inheritdoc cref="LoadText"/>
    void LoadRtf(string rtf);

    /// <summary>
    /// Replaces a range and returns the length inserted. <paramref name="format"/> overrides parts of the format that
    /// the text takes from its surroundings.
    /// </summary>
    int ReplaceText(int start, int length, string text, LibreRichTextFormat? format, LibreRichTextAction action);

    int ReplaceRtf(int start, int length, string rtf, LibreRichTextAction action);

    /// <summary>The format of a range, or of text typed at an empty one.</summary>
    LibreRichTextFormat GetFormat(int start, int length);

    void SetFormat(int start, int length, LibreRichTextFormat format);
    LibreRichTextParagraphFormat GetParagraphFormat(int start, int length);

    /// <summary>Changes every paragraph the range touches.</summary>
    void SetParagraphFormat(int start, int length, LibreRichTextParagraphFormat format);

    LibreRichTextAction? UndoAction { get; }
    LibreRichTextAction? RedoAction { get; }

    /// <summary>Undoes one step and returns the range it restored, or null when there is none.</summary>
    (int Start, int Length)? Undo();

    /// <inheritdoc cref="Undo"/>
    (int Start, int Length)? Redo();

    void ClearUndo();

    /// <summary>Makes later typing a separate undo step.</summary>
    void BreakTyping();

    /// <summary>Sets what lines are laid out against.</summary>
    /// <param name="width">Width for wrapping and alignment; zero means no limit.</param>
    /// <param name="scale">Pixels per point, including zoom.</param>
    void SetLayout(float width, float scale, bool wordWrap);

    float ContentWidth { get; }
    float ContentHeight { get; }
    int LineCount { get; }
    LibreRichTextLine GetLine(int line);
    int GetLineFromCaret(LibreRichTextCaret caret);

    /// <summary>The caret as a rectangle without width.</summary>
    RectangleF GetCaretBounds(LibreRichTextCaret caret);

    LibreRichTextCaret HitTest(PointF point);

    /// <param name="preferredX">The column vertical movement keeps. Pass back what the last one returned.</param>
    LibreRichTextCaret Move(LibreRichTextCaret caret, LibreRichTextMovement movement, ref float? preferredX);

    /// <summary>Draws what falls inside <paramref name="clip"/>.</summary>
    /// <param name="origin">Where the document's top left goes.</param>
    /// <param name="clip">Visible area in the coordinates of <paramref name="graphics"/>.</param>
    /// <param name="foreColor">The automatic text color.</param>
    void Draw(Graphics graphics, PointF origin, RectangleF clip, Color foreColor, LibreRichTextSelection? selection);
}
