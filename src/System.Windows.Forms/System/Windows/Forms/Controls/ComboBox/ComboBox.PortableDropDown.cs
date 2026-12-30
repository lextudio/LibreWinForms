// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.ExceptionServices;
using System.Windows.Forms.VisualStyles;

namespace System.Windows.Forms;

public partial class ComboBox
{
    private PortableComboBoxDropDown? _portableDropDown;
    private bool _portableDropDownRetiring;

    private bool IsPortableDropDownVisible => _portableDropDown is { Visible: true, IsHandleCreated: true, IsDisposed: false };

    private bool HasPortableDropDownFocus => _portableDropDown is { Visible: true, IsHandleCreated: true, IsDisposed: false } popup
        && ReferenceEquals(popup.GetPortableHostedKeyboardTarget(), popup.List) && popup.List.Focused;

    internal bool IsPortableDropDownOwner(ToolStripDropDown popup)
        => ReferenceEquals(_portableDropDown, popup) && IsPortableDropDownVisible;

    /// <summary>The list of the open drop-down on the screen, or empty.</summary>
    internal Rectangle PortableDropDownBounds => IsPortableDropDownVisible
        ? _portableDropDown!.List.RectangleToScreen(_portableDropDown.List.ClientRectangle)
        : Rectangle.Empty;

    internal Rectangle GetPortableDropDownItemBounds(int index)
        => IsPortableDropDownVisible && index >= 0 && index < _portableDropDown!.List.Items.Count
            ? _portableDropDown.List.RectangleToScreen(_portableDropDown.List.GetItemRectangle(index))
            : Rectangle.Empty;

    /// <summary>Whether a list is the open drop-down of a combo box, which <paramref name="commit"/> closes with its selection.</summary>
    internal static bool IsPortableDropDownList(ListBox list, [NotNullWhen(true)] out Action? commit)
    {
        commit = list.ParentInternal is PortableComboBoxDropDown popup ? popup.CommitRow : null;
        return commit is not null;
    }

    internal void EnsurePortableDropDownItemVisible(int index)
    {
        if (IsPortableDropDownVisible && index < _portableDropDown!.List.Items.Count)
        {
            _portableDropDown.List.EnsurePortableRowVisible(index);
        }
    }

    private void SetPortableDropDown(bool visible)
    {
        // CB_SHOWDROPDOWN has no effect on CBS_SIMPLE. It does not create a
        // second, floating list for the always-visible Simple style.
        if (DropDownStyle == ComboBoxStyle.Simple)
            return;
        if (!visible)
        {
            _portableDropDown?.RequestClose();
            return;
        }

        if (_portableDropDown is not null)
            return;
        if (_portableDropDownRetiring)
            throw new InvalidOperationException("A ComboBox dropdown cannot be opened while its source handle is being retired.");
        ValidatePortableDropDownStyle();
        // A combo box that cannot be seen, such as one in the overflow of a tool strip, opens nothing.
        if (!Visible && !IsDisposed && !Disposing)
            return;
        if (!Enabled || IsDisposed || Disposing || !IsHandleCreated)
            throw new InvalidOperationException("A portable ComboBox dropdown requires a live, visible, enabled source control.");
        // The form, or the root of a tree that a host such as WindowsFormsHost shows.
        if (GetPortableMenuOwner(this) is not { Visible: true, IsHandleCreated: true, IsDisposed: false, Disposing: false })
            throw new InvalidOperationException("A portable ComboBox dropdown requires a live Form owner.");

        PortableComboBoxDropDown popup = new(this);
        _portableDropDown = popup;
        ExceptionDispatchInfo? failure = null;
        try
        {
            popup.Attach();
            if (popup.Prepare())
                popup.Show(this, new Point(RightToLeft == RightToLeft.Yes ? Width : 0, Height),
                    RightToLeft == RightToLeft.Yes ? ToolStripDropDownDirection.BelowLeft : ToolStripDropDownDirection.BelowRight);
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }

        // Exactly one cleanup attempt here. An original admission/callback
        // exception cannot be replaced by a second finally-driven Dispose.
        if ((failure is not null || !popup.Visible) && !popup.IsDisposed)
            CompletePortableDropDownStage(popup.Dispose, ref failure);
        failure?.Throw();
    }

    private static void CompletePortableDropDownStage(Action action, ref ExceptionDispatchInfo? failure)
    {
        try { action(); }
        catch (Exception exception)
        {
            if (failure is null)
                failure = ExceptionDispatchInfo.Capture(exception);
            else
                failure.SourceException.Data["PortableComboBoxCleanupException"] = exception;
        }
    }

    private void ValidatePortableDropDownStyle()
    {
        if (DropDownStyle is not (ComboBoxStyle.DropDownList or ComboBoxStyle.DropDown) || DrawMode != DrawMode.Normal)
            throw new NotSupportedException("Portable ComboBox popups require DropDown or DropDownList and DrawMode.Normal. Simple-list and owner-drawn surfaces require their own source integration.");
    }

    private void DisposePortableDropDown()
    {
        if (_portableDropDownRetiring)
            return;
        _portableDropDownRetiring = true;
        try { _portableDropDown?.Dispose(); }
        finally { _portableDropDownRetiring = false; }
    }

    private bool IsPortableDropDownInputKey(Keys keyData)
        => (keyData & Keys.KeyCode) == Keys.F4
            || ((keyData & Keys.Alt) != 0 && (keyData & Keys.KeyCode) is Keys.Up or Keys.Down)
            || (IsPortableDropDownVisible && (keyData & Keys.KeyCode) is Keys.Enter or Keys.Escape);

    private void HandlePortableDropDownKey(KeyEventArgs e)
    {
        if (e.Handled || e.SuppressKeyPress)
            return;
        if (e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode is Keys.Up or Keys.Down))
        {
            e.SuppressKeyPress = true;
            SetPortableDropDown(!IsPortableDropDownVisible);
        }
        else if (_portableDropDown is { Visible: true } popup && e.KeyCode is Keys.Enter or Keys.Escape)
        {
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Enter)
                popup.Commit();
            else
                popup.Cancel();
        }
        else
        {
            HandlePortableClosedListKey(e);
        }
    }

    private void HandlePortableDropDownMouse(MouseEventArgs e)
    {
        Rectangle toggle = DropDownStyle == ComboBoxStyle.DropDown ? GetPortableComboBoxButtonBounds() : ClientRectangle;
        if (e.Button == MouseButtons.Left && toggle.Contains(e.Location) && Enabled && Visible)
            SetPortableDropDown(!IsPortableDropDownVisible);
    }

    /// <summary>The box with the text; below it a Simple combo box has its list.</summary>
    private Rectangle GetPortableComboBoxBounds()
    {
        Rectangle bounds = ClientRectangle;
        if (DropDownStyle == ComboBoxStyle.Simple)
            bounds.Height = Math.Min(bounds.Height, GetComboHeight());
        return bounds;
    }

    private Rectangle GetPortableComboBoxButtonBounds()
    {
        Rectangle content = Rectangle.Inflate(GetPortableComboBoxBounds(), -1, -1);
        int width = DropDownStyle == ComboBoxStyle.Simple ? 0 : Math.Min(Math.Max(0, content.Width), SystemInformation.GetVerticalScrollBarWidthForDpi(DeviceDpi));
        return new Rectangle(RightToLeft == RightToLeft.Yes ? content.Left : content.Right - width,
            content.Top, width, Math.Max(0, content.Height));
    }

    private Rectangle GetPortableComboBoxTextBounds()
    {
        Rectangle content = Rectangle.Inflate(GetPortableComboBoxBounds(), -1, -1);
        Rectangle button = GetPortableComboBoxButtonBounds();
        Rectangle text = new(RightToLeft == RightToLeft.Yes ? button.Right : content.Left,
            content.Top, Math.Max(0, content.Width - button.Width), Math.Max(0, content.Height));
        if (text.Width > 2)
            text.Inflate(-1, 0);
        return text;
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        try { base.OnEnabledChanged(e); }
        finally { Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Rectangle bounds = GetPortableComboBoxBounds();
        if (bounds.Height < ClientRectangle.Height)
        {
            // The list shows whole rows, so some of its room can stay free.
            using SolidBrush free = new(ParentInternal?.BackColor ?? SystemColors.Control);
            e.Graphics.FillRectangle(free, bounds.X, bounds.Bottom, bounds.Width, ClientRectangle.Height - bounds.Height);
        }

        if (bounds.Width > 2 && bounds.Height > 2)
        {
            GraphicsState state = e.Graphics.Save();
            try
            {
                e.Graphics.SetClip(bounds, CombineMode.Intersect);
                e.Graphics.SetClip(e.ClipRectangle, CombineMode.Intersect);
                Color background = Enabled ? BackColor : SystemColors.Control;
                Rectangle button = GetPortableComboBoxButtonBounds();
                bool flat = FlatStyle is FlatStyle.Flat or FlatStyle.Popup && DropDownStyle != ComboBoxStyle.Simple;
                bool themed = !flat && ComboBoxRenderer.IsSupported;
                if (themed)
                {
                    PaintPortableThemedFrame(e.Graphics, bounds, button);
                }
                else
                {
                    using SolidBrush brush = new(background);
                    e.Graphics.FillRectangle(brush, bounds);
                    if (flat)
                        FlatComboBoxAdapter.DrawFlatCombo(this, e.Graphics);
                    else
                        ControlPaint.DrawBorder(e.Graphics, bounds, SystemColors.WindowFrame, ButtonBorderStyle.Solid);
                }

                if (button.Width > 0 && !themed && !flat)
                    ControlPaint.DrawComboButton(e.Graphics, button,
                        !Enabled ? ButtonState.Inactive : IsPortableDropDownVisible ? ButtonState.Pushed : ButtonState.Normal);
                Rectangle text = GetPortableComboBoxTextBounds();
                if (text.Width > 0 && GetLivePortableEditor() is null)
                {
                    TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter
                        | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
                    if (RightToLeft == RightToLeft.Yes)
                        flags |= TextFormatFlags.RightToLeft | TextFormatFlags.Right;
                    TextRenderer.DrawText(e.Graphics, Text, Font, text,
                        Enabled ? ForeColor : SystemColors.GrayText, flags);
                    if (Focused && ShowPortableNativeFocusCues)
                        ControlPaint.DrawFocusRectangle(e.Graphics, text, ForeColor, background);
                }
            }
            finally { e.Graphics.Restore(state); }
        }

        base.OnPaint(e);
    }

    private void PaintPortableThemedFrame(Graphics graphics, Rectangle bounds, Rectangle button)
    {
        ComboBoxState state = !Enabled ? ComboBoxState.Disabled
            : IsPortableDropDownVisible ? ComboBoxState.Pressed
            : MouseIsOver ? ComboBoxState.Hot
            : ComboBoxState.Normal;
        bool list = DropDownStyle == ComboBoxStyle.DropDownList;
        VisualStyleElement frame = list
            ? VisualStyleElement.ComboBox.ReadOnlyButton.Normal
            : VisualStyleElement.ComboBox.Border.Normal;
        new VisualStyleRenderer(frame.ClassName, frame.Part, (int)state).DrawBackground(graphics, bounds);
        if (Enabled && (!list || ShouldSerializeBackColor()))
        {
            using SolidBrush brush = new(BackColor);
            graphics.FillRectangle(brush, Rectangle.Inflate(bounds, -1, -1));
        }

        if (button is { Width: > 0, Height: > 0 })
        {
            // A drop-down list is one button; only its arrow is drawn on it.
            VisualStyleElement arrow = RightToLeft == RightToLeft.Yes
                ? VisualStyleElement.ComboBox.DropDownButtonLeft.Normal
                : VisualStyleElement.ComboBox.DropDownButtonRight.Normal;
            ComboBoxState arrowState = list && Enabled ? ComboBoxState.Normal : state;
            new VisualStyleRenderer(arrow.ClassName, arrow.Part, (int)arrowState).DrawBackground(graphics, button);
        }
    }

    private sealed class PortableComboBoxDropDown : ToolStripDropDown
    {
        private readonly ComboBox _combo;
        private readonly List<Control> _sourcePath = [];
        private ObjectCollection.Entry[] _entries = [];
        private object[] _items = [];
        private readonly ToolStripControlHost _host;
        private nint _sourceHandle;
        private nint _sourceOwnerHandle;
        private nint _editorHandle;
        private nint _popupHandle;
        private Control? _sourceOwner;
        private bool _canceled;
        private bool _opened;
        private bool _retired;
        private bool _closedNotified;
        private bool _disposingPopup;
        private bool _syncingSelection;
        private bool _listPointerPressed;
        private string _openedText = string.Empty;
        internal PortableComboBoxList List { get; }

        internal PortableComboBoxDropDown(ComboBox combo)
        {
            _combo = combo;
            AutoSize = false;
            Padding = new Padding(1);
            Margin = Padding.Empty;
            List = combo.DropDownStyle == ComboBoxStyle.DropDown ? new PortableComboBoxEditorList() : new PortableComboBoxList();
            List.BorderStyle = BorderStyle.None;
            List.DrawMode = DrawMode.Normal;
            List.SelectionMode = SelectionMode.One;
            List.MultiColumn = false;
            List.IntegralHeight = false;
            List.Margin = Padding.Empty;
            _host = new ToolStripControlHost(List) { AutoSize = false, Margin = Padding.Empty, Padding = Padding.Empty };
            Items.Add(_host);
            List.SelectedIndexChanged += ListSelectionChanged;
            List.PreviewKeyDown += (_, e) =>
            {
                if (_combo.IsPortableDropDownInputKey(e.KeyData))
                    e.IsInputKey = true;
            };
            List.KeyDown += (_, e) => _combo.OnKeyDown(e);
            List.MouseDown += (_, e) => _listPointerPressed = e.Button == MouseButtons.Left
                && SourceIsLive && List.IndexFromPoint(e.Location) >= 0;
            List.MouseUp += (_, e) =>
            {
                bool pressed = _listPointerPressed;
                _listPointerPressed = false;
                List.IsPointerSelecting = false;
                if (pressed && e.Button == MouseButtons.Left && List.IndexFromPoint(e.Location) == List.SelectedIndex && List.SelectedIndex >= 0)
                    CommitRow();
                else if (e.Button == MouseButtons.Left)
                    SynchronizeEditorSelection();
            };
        }

        internal void Attach()
        {
            _sourceHandle = _combo.Handle;
            _sourceOwner = GetPortableMenuOwner(_combo);
            _sourceOwnerHandle = _sourceOwner is { IsHandleCreated: true } ? _sourceOwner.Handle : 0;
            for (Control? control = _combo; control is not null; control = control.ParentInternal)
            {
                _sourcePath.Add(control);
                control.PortableHostedFocusLifetimeChanged += SourceLifetimeChanged;
            }

            _combo.SelectedIndexChanged += SourceSelectionChanged;
        }

        private bool SourceIsLive => !_canceled && !_retired && ReferenceEquals(_combo._portableDropDown, this)
            && _combo is { IsDisposed: false, Disposing: false, Visible: true, Enabled: true, IsHandleCreated: true }
            && _combo.Handle == _sourceHandle && ReferenceEquals(GetPortableMenuOwner(_combo), _sourceOwner)
            && _sourceOwner is { IsDisposed: false, Disposing: false, Visible: true, IsHandleCreated: true, IsPortableActivationOwner: true }
            && _sourceOwner.Handle == _sourceOwnerHandle;

        internal override Control GetPortableKeyboardInputTarget()
        {
            // An editable combo's input owner is a real child of the Form,
            // distinct from the dropdown's ToolStripControlHost focus lease.
            if (SourceIsLive && Visible && IsHandleCreated && Handle == _popupHandle && !IsDisposed && !Disposing
                && _combo.GetLivePortableEditor() is { Visible: true, Enabled: true, IsHandleCreated: true, Focused: true } editor
                && editor.Handle == _editorHandle && ReferenceEquals(_sourceOwner!.PortableFocusedControl, editor))
                return editor;
            return base.GetPortableKeyboardInputTarget();
        }

        private void SourceLifetimeChanged(bool retiring)
        {
            if (retiring || !SourceIsLive)
                RequestClose();
        }

        internal void RequestClose()
        {
            _canceled = true;
            if (Visible)
                Close();
            else
                Retire();
        }

        internal bool Prepare()
        {
            _openedText = _combo.Text;
            _combo._dropDown = true; // Native notification bookkeeping, never the visibility getter.
            _combo.OnDropDown(EventArgs.Empty);
            if (!SourceIsLive)
            {
                return false;
            }

            _combo.ValidatePortableDropDownStyle();
            _combo.EnsurePortableEditor();
            _combo.SelectPortableTypedItem();
            // Finding the text formats the items, which is a public callback.
            if (!SourceIsLive)
                return false;
            _editorHandle = _combo.GetLivePortableEditor() is { } editor ? editor.Handle : 0;
            _entries = [.. _combo.Items.InnerList];
            _items = [.. _entries.Select(entry => entry.Item)];
            List.Font = _combo.Font;
            List.ForeColor = _combo.ForeColor;
            List.BackColor = _combo.BackColor;
            List.RightToLeft = _combo.RightToLeft;
            foreach (object item in _items)
            {
                string text = _combo.GetItemText(item) ?? string.Empty;
                // Format is a public callback. Never finish an obsolete source
                // generation or admit stale indices after it changes Items.
                if (!SourceIsLive)
                    return false;
                if (!HasCurrentItems())
                    throw new NotSupportedException("Changing ComboBox items while formatting its portable list requires a new dropdown.");
                List.Items.Add(text);
            }

            int selected = _combo.SelectedIndex;
            List.SelectedIndex = selected;
            int rows = Math.Min(Math.Max(_items.Length, 1), _combo.MaxDropDownItems);
            int height = _combo.DropDownHeight == DefaultDropDownHeight
                ? checked(List.ItemHeight * rows + Padding.Vertical) : _combo.DropDownHeight;
            int width = Math.Max(_combo.Width, _combo.DropDownWidth);
            List.Size = new Size(Math.Max(1, width - Padding.Horizontal), Math.Max(1, height - Padding.Vertical));
            _host.Size = List.Size;
            Size = new Size(width, height);
            if (selected >= 0)
                List.TopIndex = Math.Max(0, selected - rows + 1);
            return SourceIsLive;
        }

        protected override void OnOpening(CancelEventArgs e)
        {
            base.OnOpening(e);
            e.Cancel |= !SourceIsLive;
        }

        protected override void OnOpened(EventArgs e)
        {
            _opened = true;
            _popupHandle = Handle;
            base.OnOpened(e);
            if (!SourceIsLive)
                RequestClose();
            else if (_combo.DropDownStyle == ComboBoxStyle.DropDown)
            {
                _combo.FocusPortableEditor();
                if (SourceIsLive && Visible && !_combo.HasPortableEditorFocus)
                    throw new InvalidOperationException("The editable ComboBox could not retain its actual source editor focus.");
            }
            else if (!FocusPortableHostedControl(List) && SourceIsLive && Visible)
                throw new InvalidOperationException("The portable ComboBox list could not acquire source focus from its live Form owner.");
            _combo.Invalidate();
        }

        private bool HasCurrentItems()
        {
            if (_combo.Items.Count != _entries.Length)
                return false;
            for (int i = 0; i < _entries.Length; i++)
                if (!ReferenceEquals(_combo.Items.InnerList[i], _entries[i]) || !ReferenceEquals(_entries[i].Item, _items[i]))
                    return false;
            return true;
        }

        private bool AdmitSelection()
        {
            if (!SourceIsLive || !Visible)
                return false;
            if (!HasCurrentItems())
            {
                RequestClose();
                throw new NotSupportedException("Changing ComboBox items while the portable list is open requires a new dropdown. No stale list selection was committed.");
            }

            return true;
        }

        private void ListSelectionChanged(object? sender, EventArgs e)
        {
            // A pressed row is chosen when the button goes up (CommitRow).
            if (_syncingSelection || List.IsPointerSelecting || !AdmitSelection())
                return;
            _syncingSelection = true;
            try
            {
                // A key in the open list: the choice is new at once, and SelectionChangeCommitted waits for Enter.
                _combo.SetPortableUserIndex(List.SelectedIndex);
                _combo.RaisePortableUserSelection();
                // A caller may choose another item from SelectedIndexChanged.
                // Keep that actual source selection, not the pre-callback row.
                if (SourceIsLive && HasCurrentItems())
                    List.SelectedIndex = _combo.SelectedIndex;
            }
            finally { _syncingSelection = false; }
            _combo.Invalidate();
        }

        private void SourceSelectionChanged(object? sender, EventArgs e)
        {
            if (_syncingSelection || !AdmitSelection())
                return;
            _syncingSelection = true;
            try { List.SelectedIndex = _combo.SelectedIndex; }
            finally { _syncingSelection = false; }
            _combo.Invalidate();
        }

        internal void SynchronizeEditorSelection()
        {
            if (!SourceIsLive || !Visible || !HasCurrentItems())
                return;
            _syncingSelection = true;
            try { List.SelectedIndex = _combo.SelectedIndex; }
            finally { _syncingSelection = false; }
        }

        internal void NavigateFromEditor(KeyEventArgs e)
        {
            if (e.Modifiers != Keys.None || e.KeyCode is not (Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown)
                || !AdmitSelection())
                return;
            e.SuppressKeyPress = true;
            if (List.SelectedIndex < 0 && _combo.FindPortableTypedItem() is >= 0 and int found)
            {
                List.SelectedIndex = found;
                return;
            }

            Message message = Message.Create(List.Handle, (int)PInvokeCore.WM_KEYDOWN, (nint)(int)e.KeyCode, 0);
            // Reuse only the canonical list default operation. Caller filters,
            // preprocessing and ComboBox.KeyDown have already run exactly once.
            List.ProcessPortableDefaultKeyMessage(ref message);
        }

        /// <summary>
        ///  Tab closes the list with the choice made in it and goes on from the combo box, not to an item of this drop-down.
        /// </summary>
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if ((keyData & ~Keys.Shift) != Keys.Tab)
                return base.ProcessDialogKey(keyData);
            Close(ToolStripDropDownCloseReason.Keyboard);
            return _combo.ProcessDialogKey(keyData);
        }

        /// <summary>
        ///  Enter: the choice was made by the keys before. The native control says CBN_SELENDOK for a drop-down list
        ///  only, not for one with an edit.
        /// </summary>
        internal void Commit()
        {
            if (!AdmitSelection())
                return;
            if (_combo.DropDownStyle == ComboBoxStyle.DropDown)
                _combo.SelectAll();
            else if (List.SelectedIndex >= 0)
                _combo.OnSelectionChangeCommittedInternal(EventArgs.Empty);
            CloseFor(ToolStripDropDownCloseReason.ItemClicked);
        }

        /// <summary>
        ///  A click on a row: SelectionChangeCommitted while the list is open, DropDownClosed, then the new text and
        ///  SelectedIndexChanged, also for the row that was selected before.
        /// </summary>
        internal void CommitRow()
        {
            if (List.SelectedIndex < 0 || !AdmitSelection())
                return;
            _combo.SetPortableUserIndex(List.SelectedIndex);
            _combo.OnSelectionChangeCommittedInternal(EventArgs.Empty);
            CloseFor(ToolStripDropDownCloseReason.ItemClicked);
            _combo.RaisePortableUserSelection();
        }

        /// <summary>Escape closes the list; as with the native control the choice made by the keys stays.</summary>
        internal void Cancel()
        {
            if (AdmitSelection())
                CloseFor(ToolStripDropDownCloseReason.Keyboard);
        }

        private void CloseFor(ToolStripDropDownCloseReason reason)
        {
            if (ReferenceEquals(_combo._portableDropDown, this) && !IsDisposed)
                Close(reason);
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            ExceptionDispatchInfo? failure = null;
            CompletePortableDropDownStage(Retire, ref failure);
            CompletePortableDropDownStage(NotifyClosed, ref failure);
            CompletePortableDropDownStage(() => base.OnClosed(e), ref failure);
            CompletePortableDropDownStage(Dispose, ref failure);
            failure?.Throw();
        }

        private void Retire()
        {
            if (_retired)
                return;
            _retired = true;
            foreach (Control control in _sourcePath)
                control.PortableHostedFocusLifetimeChanged -= SourceLifetimeChanged;
            _sourcePath.Clear();
            _combo.SelectedIndexChanged -= SourceSelectionChanged;
            if (ReferenceEquals(_combo._portableDropDown, this))
            {
                _combo._portableDropDown = null;
                _combo._dropDown = false;
                _combo._dropDownWillBeClosed = false;
            }

            _combo.Invalidate();
        }

        private void NotifyClosed()
        {
            if (!_opened || _closedNotified)
                return;
            _closedNotified = true;
            _combo.OnDropDownClosed(EventArgs.Empty);
            // As at CBN_CLOSEUP in WmReflectCommand.
            if (_combo is { IsDisposed: false, Disposing: false, IsHandleCreated: true, FormattingEnabled: true } && _combo.Text != _openedText)
                _combo.OnTextChanged(EventArgs.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
            {
                base.Dispose(false);
                return;
            }

            if (_disposingPopup || IsDisposed)
                return;
            _disposingPopup = true;
            ExceptionDispatchInfo? failure = null;
            try
            {
                CompletePortableDropDownStage(Retire, ref failure);
                // Release the owned native resource before arbitrary hosted
                // Disposed callbacks can throw. ToolStripControlHost removes
                // itself before disposing its child; finish the strip even if
                // that child callback fails.
                if (IsHandleCreated)
                    CompletePortableDropDownStage(DestroyHandle, ref failure);
                CompletePortableDropDownStage(_host.Dispose, ref failure);
                CompletePortableDropDownStage(() => base.Dispose(true), ref failure);
                // Control.Dispose can leave its source-local Visible bit set.
                // The owned native surface, not that bit, determines whether
                // a previously opened dropdown has completed retirement.
                if (!IsHandleCreated)
                    CompletePortableDropDownStage(NotifyClosed, ref failure);
            }
            finally { _disposingPopup = false; }
            failure?.Throw();
        }
    }

    private class PortableComboBoxList : ListBox
    {
        /// <summary>The primary button is down: the selected row is not chosen yet.</summary>
        internal bool IsPointerSelecting { get; set; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // The list selects the row before it raises MouseDown.
            IsPointerSelecting |= e.Button == MouseButtons.Left;
            base.OnMouseDown(e);
        }
    }

    private sealed class PortableComboBoxEditorList : PortableComboBoxList
    {
        internal PortableComboBoxEditorList()
        {
            // The native combo list is nonactivating. Pointer selection uses the
            // real ListBox rows while input remains in the real owner editor.
            SetStyle(ControlStyles.Selectable, false);
        }
    }
}
#endif
