// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class CheckedListBox
{
    private protected override int PortableRowHeight => ItemHeight;

    // On Windows the list box asks its owner to draw each row, with these states.
    private protected override bool TryPaintPortableRow(Graphics graphics, Rectangle row, int index, bool selected)
    {
        DrawItemState state = DrawItemState.None;
        if (selected)
            state |= DrawItemState.Selected;
        if (!Enabled)
            state |= DrawItemState.Disabled;
        if (selected && Focused)
            state |= DrawItemState.Focus;
        if (!ShowPortableNativeFocusCues)
            state |= DrawItemState.NoFocusRect;

        using (SolidBrush brush = new(BackColor))
            graphics.FillRectangle(brush, row);
        using DrawItemEventArgs e = new(graphics, Font, row, index, state, ForeColor, BackColor);
        OnDrawItem(e);
        return true;
    }

    // A press on the row that was selected before toggles it, as does any press with CheckOnClick.
    private protected override void OnPortableRowPressed(int previousIndex)
    {
        _lastSelected = previousIndex;
        LbnSelChange();
    }
}
#endif
