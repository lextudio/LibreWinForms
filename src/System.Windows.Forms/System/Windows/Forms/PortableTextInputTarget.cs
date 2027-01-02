// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using LibreWinForms.Platform;

namespace System.Windows.Forms;

/// <summary>What the input method has to know of the control with the focus in a tree of controls, and its composition there.</summary>
internal sealed class PortableTextInputTarget : ILibreTextInputEvents
{
    private readonly Func<Control?> _getRoot;
    // The box showing a composition, which keeps it until told it is over even if the focus has moved.
    private WeakReference<Control>? _composing;

    internal PortableTextInputTarget(Func<Control?> getRoot) => _getRoot = getRoot;

    public bool TryGetTextInput(out LibreTextInput input)
    {
        input = default;
        if (TryGetTextEditor(out Control? root) is not { } editor)
            return false;

        System.Drawing.RectangleF caret;
        bool password, multiline;
        object target = editor;
        if (editor is TextBoxBase textBox)
        {
            multiline = textBox.Multiline;
            if (!textBox.TryGetPortableTextInputCaret(out caret, out password))
                return false;
        }
        else if (editor is DataGridView grid)
        {
            password = multiline = false;
            if (!grid.TryGetPortableTextInputCaret(out caret))
                return false;
        }
        else if (!((ILibreContentControl)editor).TryGetTextInput(out target, out caret, out password, out multiline))
        {
            return false;
        }

        // Composing in a cell puts it into editing. Its text box is the same place to the input method.
        if ((editor as DataGridView ?? (editor as IDataGridViewEditingControl)?.EditingControlDataGridView)?.CurrentCell is { } cell)
            target = cell;

        // The window's input coordinates are the root's client coordinates.
        System.Drawing.Point origin = root!.PointToClient(editor.PointToScreen(System.Drawing.Point.Empty));
        input = new LibreTextInput(target, origin.X + caret.X, origin.Y + caret.Y, caret.Width, caret.Height,
            password, multiline);
        return true;
    }

    private Control? TryGetTextEditor(out Control? root)
    {
        root = _getRoot();
        return root is { PortableHasWindowFocus: true, PortableFocusedControl: { } focused }
            && focused is TextBoxBase or ILibreContentControl or DataGridView ? focused : null;
    }

    private static void ShowComposition(Control? editor, string text, int caret)
    {
        if (editor is TextBoxBase textBox)
            textBox.SetPortableComposition(text, caret);
        else if (editor is ILibreContentControl content && !editor.IsDisposed)
            content.SetComposition(text, caret);
    }

    public void SetComposition(string text, int caret)
    {
        Control? target = null;
        if (text.Length == 0)
        {
            _composing?.TryGetTarget(out target);
            _composing = null;
        }
        else if (TryGetTextInput(out _) && TryGetTextEditor(out _) is { } focused)
        {
            if (focused is DataGridView grid)
            {
                grid.BeginPortableTextInput();
                if (TryGetTextEditor(out _) is not { } editor || editor == grid)
                    return;
                focused = editor;
            }

            if (_composing is not null && _composing.TryGetTarget(out Control? previous) && previous != focused)
                ShowComposition(previous, string.Empty, -1);
            _composing = new(focused);
            target = focused;
        }

        ShowComposition(target, text, caret);
    }
}
#endif
