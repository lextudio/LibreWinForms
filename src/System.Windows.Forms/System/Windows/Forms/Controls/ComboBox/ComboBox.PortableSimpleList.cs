// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Windows.Forms.VisualStyles;

namespace System.Windows.Forms;

public partial class ComboBox
{
    // The list below the text of a Simple combo box. Its rows follow Items by the calls that go to the native list on Windows.
    private PortableComboBoxEditorList? _portableSimpleList;
    private int _portableSimpleSyncDepth;

    private void EnsurePortableSimpleList()
    {
        if (DropDownStyle != ComboBoxStyle.Simple || !IsHandleCreated || IsDisposed || Disposing || _portableSimpleList is not null)
            return;
        PortableComboBoxEditorList list = new()
        {
            BorderStyle = VisualStyleRenderer.IsSupported ? BorderStyle.Fixed3D : BorderStyle.FixedSingle,
            IntegralHeight = IntegralHeight,
            DrawMode = DrawMode,
            TabStop = false,
        };
        if (DrawMode != DrawMode.Normal)
            list.ItemHeight = ItemHeight;
        list.DrawItem += (_, e) => OnDrawItem(e);
        list.MeasureItem += (_, e) => OnMeasureItem(e);
        list.SelectedIndexChanged += PortableSimpleSelectionChanged;
        list.MouseDown += (_, _) =>
        {
            // The text has the focus, also while the list is used.
            if (!Focused)
                Focus();
        };
        _portableSimpleList = list;
        SyncPortableChildColors(list);
        if (_itemsCollection is { } items)
        {
            foreach (object item in items)
                list.Items.Add(GetItemText(item) ?? string.Empty);
        }

        SyncPortableSimpleSelection();
        Controls.Add(list);
        LayoutPortableSimpleList();
    }

    private void DisposePortableSimpleList()
    {
        PortableComboBoxEditorList? list = _portableSimpleList;
        _portableSimpleList = null;
        list?.Dispose();
    }

    private void LayoutPortableSimpleList()
    {
        if (_portableSimpleList is not { IsDisposed: false } list)
            return;
        int top = GetPortableComboBoxBounds().Height;
        int height = ClientSize.Height - top;
        list.Visible = height > 0;
        if (height > 0)
            list.Bounds = new Rectangle(0, top, ClientSize.Width, height);
    }

    /// <summary>Adds a row at an index, or at the end for -1.</summary>
    private void InsertPortableSimpleItem(int index, object item)
    {
        if (_portableSimpleList is not { } list)
            return;
        ChangePortableSimpleList(() =>
        {
            string text = GetItemText(item) ?? string.Empty;
            if (index < 0)
                list.Items.Add(text);
            else
                list.Items.Insert(Math.Min(index, list.Items.Count), text);
        });
        SyncPortableSimpleSelection();
    }

    /// <summary>Removes the row at an index, or all rows for -1.</summary>
    private void RemovePortableSimpleItem(int index)
    {
        if (_portableSimpleList is not { } list)
            return;
        ChangePortableSimpleList(() =>
        {
            if (index < 0)
                list.Items.Clear();
            else if (index < list.Items.Count)
                list.Items.RemoveAt(index);
        });
    }

    private void SyncPortableSimpleSelection()
    {
        // While Items are filled again, the selected row can be one that is still to come.
        if (_portableSimpleList is { } list && _selectedIndex < list.Items.Count && list.SelectedIndex != _selectedIndex)
            ChangePortableSimpleList(() => list.SelectedIndex = _selectedIndex);
    }

    private void ChangePortableSimpleList(Action change)
    {
        _portableSimpleSyncDepth++;
        try { change(); }
        finally { _portableSimpleSyncDepth--; }
    }

    private void PortableSimpleSelectionChanged(object? sender, EventArgs e)
    {
        if (_portableSimpleSyncDepth != 0 || _portableSimpleList is not { } list || !ReferenceEquals(sender, list)
            || list.SelectedIndex < 0 || list.SelectedIndex >= Items.Count)
            return;
        SelectedIndex = list.SelectedIndex;
        SyncPortableSimpleSelection();
        OnSelectionChangeCommittedInternal(EventArgs.Empty);
    }

    private void NavigatePortableSimpleList(KeyEventArgs e)
    {
        if (_portableSimpleList is not { } list || e.Modifiers != Keys.None
            || e.KeyCode is not (Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown))
            return;
        e.SuppressKeyPress = true;
        e.Handled = true;
        Message message = Message.Create(list.Handle, (int)PInvokeCore.WM_KEYDOWN, (nint)(int)e.KeyCode, 0);
        list.ProcessPortableDefaultKeyMessage(ref message);
    }

    private void SyncPortableChildColors(Control? child)
    {
        if (child is null)
            return;
        // A color that was not set stays the child's own, which turns gray when the child is disabled.
        child.BackColor = ShouldSerializeBackColor() ? BackColor : Color.Empty;
        child.ForeColor = ShouldSerializeForeColor() ? ForeColor : Color.Empty;
    }
}
#endif
