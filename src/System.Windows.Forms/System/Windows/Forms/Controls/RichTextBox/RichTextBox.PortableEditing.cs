// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Text;
using LibreWinForms.Platform;
using Windows.Win32.UI.Controls.RichEdit;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class RichTextBox
{
    private enum PortableCharClass { Space, Word, Symbol, Break }

    private readonly record struct PortableHandleState(int SelectionStart, int SelectionLength, bool Modified);

    private ILibreRichTextDocument? _portableDocument;

    // Format chosen at an empty selection, for the text that is inserted there next.
    private LibreRichTextFormat? _portablePendingFormat;
    private bool _portableEditing;

    // The two halves of a surrogate pair arrive as separate characters but are one edit.
    private char _portableHighSurrogate;
    private bool _portableCreating;

    private protected override bool SupportsPortableTextUndo => true;

    internal override string WindowText
    {
        get => _portableDocument?.Text ?? base.WindowText;
        set
        {
            if (_portableDocument is null)
            {
                base.WindowText = value;
                return;
            }

            LoadPortableText(value ?? string.Empty);
            Invalidate();
        }
    }

    /// <summary>Creates the document before the handle's other settings need one. Returns whether it is new.</summary>
    private bool BeginPortableHandleCreation(out PortableHandleState state)
    {
        GetPortableSourceSelection(out int start, out int length);
        state = new PortableHandleState(start, length, Modified);
        if (_portableDocument is not null)
        {
            return false;
        }

        if (LibrePlatform.Current.TextRenderer is not ILibreRichTextService service)
        {
            throw new PlatformNotSupportedException("RichTextBox requires a text renderer that provides rich-text documents.");
        }

        _portableCreating = true;
        _portableDocument = service.CreateRichTextDocument();
        _portableDocument.SetDefaultFormat(ToPortableFormat(Font));
        return true;
    }

    private void EndPortableHandleCreation(bool created, PortableHandleState state)
    {
        _portableCreating = false;
        if (created)
        {
            Modified = state.Modified;
        }

        // Loading the content moved the selection to the start.
        SelectInternal(state.SelectionStart, state.SelectionLength, -1);
    }

    private void ReleasePortableDocument()
    {
        _portableCaretTimer?.Dispose();
        _portableCaretTimer = null;
        EndPortablePointer();
        // Recreating the window, for example for another border, keeps the document with its formats as it is.
        if (RecreatingHandle || _portableDocument is not { } document)
        {
            return;
        }

        _textRtf = document.TextLength == 0 ? null : document.GetRtf();
        _portableDocument = null;
        _portablePendingFormat = null;
        document.Dispose();
    }

    protected override void OnFontChanged(EventArgs e)
    {
        if (_portableDocument is not null && !RecreatingHandle)
        {
            ApplyPortableFormat(ToPortableFormat(Font), PInvoke.SCF_ALL);
        }

        base.OnFontChanged(e);
    }

    private static LibreRichTextFormat ToPortableFormat(Font font) => new()
    {
        FontFamily = font.FontFamily.Name,
        FontSize = font.SizeInPoints,
        Bold = font.Bold,
        Italic = font.Italic,
        Underline = font.Underline,
        Strikeout = font.Strikeout,
    };

    // ---- Content

    private string StreamOut(uint flags)
    {
        ILibreRichTextDocument document = _portableDocument!;
        bool selection = (flags & PInvoke.SFF_SELECTION) != 0;
        GetSelectionStartAndLength(out int start, out int length);
        if ((flags & PInvoke.SF_RTF) != 0)
        {
            return selection ? document.GetRtf(start, length) : document.GetRtf();
        }

        return selection ? document.GetText(start, length) : document.Text;
    }

    private void StreamOut(Stream data, uint flags, bool includeCrLfs)
    {
        ForceHandleCreate();
        string text = StreamOut(flags);
        bool rtf = (flags & PInvoke.SF_RTF) != 0;
        if (!rtf && includeCrLfs)
        {
            text = text.Replace("\n", "\r\n");
        }

        // RTF is ASCII; plain text without a requested encoding is UTF-8, the ANSI code page outside Windows.
        data.Write((flags & PInvoke.SF_UNICODE) != 0 && !rtf ? Encoding.Unicode.GetBytes(text) : new UTF8Encoding(false).GetBytes(text));
    }

    private void StreamIn(Stream data, uint flags)
    {
        ForceHandleCreate();
        using MemoryStream buffer = new();
        data.CopyTo(buffer);
        ReadOnlySpan<byte> bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        string text;
        if ((flags & PInvoke.SF_RTF) != 0)
        {
            text = DecodeRtfBytes(bytes);
        }
        else
        {
            Encoding encoding = (flags & PInvoke.SF_UNICODE) != 0 ? Encoding.Unicode : Encoding.UTF8;
            ReadOnlySpan<byte> preamble = encoding.Preamble;
            text = encoding.GetString(bytes.StartsWith(preamble) ? bytes[preamble.Length..] : bytes);
        }

        LoadPortableContent(text, flags);
        if ((flags & PInvoke.SF_RTF) != 0)
        {
            RaisePortableTextChanged();
        }

        Modified = true;
    }

    /// <summary>Writes bytes outside ASCII as RTF escapes, which the reader decodes with the code page in effect.</summary>
    private static string DecodeRtfBytes(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(bytes.Length);
        foreach (byte value in bytes)
        {
            if (value < 0x80)
            {
                text.Append((char)value);
            }
            else
            {
                text.Append("\\'").Append(value.ToString("x2"));
            }
        }

        return text.ToString();
    }

    /// <summary>
    ///  Replaces the content or the selection, as streaming into the native control does. Replacing the whole content
    ///  with RTF does not raise TextChanged; the caller does that.
    /// </summary>
    private void LoadPortableContent(string text, uint flags)
    {
        bool rtf = (flags & PInvoke.SF_RTF) != 0;
        if (rtf && !text.StartsWith(SZ_RTF_TAG, StringComparison.Ordinal))
        {
            throw new ArgumentException(SR.InvalidFileFormat);
        }

        if ((flags & PInvoke.SFF_SELECTION) != 0)
        {
            GetSelectionStartAndLength(out int start, out int length);
            if (rtf)
            {
                ReplacePortableRangeWithRtf(start, length, text, LibreRichTextAction.Unknown);
            }
            else
            {
                ReplacePortableRange(start, length, text, LibreRichTextAction.Unknown, userInput: false);
            }

            return;
        }

        if (rtf)
        {
            EditPortableDocument(document =>
            {
                document.LoadRtf(text);
                return 0;
            });
            Modified = true;
        }
        else
        {
            LoadPortableText(text);
            RaisePortableTextChanged();
        }
    }

    private void LoadPortableText(string text) => EditPortableDocument(document =>
    {
        document.LoadText(text);
        if (RightToLeft == RightToLeft.Yes)
        {
            document.SetParagraphFormat(0, document.TextLength, new LibreRichTextParagraphFormat { RightToLeft = true });
            document.ClearUndo();
        }

        return 0;
    });

    private string GetTextEx(GETTEXTEX_FLAGS flags = GETTEXTEX_FLAGS.GT_DEFAULT)
        => StreamOut(flags.HasFlag(GETTEXTEX_FLAGS.GT_SELECTION) ? PInvoke.SFF_SELECTION | PInvoke.SF_TEXT : PInvoke.SF_TEXT);

    // ---- Editing

    /// <summary>Runs an edit and puts the caret where it returns.</summary>
    private void EditPortableDocument(Func<ILibreRichTextDocument, int> edit)
    {
        int caret = edit(_portableDocument!);
        _portablePendingFormat = null;
        _portableEditing = true;
        try
        {
            SelectInternal(caret, 0, -1);
        }
        finally
        {
            _portableEditing = false;
        }

        OnPortableLayoutChanged();
    }

    private void RaisePortableTextChanged()
    {
        if (!_portableCreating && CanRaiseTextChangedEvent)
        {
            OnTextChanged(EventArgs.Empty);
        }
    }

    private void CompletePortableEdit(Func<ILibreRichTextDocument, int> edit)
    {
        EditPortableDocument(edit);
        Modified = true;
        if (Focused)
        {
            ScrollPortableCaretIntoView();
        }

        RaisePortableTextChanged();
    }

    private bool ReplacePortableRange(int start, int length, string text, LibreRichTextAction action, bool userInput)
    {
        if (userInput)
        {
            string limited = LimitPortableInput(text, length);
            if (limited.Length == 0 && text.Length != 0)
            {
                // Input that does not fit must not delete the selection either.
                return false;
            }

            text = limited;
            if (IsPortableRangeProtected(start, length))
            {
                OnProtected(EventArgs.Empty);
                ProtectedError = false;
                return false;
            }
        }

        if (length == 0 && text.Length == 0)
        {
            return false;
        }

        LibreRichTextFormat? format = length == 0 ? _portablePendingFormat : null;
        if (userInput && length == 0)
        {
            // Text typed after protected text is not protected itself.
            format = (format ?? new LibreRichTextFormat()) with { Protected = format?.Protected ?? false };
        }

        CompletePortableEdit(document => start + document.ReplaceText(start, length, text, format, action));
        return true;
    }

    private void ReplacePortableRangeWithRtf(int start, int length, string rtf, LibreRichTextAction action)
        => CompletePortableEdit(document => start + document.ReplaceRtf(start, length, rtf, action));

    private string LimitPortableInput(string text, int replacedLength)
    {
        int available = MaxLength == 0 ? int.MaxValue : Math.Max(0, MaxLength - (TextLength - replacedLength));
        if (text.Length <= available)
        {
            return text;
        }

        // Do not cut a surrogate pair in half.
        return text[..(available > 0 && char.IsHighSurrogate(text[available - 1]) ? available - 1 : available)];
    }

    private bool IsPortableRangeProtected(int start, int length)
    {
        ILibreRichTextDocument document = _portableDocument!;
        return length > 0
            ? document.GetFormat(start, length).Protected != false
            : start > 0 && start < document.TextLength && document.GetFormat(start - 1, 2).Protected == true;
    }

    private bool ApplyPortableHistory(Func<(int Start, int Length)?> step)
    {
        if (step() is not { } range)
        {
            return false;
        }

        _portablePendingFormat = null;
        SelectInternal(range.Start, range.Length, -1);
        OnPortableLayoutChanged();
        Modified = true;
        ScrollPortableCaretIntoView();
        RaisePortableTextChanged();
        return true;
    }

    private LibreRichTextFormat GetPortableSelectionFormat()
    {
        GetSelectionStartAndLength(out int start, out int length);
        LibreRichTextFormat format = _portableDocument!.GetFormat(start, length);
        return length == 0 && _portablePendingFormat is { } pending ? Merge(format, pending) : format;
    }

    private static LibreRichTextFormat Merge(LibreRichTextFormat format, LibreRichTextFormat change) => new()
    {
        FontFamily = change.FontFamily ?? format.FontFamily,
        FontSize = change.FontSize ?? format.FontSize,
        Bold = change.Bold ?? format.Bold,
        Italic = change.Italic ?? format.Italic,
        Underline = change.Underline ?? format.Underline,
        Strikeout = change.Strikeout ?? format.Strikeout,
        Protected = change.Protected ?? format.Protected,
        ForeColor = change.ForeColor ?? format.ForeColor,
        BackColor = change.BackColor ?? format.BackColor,
        BaselineOffset = change.BaselineOffset ?? format.BaselineOffset,
    };

    private void ApplyPortableFormat(LibreRichTextFormat format, uint scope)
    {
        ILibreRichTextDocument document = _portableDocument!;
        if ((scope & PInvoke.SCF_SELECTION) != 0)
        {
            GetSelectionStartAndLength(out int start, out int length);
            if (length == 0)
            {
                _portablePendingFormat = _portablePendingFormat is { } pending ? Merge(pending, format) : format;
                return;
            }

            document.SetFormat(start, length, format);
            Modified = true;
        }
        else
        {
            document.SetDefaultFormat(format);
            if ((scope & PInvoke.SCF_ALL) != 0 && document.TextLength > 0)
            {
                document.SetFormat(0, document.TextLength, format);
            }
        }

        OnPortableLayoutChanged();
    }

    private void ApplyPortableParagraphFormat(LibreRichTextParagraphFormat format)
    {
        GetSelectionStartAndLength(out int start, out int length);
        _portableDocument!.SetParagraphFormat(start, length, format);
        Modified = true;
        OnPortableLayoutChanged();
    }

    // ---- Clipboard

    private bool CopyPortableRange()
    {
        GetSelectionStartAndLength(out int start, out int length);
        if (length == 0)
        {
            return false;
        }

        try
        {
            DataObject data = new();
            data.SetData(DataFormats.Rtf, _portableDocument!.GetRtf(start, length));
            data.SetData(DataFormats.UnicodeText, _portableDocument.GetText(start, length).Replace("\n", Environment.NewLine));
            Clipboard.SetDataObject(data, copy: true);
            return true;
        }
        catch (Exception ex) when (!ex.IsCriticalException())
        {
            // Nothing may be cut when the clipboard did not take it.
            return false;
        }
    }

    private static string? GetPortableClipboardContent(string format)
    {
        try
        {
            return Clipboard.GetTypedDataIfAvailable<string>(format);
        }
        catch (Exception ex) when (!ex.IsCriticalException())
        {
            return null;
        }
    }

    private static bool IsPortableTextFormat(string format)
        => format == DataFormats.UnicodeText || format == DataFormats.Text || format == DataFormats.StringFormat;

    private bool CanPastePortableContent(string? format)
    {
        if (ReadOnly || (format is not null && format != DataFormats.Rtf && !IsPortableTextFormat(format)))
        {
            return false;
        }

        return (format != DataFormats.Rtf && GetPortableClipboardContent(DataFormats.UnicodeText) is not null)
            || ((format is null || format == DataFormats.Rtf) && GetPortableClipboardContent(DataFormats.Rtf) is not null);
    }

    private void PastePortableContent(string? format)
    {
        if (ReadOnly)
        {
            return;
        }

        GetSelectionStartAndLength(out int start, out int length);
        if (format is null || format == DataFormats.Rtf)
        {
            string? rtf = GetPortableClipboardContent(DataFormats.Rtf)?.TrimEnd('\0');
            if (rtf?.StartsWith(SZ_RTF_TAG, StringComparison.Ordinal) == true)
            {
                if (IsPortableRangeProtected(start, length))
                {
                    OnProtected(EventArgs.Empty);
                    ProtectedError = false;
                    return;
                }

                // Formatted content cannot be cut to a length, so over the limit only plain text is pasted.
                using ILibreRichTextDocument content = ((ILibreRichTextService)LibrePlatform.Current.TextRenderer).CreateRichTextDocument();
                content.LoadRtf(rtf);
                if (MaxLength == 0 || TextLength - length + content.TextLength <= MaxLength)
                {
                    ReplacePortableRangeWithRtf(start, length, rtf, LibreRichTextAction.Paste);
                    return;
                }
            }

            if (format is not null)
            {
                return;
            }
        }
        else if (!IsPortableTextFormat(format))
        {
            return;
        }

        if (GetPortableClipboardContent(DataFormats.UnicodeText) is not { } text)
        {
            return;
        }

        int end = text.IndexOf('\0');
        text = (end < 0 ? text : text[..end]).ReplaceLineEndings("\n");
        ReplacePortableRange(start, length, text, LibreRichTextAction.Paste, userInput: true);
    }

    // ---- Keyboard

    protected override bool IsInputKey(Keys keyData)
    {
        // Rich edit asks for every key, so Enter and the arrows do not reach the dialog.
        if ((keyData & Keys.Alt) == 0)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Left or Keys.Right or Keys.Up or Keys.Down:
                case Keys.Return when Multiline:
                    return true;
            }
        }

        return base.IsInputKey(keyData);
    }

    internal override bool ProcessPortableTranslatedKey(ref Message message)
    {
        if (message.MsgInternal == PInvokeCore.WM_KEYDOWN
            && (Keys)(int)message.WParamInternal == Keys.Return
            && Multiline
            && (ModifierKeys & ~Keys.Shift) == Keys.None
            && !IsPortableKeyPressSuppressed)
        {
            ProcessPortableCharacter('\r');
            SuppressPortableKeyPress();
            return true;
        }

        return base.ProcessPortableTranslatedKey(ref message);
    }

    internal override bool ProcessPortableDefaultKeyMessage(ref Message message)
    {
        if (message.MsgInternal == PInvokeCore.WM_KEYDOWN
            && ProcessPortableClipboardShortcut((Keys)(int)message.WParamInternal | ModifierKeys))
        {
            return true;
        }

        if (_portableDocument is null)
        {
            return false;
        }

        if (message.MsgInternal == PInvokeCore.WM_CHAR)
        {
            InsertPortableCharacter((char)(int)message.WParamInternal);
            return true;
        }

        if (message.MsgInternal != PInvokeCore.WM_KEYDOWN)
        {
            return false;
        }

        Keys keyData = (Keys)(int)message.WParamInternal | ModifierKeys;
        if (MovePortableCaret(keyData))
        {
            return true;
        }

        switch (keyData)
        {
            case Keys.Control | Keys.A:
                SelectAll();
                return true;
            case Keys.Control | Keys.Y:
                Redo();
                return true;
            case Keys.Delete:
            case Keys.Control | Keys.Delete:
                DeletePortableText(backwards: false, word: keyData != Keys.Delete);
                SuppressPortableKeyPress();
                return true;
            case Keys.Control | Keys.Back:
                DeletePortableText(backwards: true, word: true);
                SuppressPortableKeyPress();
                return true;
            case Keys.Control | Keys.L when !ReadOnly:
                ApplyPortableParagraphFormat(new() { Alignment = LibreRichTextAlignment.Left });
                return true;
            case Keys.Control | Keys.R when !ReadOnly:
                ApplyPortableParagraphFormat(new() { Alignment = LibreRichTextAlignment.Right });
                return true;
            case Keys.Control | Keys.E when !ReadOnly:
                ApplyPortableParagraphFormat(new() { Alignment = LibreRichTextAlignment.Center });
                return true;
            case Keys.Control | Keys.J when !ReadOnly:
                ApplyPortableParagraphFormat(new() { Alignment = LibreRichTextAlignment.Justify });
                return true;
            default:
                return false;
        }
    }

    private void InsertPortableCharacter(char character)
    {
        if (ReadOnly)
        {
            return;
        }

        char highSurrogate = _portableHighSurrogate;
        _portableHighSurrogate = char.IsHighSurrogate(character) ? character : '\0';
        if (_portableHighSurrogate != '\0')
        {
            return;
        }

        if (character == '\b')
        {
            DeletePortableText(backwards: true, word: false);
            return;
        }

        string text;
        if (character == '\r')
        {
            if (!Multiline)
            {
                return;
            }

            text = "\n";
        }
        else if (char.IsControl(character) && !(character == '\t' && Multiline && AcceptsTab))
        {
            return;
        }
        else if (char.IsLowSurrogate(character))
        {
            if (highSurrogate == '\0')
            {
                return;
            }

            text = new string([highSurrogate, character]);
        }
        else
        {
            text = character.ToString();
        }

        GetSelectionStartAndLength(out int start, out int length);
        ReplacePortableRange(start, length, text, LibreRichTextAction.Typing, userInput: true);
    }

    private void DeletePortableText(bool backwards, bool word)
    {
        if (ReadOnly)
        {
            return;
        }

        ILibreRichTextDocument document = _portableDocument!;
        GetSelectionStartAndLength(out int start, out int length);
        if (length == 0)
        {
            string text = document.Text;
            if (backwards && (start == 0 || text[start - 1] == '\n') && document.GetParagraphFormat(start, 0).Bullet == true)
            {
                // At the start of a list item, Backspace first takes it out of the list.
                ApplyPortableParagraphFormat(new() { Bullet = false, HangingIndent = 0 });
                return;
            }

            int other = word ? FindPortableWord(text, start, backwards)
                : backwards ? Math.Max(0, start - (start > 1 && char.IsSurrogatePair(text, start - 2) ? 2 : 1))
                : Math.Min(text.Length, start + (start + 1 < text.Length && char.IsSurrogatePair(text, start) ? 2 : 1));
            length = Math.Abs(other - start);
            start = Math.Min(start, other);
        }

        if (length > 0)
        {
            ReplacePortableRange(start, length, string.Empty, LibreRichTextAction.Delete, userInput: true);
        }
    }

    private static PortableCharClass GetPortableCharClass(char character)
        => character == '\n' ? PortableCharClass.Break
            : char.IsWhiteSpace(character) ? PortableCharClass.Space
            : char.IsLetterOrDigit(character) || character == '_' || char.IsSurrogate(character)
                || char.GetUnicodeCategory(character) is Globalization.UnicodeCategory.NonSpacingMark ? PortableCharClass.Word
            : PortableCharClass.Symbol;

    /// <summary>The start of the next word, or of the one before <paramref name="position"/>.</summary>
    internal static int FindPortableWord(string text, int position, bool backwards)
    {
        if (backwards)
        {
            while (position > 0 && GetPortableCharClass(text[position - 1]) == PortableCharClass.Space)
            {
                position--;
            }

            return position == 0 ? 0 : GetPortableClassStart(text, position);
        }

        if (position < text.Length)
        {
            position = GetPortableClassEnd(text, position);
            while (position < text.Length && GetPortableCharClass(text[position]) == PortableCharClass.Space)
            {
                position++;
            }
        }

        return position;
    }

    private static int GetPortableClassStart(string text, int position)
    {
        PortableCharClass kind = GetPortableCharClass(text[--position]);
        while (kind != PortableCharClass.Break && position > 0 && GetPortableCharClass(text[position - 1]) == kind)
        {
            position--;
        }

        return position;
    }

    private static int GetPortableClassEnd(string text, int position)
    {
        PortableCharClass kind = GetPortableCharClass(text[position++]);
        while (kind != PortableCharClass.Break && position < text.Length && GetPortableCharClass(text[position]) == kind)
        {
            position++;
        }

        return position;
    }
}
#endif
