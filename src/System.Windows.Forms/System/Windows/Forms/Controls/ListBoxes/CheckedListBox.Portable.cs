// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

public partial class CheckedListBox
{
    private protected override int PortableRowHeight => ItemHeight;

    private protected override bool TryPaintPortableRow(Graphics graphics, Rectangle row, int index, bool selected)
    {
        PaintPortableRowByOwner(graphics, row, index, selected);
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
