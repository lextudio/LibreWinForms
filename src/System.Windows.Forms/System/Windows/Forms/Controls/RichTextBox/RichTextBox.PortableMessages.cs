// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;
using Windows.Win32.UI.Controls.Dialogs;
using Windows.Win32.UI.Controls.RichEdit;
using static Interop.Richedit;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class RichTextBox
{
    private const float TwipsPerPoint = 20f;

    /// <summary>Answers the rich edit messages that the properties and methods of this control send.</summary>
    private unsafe bool ProcessPortableMessage(ref Message m)
    {
        if (_portableDocument is not { } document)
        {
            return false;
        }

        // Reading the selection asks for the length, so the length cannot depend on the selection.
        if (m.MsgInternal == PInvokeCore.EM_GETTEXTLENGTHEX || m.MsgInternal == PInvokeCore.WM_GETTEXTLENGTH)
        {
            m.ResultInternal = (LRESULT)(nint)document.TextLength;
            return true;
        }

        nint wParam = m.WParamInternal == default ? 0 : unchecked((nint)m.WParamInternal.Value);
        nint lParam = m.LParamInternal.Value;
        GetSelectionStartAndLength(out int start, out int length);
        nint result = 0;
        switch (m.MsgInternal)
        {
            case PInvokeCore.EM_GETCHARFORMAT:
                FillCharFormat(ref *(CHARFORMAT2W*)lParam,
                    ((uint)wParam & PInvoke.SCF_SELECTION) != 0 ? GetPortableSelectionFormat() : document.DefaultFormat);
                break;
            case PInvokeCore.EM_SETCHARFORMAT:
                ApplyPortableFormat(ReadCharFormat(in *(CHARFORMAT2W*)lParam), (uint)wParam);
                result = 1;
                break;
            case PInvokeCore.EM_GETPARAFORMAT:
                FillParaFormat(ref *(PARAFORMAT*)lParam, document.GetParagraphFormat(start, length));
                break;
            case PInvokeCore.EM_SETPARAFORMAT:
                ApplyPortableParagraphFormat(ReadParaFormat(in *(PARAFORMAT*)lParam));
                result = 1;
                break;

            case PInvokeCore.EM_GETTEXTRANGE:
                result = CopyTextRange(document, in *(TEXTRANGE*)lParam);
                break;
            case PInvokeCore.EM_FINDTEXT:
                result = FindPortableText(document.Text, in *(FINDTEXTW*)lParam, (FINDREPLACE_FLAGS)(uint)wParam);
                break;
            case PInvokeCore.WM_SETTEXT:
                LoadPortableText(lParam == 0 ? string.Empty : new string((char*)lParam));
                RaisePortableTextChanged();
                result = 1;
                break;
            case PInvokeCore.WM_CLEAR:
                ReplacePortableRange(start, length, string.Empty, LibreRichTextAction.Delete, userInput: false);
                break;

            case PInvokeCore.EM_SETSEL:
                SelectPortableRange((int)wParam, (int)lParam);
                break;
            case PInvokeCore.EM_EXSETSEL:
                CHARRANGE range = *(CHARRANGE*)lParam;
                SelectPortableRange(range.cpMin, range.cpMax);
                break;
            case PInvokeCore.EM_SELECTIONTYPE:
                result = length switch
                {
                    0 => (int)RichTextBoxSelectionTypes.Empty,
                    1 => (int)RichTextBoxSelectionTypes.Text,
                    _ => (int)(RichTextBoxSelectionTypes.Text | RichTextBoxSelectionTypes.MultiChar),
                };
                break;
            case PInvokeCore.EM_SCROLLCARET:
                ScrollPortableCaretIntoView();
                break;

            case PInvokeCore.EM_CHARFROMPOS:
                result = HitTestPortableText(*(Point*)lParam).Position;
                break;
            case PInvokeCore.EM_POSFROMCHAR:
                *(Point*)wParam = GetPortablePosition((int)lParam);
                break;
            case PInvokeCore.EM_LINEFROMCHAR:
                result = GetPortableLine((int)wParam);
                break;
            case PInvokeCore.EM_EXLINEFROMCHAR:
                result = GetPortableLine((int)lParam);
                break;
            case PInvokeCore.EM_LINEINDEX:
                int line = wParam == -1 ? GetPortableLine(-1) : (int)wParam;
                result = line < UpdatePortableLayout().LineCount ? document.GetLine(line).Start : -1;
                break;
            case PInvokeCore.EM_GETLINECOUNT:
                result = UpdatePortableLayout().LineCount;
                break;

            case PInvokeCore.EM_GETZOOM:
                *(int*)wParam = _portableZoomNumerator;
                *(int*)lParam = _portableZoomDenominator;
                result = 1;
                break;
            case PInvokeCore.EM_SETZOOM:
                _portableZoomNumerator = (int)wParam;
                _portableZoomDenominator = (int)lParam;
                OnPortableLayoutChanged();
                result = 1;
                break;
            case PInvokeCore.EM_SETTARGETDEVICE:
                OnPortableLayoutChanged();
                result = 1;
                break;
            case PInvokeCore.EM_SETOPTIONS:
            case PInvokeCore.EM_SETBKGNDCOLOR:
                OnPortableLayoutChanged();
                break;
            case PInvokeCore.EM_GETLANGOPTIONS:
                result = (nint)_languageOption;
                break;

            case PInvokeCore.EM_CANUNDO:
                result = document.UndoAction is null ? 0 : 1;
                break;
            case PInvokeCore.EM_CANREDO:
                result = document.RedoAction is null ? 0 : 1;
                break;
            case PInvokeCore.EM_UNDO:
            case PInvokeCore.WM_UNDO:
                result = !ReadOnly && ApplyPortableHistory(document.Undo) ? 1 : 0;
                break;
            case PInvokeCore.EM_REDO:
                result = !ReadOnly && ApplyPortableHistory(document.Redo) ? 1 : 0;
                break;
            case PInvokeCore.EM_GETUNDONAME:
                result = (int)(document.UndoAction ?? LibreRichTextAction.Unknown);
                break;
            case PInvokeCore.EM_GETREDONAME:
                result = (int)(document.RedoAction ?? LibreRichTextAction.Unknown);
                break;
            case PInvokeCore.EM_EMPTYUNDOBUFFER:
                document.ClearUndo();
                break;

            case PInvokeCore.WM_COPY:
                CopyPortableRange();
                break;
            case PInvokeCore.WM_CUT:
                if (!ReadOnly && !IsPortableRangeProtected(start, length) && CopyPortableRange())
                {
                    ReplacePortableRange(start, length, string.Empty, LibreRichTextAction.Cut, userInput: true);
                }

                break;
            case PInvokeCore.WM_PASTE:
                PastePortableContent(format: null);
                break;
            case PInvokeCore.EM_PASTESPECIAL:
                PastePortableContent(DataFormats.GetFormat((int)wParam).Name);
                break;
            case PInvokeCore.EM_CANPASTE:
                result = CanPastePortableContent(wParam == 0 ? null : DataFormats.GetFormat((int)wParam).Name) ? 1 : 0;
                break;

            case PInvokeCore.EM_SETMODIFY:
                Modified = wParam != 0;
                break;

            // MaxLength, DetectUrls and LanguageOption are read from the properties, and events are raised directly.
            case PInvokeCore.EM_EXLIMITTEXT:
            case PInvokeCore.EM_SETEVENTMASK:
            case PInvokeCore.EM_AUTOURLDETECT:
            case PInvokeCore.EM_SETLANGOPTIONS:
            case PInvokeCore.EM_GETIMECOMPMODE:
                break;
            default:
                return false;
        }

        m.ResultInternal = (LRESULT)result;
        return true;
    }

    private static void FillCharFormat(ref CHARFORMAT2W target, LibreRichTextFormat format)
    {
        CFM_MASK mask = 0;
        CFE_EFFECTS effects = 0;
        if (format.FontFamily is { } family)
        {
            mask |= CFM_MASK.CFM_FACE | CFM_MASK.CFM_CHARSET;
            target.FaceName = family.AsSpan(0, Math.Min(family.Length, (int)PInvokeCore.LF_FACESIZE - 1));
            target.bCharSet = (byte)FONT_CHARSET.DEFAULT_CHARSET;
        }

        if (format.FontSize is { } size)
        {
            mask |= CFM_MASK.CFM_SIZE;
            target.yHeight = (int)MathF.Round(size * TwipsPerPoint);
        }

        AddEffect(format.Bold, CFM_MASK.CFM_BOLD, CFE_EFFECTS.CFE_BOLD);
        AddEffect(format.Italic, CFM_MASK.CFM_ITALIC, CFE_EFFECTS.CFE_ITALIC);
        AddEffect(format.Underline, CFM_MASK.CFM_UNDERLINE, CFE_EFFECTS.CFE_UNDERLINE);
        AddEffect(format.Strikeout, CFM_MASK.CFM_STRIKEOUT, CFE_EFFECTS.CFE_STRIKEOUT);
        AddEffect(format.Protected, CFM_MASK.CFM_PROTECTED, CFE_EFFECTS.CFE_PROTECTED);
        if (format.ForeColor is { } foreColor)
        {
            AddEffect(foreColor.IsEmpty, CFM_MASK.CFM_COLOR, CFE_EFFECTS.CFE_AUTOCOLOR);
            target.crTextColor = ColorTranslator.ToWin32(foreColor.IsEmpty ? SystemColors.WindowText : foreColor);
        }

        if (format.BackColor is { } backColor)
        {
            AddEffect(backColor.IsEmpty, CFM_MASK.CFM_BACKCOLOR, CFE_EFFECTS.CFE_AUTOBACKCOLOR);
            target.crBackColor = ColorTranslator.ToWin32(backColor.IsEmpty ? SystemColors.Window : backColor);
        }

        if (format.BaselineOffset is { } offset)
        {
            mask |= CFM_MASK.CFM_OFFSET;
            target.yOffset = (int)MathF.Round(offset * TwipsPerPoint);
        }

        target.dwMask = mask;
        target.dwEffects = effects;

        void AddEffect(bool? value, CFM_MASK bit, CFE_EFFECTS effect)
        {
            if (value is not { } known)
            {
                return;
            }

            mask |= bit;
            if (known)
            {
                effects |= effect;
            }
        }
    }

    private static LibreRichTextFormat ReadCharFormat(in CHARFORMAT2W source)
    {
        CFM_MASK mask = source.dwMask;
        CFE_EFFECTS effects = source.dwEffects;
        // SelectionBackColor asks for the automatic color with the effect alone.
        bool automaticBackColor = (effects & CFE_EFFECTS.CFE_AUTOBACKCOLOR) != 0
            && (mask == 0 || (mask & CFM_MASK.CFM_BACKCOLOR) != 0);
        return new LibreRichTextFormat
        {
            FontFamily = (mask & CFM_MASK.CFM_FACE) != 0 ? source.FaceName.ToString() : null,
            FontSize = (mask & CFM_MASK.CFM_SIZE) != 0 ? source.yHeight / TwipsPerPoint : null,
            Bold = Effect(CFM_MASK.CFM_BOLD, CFE_EFFECTS.CFE_BOLD),
            Italic = Effect(CFM_MASK.CFM_ITALIC, CFE_EFFECTS.CFE_ITALIC),
            Underline = Effect(CFM_MASK.CFM_UNDERLINE, CFE_EFFECTS.CFE_UNDERLINE),
            Strikeout = Effect(CFM_MASK.CFM_STRIKEOUT, CFE_EFFECTS.CFE_STRIKEOUT),
            Protected = Effect(CFM_MASK.CFM_PROTECTED, CFE_EFFECTS.CFE_PROTECTED),
            ForeColor = (mask & CFM_MASK.CFM_COLOR) == 0 ? null
                : (effects & CFE_EFFECTS.CFE_AUTOCOLOR) != 0 ? Color.Empty
                : ColorTranslator.FromWin32(source.crTextColor),
            BackColor = automaticBackColor ? Color.Empty
                : (mask & CFM_MASK.CFM_BACKCOLOR) != 0 ? ColorTranslator.FromWin32(source.crBackColor)
                : null,
            BaselineOffset = (mask & CFM_MASK.CFM_OFFSET) != 0 ? source.yOffset / TwipsPerPoint : null,
        };

        bool? Effect(CFM_MASK bit, CFE_EFFECTS effect) => (mask & bit) == 0 ? null : (effects & effect) != 0;
    }

    private static unsafe void FillParaFormat(ref PARAFORMAT target, LibreRichTextParagraphFormat format)
    {
        PFM mask = 0;
        if (format.Alignment is { } alignment)
        {
            mask |= PFM.ALIGNMENT;
            target.wAlignment = alignment switch
            {
                LibreRichTextAlignment.Right => PFA.RIGHT,
                LibreRichTextAlignment.Center => PFA.CENTER,
                LibreRichTextAlignment.Justify => PFA.JUSTIFY,
                _ => PFA.LEFT,
            };
        }

        if (format.Bullet is { } bullet)
        {
            mask |= PFM.NUMBERING;
            target.wNumbering = bullet ? PARAFORMAT_NUMBERING.PFN_BULLET : 0;
        }

        target.dxStartIndent = Length(format.StartIndent, PFM.STARTINDENT);
        target.dxOffset = Length(format.HangingIndent, PFM.OFFSET);
        target.dxRightIndent = Length(format.RightIndent, PFM.RIGHTINDENT);
        if (format.Tabs is { } tabs)
        {
            mask |= PFM.TABSTOPS;
            target.cTabCount = (short)Math.Min(tabs.Count, (int)PInvoke.MAX_TAB_STOPS);
            for (int i = 0; i < target.cTabCount; i++)
            {
                target.rgxTabs[i] = (int)MathF.Round(tabs[i] * TwipsPerPoint);
            }
        }

        target.dwMask = mask;

        int Length(float? value, PFM bit)
        {
            if (value is not { } points)
            {
                return 0;
            }

            mask |= bit;
            return (int)MathF.Round(points * TwipsPerPoint);
        }
    }

    private static unsafe LibreRichTextParagraphFormat ReadParaFormat(in PARAFORMAT source)
    {
        PFM mask = source.dwMask;
        float[]? tabs = null;
        if ((mask & PFM.TABSTOPS) != 0)
        {
            tabs = new float[source.cTabCount];
            for (int i = 0; i < tabs.Length; i++)
            {
                // The high byte holds the tab's alignment and leader.
                tabs[i] = (source.rgxTabs[i] & 0xFFFFFF) / TwipsPerPoint;
            }
        }

        return new LibreRichTextParagraphFormat
        {
            Alignment = (mask & PFM.ALIGNMENT) == 0 ? null : source.wAlignment switch
            {
                PFA.RIGHT => LibreRichTextAlignment.Right,
                PFA.CENTER => LibreRichTextAlignment.Center,
                PFA.JUSTIFY => LibreRichTextAlignment.Justify,
                _ => LibreRichTextAlignment.Left,
            },
            Bullet = (mask & PFM.NUMBERING) == 0 ? null : source.wNumbering == PARAFORMAT_NUMBERING.PFN_BULLET,
            StartIndent = (mask & PFM.STARTINDENT) == 0 ? null : source.dxStartIndent / TwipsPerPoint,
            HangingIndent = (mask & PFM.OFFSET) == 0 ? null : source.dxOffset / TwipsPerPoint,
            RightIndent = (mask & PFM.RIGHTINDENT) == 0 ? null : source.dxRightIndent / TwipsPerPoint,
            Tabs = tabs,
        };
    }

    private static unsafe int CopyTextRange(ILibreRichTextDocument document, in TEXTRANGE range)
    {
        int start = Math.Clamp(range.chrg.cpMin, 0, document.TextLength);
        int end = range.chrg.cpMax < 0 ? document.TextLength : Math.Clamp(range.chrg.cpMax, start, document.TextLength);
        string text = document.GetText(start, end - start);
        char* buffer = (char*)range.lpstrText;
        text.CopyTo(new Span<char>(buffer, text.Length));
        buffer[text.Length] = '\0';
        return text.Length;
    }

    private static unsafe int FindPortableText(string text, in FINDTEXTW request, FINDREPLACE_FLAGS flags)
    {
        string value = new(request.lpstrText);
        if (value.Length == 0)
        {
            return -1;
        }

        // A search upwards starts at cpMin and ends at the smaller cpMax.
        bool down = (flags & FINDREPLACE_FLAGS.FR_DOWN) != 0;
        int first = Bound(request.chrg.cpMin), last = Bound(request.chrg.cpMax);
        int start = Math.Min(first, last), end = Math.Max(first, last);
        StringComparison comparison = (flags & FINDREPLACE_FLAGS.FR_MATCHCASE) != 0
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        while (end - start >= value.Length)
        {
            ReadOnlySpan<char> range = text.AsSpan(start, end - start);
            int index = down ? range.IndexOf(value, comparison) : range.LastIndexOf(value, comparison);
            if (index < 0)
            {
                return -1;
            }

            index += start;
            if ((flags & FINDREPLACE_FLAGS.FR_WHOLEWORD) == 0 || IsWord(index, index + value.Length))
            {
                return index;
            }

            if (down)
            {
                start = index + 1;
            }
            else
            {
                end = index + value.Length - 1;
            }
        }

        return -1;

        int Bound(int position) => position < 0 ? text.Length : Math.Min(position, text.Length);

        bool IsWord(int from, int to)
            => (from == 0 || GetPortableCharClass(text[from - 1]) != PortableCharClass.Word)
                && (to == text.Length || GetPortableCharClass(text[to]) != PortableCharClass.Word);
    }
}
#endif
