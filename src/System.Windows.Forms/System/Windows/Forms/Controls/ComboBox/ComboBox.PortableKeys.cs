// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
namespace System.Windows.Forms;

public partial class ComboBox
{
    // The native combo box changes its choice also while its list is closed: by keys, by typed letters and by the wheel.
    private protected override bool PortableWantsArrows => true;

    private PortableTypeSearch _portableTypeSearch;
    private int _portableWheelRemainder;

    private bool IsPortableClosedListKey(Keys keyData)
        => !IsPortableDropDownVisible && (keyData & Keys.Alt) == 0
            && ((keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown
                || (DropDownStyle == ComboBoxStyle.DropDownList
                    && (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Home or Keys.End));

    private void HandlePortableClosedListKey(KeyEventArgs e)
    {
        // A Simple combo box gives these keys to the list below its text.
        if (DropDownStyle == ComboBoxStyle.Simple || !IsPortableClosedListKey(e.KeyData))
            return;

        e.SuppressKeyPress = true;
        int page = Math.Max(1, MaxDropDownItems - 1);
        MovePortableChoice(e.KeyCode switch
        {
            Keys.Up or Keys.Left => -1,
            Keys.Down or Keys.Right => 1,
            Keys.PageUp => -page,
            Keys.PageDown => page,
            Keys.Home => -Items.Count,
            _ => Items.Count
        });
    }

    private void MovePortableChoice(int distance)
    {
        if (Items.Count == 0)
            return;
        int current = SelectedIndex;
        // Without a choice Up, Down and a page take the item that the typed text begins, else the first one.
        int next = current < 0 && Math.Abs(distance) < Items.Count ? Math.Max(0, FindPortableTypedItem()) : Math.Clamp(current + distance, 0, Items.Count - 1);
        SelectPortableByUser(next);
    }

    /// <summary>The first item that begins with the text of the edit, or -1.</summary>
    private int FindPortableTypedItem()
        => DropDownStyle == ComboBoxStyle.DropDownList || WindowText.Length == 0 ? -1 : FindString(WindowText);

    /// <summary>
    ///  The native list looks for the typed text when it opens, and takes the item without a notification.
    /// </summary>
    private void SelectPortableTypedItem()
    {
        if (DropDownStyle != ComboBoxStyle.DropDown || SelectedIndex >= 0 || FindPortableTypedItem() is not (>= 0 and int found))
            return;
        _selectedIndex = found;
        WindowText = GetPortableSelectedText();
        SyncPortableEditorText();
        SelectAll();
    }

    /// <summary>
    ///  The user chose another item while the list is closed. The order is the one of the notifications that are listed
    ///  at WmReflectCommand: CBN_SELENDOK, then CBN_SELCHANGE.
    /// </summary>
    private void SelectPortableByUser(int index)
    {
        if (index == SelectedIndex)
            return;

        SetPortableUserIndex(index);
        OnSelectionChangeCommittedInternal(EventArgs.Empty);
        RaisePortableUserSelection();
    }

    /// <summary>
    ///  Takes an index as the native window does before it notifies. The text of a drop-down list is the item, so it is
    ///  new at once and there is no TextChanged; an edit gets its text with CBN_SELCHANGE.
    /// </summary>
    private void SetPortableUserIndex(int index)
    {
        _selectedIndex = index;
        if (DropDownStyle == ComboBoxStyle.DropDownList)
            WindowText = GetPortableSelectedText();
    }

    /// <summary>CBN_SELCHANGE: the text of an edit with TextChanged, then SelectedIndexChanged.</summary>
    private void RaisePortableUserSelection()
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        if (DropDownStyle != ComboBoxStyle.DropDownList)
        {
            string text = GetPortableSelectedText();
            bool changed = text != WindowText;
            WindowText = text;
            UpdateText();
            SyncPortableEditorText();
            // Typing replaces the text of the chosen item.
            SelectAll();
            if (changed)
                OnTextChanged(EventArgs.Empty);
            if (IsDisposed || Disposing)
                return;
        }

        OnSelectedIndexChanged(EventArgs.Empty);
        Invalidate();
    }

    private string GetPortableSelectedText()
        => SelectedIndex < 0 ? string.Empty : GetItemText(Items[SelectedIndex]) ?? string.Empty;

    private void HandlePortableTypedCharacter(KeyPressEventArgs e)
    {
        if (e.Handled || DropDownStyle != ComboBoxStyle.DropDownList || IsPortableDropDownVisible || char.IsControl(e.KeyChar))
            return;
        e.Handled = true;
        int found = _portableTypeSearch.Find(e.KeyChar, SelectedIndex, FindString);
        if (found >= 0)
            SelectPortableByUser(found);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (IsDisposed || Disposing || !Enabled || !Focused || IsPortableDropDownVisible || DropDownStyle == ComboBoxStyle.Simple
            || e is HandledMouseEventArgs { Handled: true })
            return;

        // One item for each notch, whatever the number of lines that text scrolls by.
        int delta = _portableWheelRemainder + e.Delta;
        int notches = delta / SystemInformation.MouseWheelScrollDelta;
        _portableWheelRemainder = delta % SystemInformation.MouseWheelScrollDelta;
        if (notches != 0)
            MovePortableChoice(-notches);
        if (e is HandledMouseEventArgs handled)
            handled.Handled = true;
    }
}

/// <summary>
///  Finds the item that the user types the beginning of, as the native list box does.
/// </summary>
internal struct PortableTypeSearch
{
    private string? _typed;
    private long _lastTyped;

    /// <param name="find">Finds the next item after an index that begins with a text, from the start again after the last one.</param>
    /// <returns>The item, or -1 when none begins with the text.</returns>
    internal int Find(char character, int current, Func<string, int, int> find)
    {
        long now = Environment.TickCount64;
        if (now - _lastTyped > 4L * SystemInformation.DoubleClickTime)
            _typed = null;
        _lastTyped = now;

        if (!string.IsNullOrEmpty(_typed))
        {
            // More letters keep the item as long as it begins with them.
            string longer = _typed + character;
            int found = find(longer, Math.Max(-1, current - 1));
            if (found >= 0)
            {
                _typed = longer;
                return found;
            }

            // The same letter again goes to the next item with it.
            if (!string.Equals(_typed, character.ToString(), StringComparison.CurrentCultureIgnoreCase))
                return -1;
        }

        _typed = character.ToString();
        return find(_typed, current);
    }
}
#endif
