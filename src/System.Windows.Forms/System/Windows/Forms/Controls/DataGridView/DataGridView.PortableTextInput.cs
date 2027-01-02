// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class DataGridView
{
    /// <summary>Where the input method composes in the current cell when typing would begin to edit it.</summary>
    internal bool TryGetPortableTextInputCaret(out RectangleF caret)
    {
        caret = default;
        if (!Enabled || !Focused || _ptCurrentCell.X == -1 || IsCurrentCellInEditMode
            || EditMode is not (DataGridViewEditMode.EditOnKeystroke or DataGridViewEditMode.EditOnKeystrokeOrF2)
            || CurrentCellInternal is not { EditType: not null } cell
            || !ColumnEditable(_ptCurrentCell.X) || IsSharedCellReadOnly(cell, _ptCurrentCell.Y)
            || !cell.KeyEntersEditMode(new KeyEventArgs(Keys.ProcessKey)))
        {
            return false;
        }

        Rectangle bounds = GetCellDisplayRectangle(_ptCurrentCell.X, _ptCurrentCell.Y, cutOverflow: true);
        if (bounds.IsEmpty)
            return false;

        int height = Math.Min(bounds.Height, cell.InheritedStyle.Font.Height);
        caret = new RectangleF(bounds.X + 3, bounds.Y + ((bounds.Height - height) / 2), 1, height);
        return true;
    }

    /// <summary>Windows sends this key when the input method takes one, and the grid begins to edit as on any other key.</summary>
    internal void BeginPortableTextInput()
    {
        Message key = Message.Create(Handle, (int)PInvokeCore.WM_KEYDOWN, (nint)Keys.ProcessKey, 0);
        ProcessPortableKeyMessage(ref key);
    }
}
#endif
