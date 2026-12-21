// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Forms.Automation;
using System.Windows.Forms.PropertyGridInternal;
using ProGPU.Backend;
using Windows.Win32.UI.Accessibility;

namespace System.Windows.Forms;

/// <summary>
///  Publishes the accessible objects of one top-level window to the native bridge that WPF windows use too. The tree is
///  read only when a client asks, so it costs nothing without one.
/// </summary>
internal sealed class PortableAccessibilitySource : ICocoaAccessibilitySource, IDisposable
{
    private const int MaximumNodes = 2000;
    private const int MaximumDepth = 64;

    // Only the thread of the windows uses these.
    [ThreadStatic]
    private static List<PortableAccessibilitySource>? s_sources;

    private static long s_lastId;
    // A client keeps an element by its id, so an object has the same one in every tree.
    private static readonly ConditionalWeakTable<AccessibleObject, string> s_ids = [];

    private readonly Control _root;
    private readonly Dictionary<string, (AccessibleObject Accessible, Control Owner)> _published = new(StringComparer.Ordinal);
    private readonly HashSet<AccessibleObject> _visited = [];
    private readonly List<CocoaAccessibilityNode> _nodes = [];
    private Action<string, CocoaAccessibilityNotification>? _sink;
    private bool _focusFound;
    private bool _creating;
    private bool _disposed;

    internal PortableAccessibilitySource(Control root)
    {
        _root = root;
        (s_sources ??= []).Add(this);
    }

    public long Revision { get; private set; }

    public void SetNotificationSink(Action<string, CocoaAccessibilityNotification>? sink) => _sink = sink;

    public void Dispose()
    {
        _disposed = true;
        _sink = null;
        _published.Clear();
        _visited.Clear();
        _nodes.Clear();
        s_sources?.Remove(this);
    }

    /// <summary>Called for every paint: what can be seen of the window has changed.</summary>
    internal void Invalidate() => Revision++;

    /// <summary>Tells the client of the window that shows <paramref name="accessible"/> about a change, if there is one.</summary>
    internal static void Notify(AccessibleObject accessible, CocoaAccessibilityNotification notification)
    {
        if (s_sources is null || !s_ids.TryGetValue(accessible, out string? id))
        {
            return;
        }

        foreach (PortableAccessibilitySource source in s_sources.ToArray())
        {
            if (source is { _disposed: false, _creating: false, _sink: { } sink } && source._published.ContainsKey(id))
            {
                source.Revision++;
                sink(id, notification);
            }
        }
    }

    /// <summary>Whether a client has read any window. Finding out what changed can be work, which nobody needs before.</summary>
    internal static bool HasClients => s_sources is not null && s_sources.Exists(static source => source._published.Count > 0);

    internal static void NotifyFocus(Control control)
    {
        if (HasClients)
        {
            Notify(control.AccessibilityObject, CocoaAccessibilityNotification.FocusedElementChanged);
        }
    }

    /// <param name="childId">The index of a child of <paramref name="accessible"/>, or -1 for the object itself.</param>
    internal static void Notify(AccessibleObject accessible, AccessibleEvents accessibleEvent, int childId)
    {
        if (HasClients && (childId < 0 ? accessible : accessible.GetChild(childId)) is { } target)
        {
            Notify(target, accessibleEvent);
        }
    }

    /// <summary>The events that the controls raise for UI Automation on Windows.</summary>
    internal static void Notify(AccessibleObject accessible, UIA_EVENT_ID eventId)
    {
        CocoaAccessibilityNotification? notification = eventId switch
        {
            UIA_EVENT_ID.UIA_AutomationFocusChangedEventId => CocoaAccessibilityNotification.FocusedElementChanged,
            UIA_EVENT_ID.UIA_SelectionItem_ElementSelectedEventId => CocoaAccessibilityNotification.SelectedChildrenChanged,
            UIA_EVENT_ID.UIA_Text_TextChangedEventId or UIA_EVENT_ID.UIA_AutomationPropertyChangedEventId
                => CocoaAccessibilityNotification.ValueChanged,
            UIA_EVENT_ID.UIA_LiveRegionChangedEventId => CocoaAccessibilityNotification.LiveRegionChanged,
            _ => null,
        };

        if (notification is { } value)
        {
            Notify(accessible, value);
        }
    }

    /// <summary>The events that the controls raise for the older clients on Windows.</summary>
    private static void Notify(AccessibleObject accessible, AccessibleEvents accessibleEvent)
    {
        CocoaAccessibilityNotification? notification = accessibleEvent switch
        {
            AccessibleEvents.Focus => CocoaAccessibilityNotification.FocusedElementChanged,
            AccessibleEvents.Selection or AccessibleEvents.SelectionAdd or AccessibleEvents.SelectionRemove
                or AccessibleEvents.SelectionWithin => CocoaAccessibilityNotification.SelectedChildrenChanged,
            AccessibleEvents.ValueChange or AccessibleEvents.StateChange => CocoaAccessibilityNotification.ValueChanged,
            AccessibleEvents.NameChange => CocoaAccessibilityNotification.TitleChanged,
            AccessibleEvents.Reorder => CocoaAccessibilityNotification.LayoutChanged,
            _ => null,
        };

        if (notification is { } value)
        {
            Notify(accessible, value);
        }
    }

    public IReadOnlyList<CocoaAccessibilityNode> CreateNodes()
    {
        if (_disposed || _creating || !_root.IsHandleCreated || _root.IsDisposed)
        {
            return [];
        }

        _creating = true;
        try
        {
            _nodes.Clear();
            _published.Clear();
            _visited.Clear();
            _focusFound = false;
            if (_root is ToolStrip strip)
            {
                AddControl(strip, parentId: null, depth: 0);
            }
            else
            {
                // The native window stands for the form itself.
                _visited.Add(_root.AccessibilityObject);
                AddChildControls(_root, parentId: null, depth: 0);
            }

            return _nodes.ToArray();
        }
        finally
        {
            _creating = false;
            _nodes.Clear();
            _visited.Clear();
        }
    }

    private void AddChildControls(Control parent, string? parentId, int depth)
    {
        foreach (Control child in parent.GetChildControlsInTabOrder(handleCreatedOnly: true))
        {
            AddControl(child, parentId, depth);
        }
    }

    private void AddControl(Control control, string? parentId, int depth)
    {
        if (depth > MaximumDepth || !control.Visible || !control.IsHandleCreated || control.Width <= 0 || control.Height <= 0)
        {
            return;
        }

        AccessibleObject accessible = control.AccessibilityObject;
        if (_visited.Contains(accessible))
        {
            return;
        }

        if (IsContainerOnly(control))
        {
            _visited.Add(accessible);
            AddChildControls(control, parentId, depth + 1);
            return;
        }

        int index = _nodes.Count;
        string? id = Add(accessible, control, control, parentId);
        if (id is null)
        {
            return;
        }

        AddChildren(control, accessible, id, depth + 1);

        // One element has the focus: the item in the control if it names one.
        if (control.Focused && !_focusFound)
        {
            _focusFound = true;
            _nodes[index] = _nodes[index] with { IsFocused = true };
        }
    }

    /// <summary>Panels and the like only arrange other controls. They are published when the application gave them a name.</summary>
    private static bool IsContainerOnly(Control control) => control switch
    {
        _ when control.AccessibleName is not null || control.AccessibleRole != AccessibleRole.Default => false,
        ToolStripDropDown strip => strip.Items.Count > 0 && strip.Items.OfType<ToolStripControlHost>().Count() == strip.Items.Count,
        ToolStrip or GroupBox or DataGridView or UpDownBase => false,
        PropertyGrid => true,
        _ => control is Panel or SplitContainer or ContainerControl or ToolStripPanel or ToolStripContainer
            && (control.Controls.Count > 0 || !control.CanSelect),
    };

    private void AddChildren(Control control, AccessibleObject accessible, string id, int depth)
    {
        switch (control)
        {
            // These are one element for a client, also when they are made of several controls here.
            case ButtonBase or ComboBox or TextBoxBase or ScrollBar or ProgressBar:
                return;
            case UpDownBase upDown:
                foreach (Control child in upDown.Controls.OfType<TextBox>())
                {
                    AddControl(child, id, depth);
                }

                return;
            case ListBox list:
                for (int i = list.TopIndex; i >= 0 && i < list.Items.Count; i++)
                {
                    if (accessible.GetChild(i) is not { } item || !AddItem(item, control, id, depth))
                    {
                        break;
                    }
                }

                return;
            case ListView list:
                AddListView(list, id, depth);
                return;
            case TreeView tree:
                foreach (TreeNode node in tree.GetPortableNodesInView())
                {
                    AddItem(node.AccessibilityObject, control, id, depth);
                }

                return;
            case DataGridView grid:
                AddDataGridView(grid, id, depth);
                return;
            case TabControl tabs:
                foreach (TabPage page in tabs.TabPages)
                {
                    AddItem(page.TabAccessibilityObject, control, id, depth);
                }

                if (tabs.SelectedTab is { } selected)
                {
                    AddControl(selected, id, depth);
                }

                return;
            case ToolStrip strip:
                foreach (ToolStripItem item in strip.DisplayedItems)
                {
                    if (item is ToolStripControlHost host)
                    {
                        AddControl(host.Control, id, depth);
                    }
                    else if (item is not ToolStripSeparator)
                    {
                        AddItem(item.AccessibilityObject, control, id, depth);
                    }
                }

                return;
        }

        // Controls of the application and the property grid describe their parts with accessible objects.
        int count = accessible.GetChildCount();
        for (int i = 0; i < count && _nodes.Count < MaximumNodes; i++)
        {
            if (accessible.GetChild(i) is not { } child)
            {
                continue;
            }

            if (child is Control.ControlAccessibleObject { Owner: { } childControl })
            {
                AddControl(childControl, id, depth);
            }
            else
            {
                AddItem(child, control, id, depth);
            }
        }

        AddChildControls(control, id, depth);
    }

    private void AddListView(ListView list, string id, int depth)
    {
        if (list.View == View.Details && list.HeaderStyle != ColumnHeaderStyle.None)
        {
            foreach (ColumnHeader column in list.Columns)
            {
                Rectangle bounds = list.GetPortableColumnHeaderBounds(column);
                if (bounds is { Width: > 0, Height: > 0 })
                {
                    Add(column.AccessibilityObject, list, control: null, id, CocoaAccessibilityRole.Header, list.RectangleToScreen(bounds), column.Text);
                }
            }
        }

        foreach (ListViewItem item in list.GetPortableVisibleItems())
        {
            AddItem(item.AccessibilityObject, list, id, depth);
        }

        // The editor of a label.
        AddChildControls(list, id, depth);
    }

    private void AddDataGridView(DataGridView grid, string id, int depth)
    {
        if (grid.ColumnHeadersVisible)
        {
            foreach (DataGridViewColumn column in grid.Columns)
            {
                if (column.Displayed)
                {
                    AddItem(column.HeaderCell.AccessibilityObject, grid, id, depth);
                }
            }
        }

        for (int row = grid.Rows.GetFirstRow(DataGridViewElementStates.Displayed);
            row >= 0 && _nodes.Count < MaximumNodes;
            row = grid.Rows.GetNextRow(row, DataGridViewElementStates.Displayed))
        {
            DataGridViewRow current = grid.Rows[row];
            Rectangle bounds = grid.RectangleToScreen(grid.GetRowDisplayRectangle(row, cutOverflow: true));
            if (Add(current.AccessibilityObject, grid, control: null, id, knownBounds: bounds) is not { } rowId)
            {
                continue;
            }

            foreach (DataGridViewColumn column in grid.Columns)
            {
                if (column.Displayed)
                {
                    AddItem(current.Cells[column.Index].AccessibilityObject, grid, rowId, depth + 1);
                }
            }
        }

        // The editor of a cell.
        AddChildControls(grid, id, depth);
    }

    /// <summary>Publishes a part of a control and what is in it. Returns false when it cannot be seen.</summary>
    private bool AddItem(AccessibleObject item, Control owner, string parentId, int depth)
    {
        if (depth > MaximumDepth || Add(item, owner, control: null, parentId) is not { } id)
        {
            return false;
        }

        if (owner is not (ToolStrip or ListView or TreeView or ListBox or DataGridView or TabControl))
        {
            int count = item.GetChildCount();
            for (int i = 0; i < count && _nodes.Count < MaximumNodes; i++)
            {
                if (item.GetChild(i) is { } child)
                {
                    AddItem(child, owner, id, depth + 1);
                }
            }
        }

        return true;
    }

    private string? Add(
        AccessibleObject accessible,
        Control owner,
        Control? control,
        string? parentId,
        CocoaAccessibilityRole? knownRole = null,
        Rectangle? knownBounds = null,
        string? knownName = null)
    {
        // With the border of a control, which its client area does not have.
        Rectangle screen = knownBounds
            ?? (control is null ? accessible.Bounds
                : control.ParentInternal?.RectangleToScreen(control.Bounds) ?? control.RectangleToScreen(control.ClientRectangle));
        if (_nodes.Count >= MaximumNodes || screen.Width <= 0 || screen.Height <= 0 || !_visited.Add(accessible))
        {
            return null;
        }

        // The rows that are scrolled away are read when they come into view.
        if (control is null && !screen.IntersectsWith(owner.RectangleToScreen(owner.ClientRectangle)))
        {
            return null;
        }

        Rectangle frame = _root.RectangleToClient(screen);
        AccessibleStates state = accessible.State;
        CocoaAccessibilityRole role = knownRole ?? MapRole(accessible, control);
        // A row of a property grid is not a text box, and its value is the text that the grid hides when it paints.
        bool secure = control is TextBoxBase { IsPortablePassword: true } || state.HasFlag(AccessibleStates.Protected);
        TextBoxBase? text = control as TextBoxBase;
        bool focused = control is null && !_focusFound && state.HasFlag(AccessibleStates.Focused)
            && (owner.Focused || owner is ToolStrip);
        _focusFound |= focused;
        string id = s_ids.GetValue(accessible, static _ => "wf" + Interlocked.Increment(ref s_lastId).ToString(CultureInfo.InvariantCulture));
        _published[id] = (accessible, owner);
        _nodes.Add(new CocoaAccessibilityNode(
            id,
            parentId,
            role,
            NullIfEmpty(knownName ?? accessible.Name),
            secure ? null : ReadValue(accessible, control, role, state),
            new CocoaAccessibilityFrame(frame.X, frame.Y, frame.Width, frame.Height),
            Enabled: owner.Enabled && !state.HasFlag(AccessibleStates.Unavailable),
            IsSecure: secure,
            SelectionStart: secure ? -1 : text?.SelectionStart ?? -1,
            SelectionLength: secure ? 0 : text?.SelectionLength ?? 0,
            IsFocused: focused,
            IsSelected: control is null && state.HasFlag(AccessibleStates.Selected),
            HelpText: NullIfEmpty(accessible.Description ?? accessible.Help),
            LiveSetting: control is IAutomationLiveRegion live ? (int)live.LiveSetting : 0,
            IsFocusable: control?.CanSelect ?? state.HasFlag(AccessibleStates.Focusable),
            IsExpanded: ReadExpanded(accessible)));
        return id;
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static bool? ReadExpanded(AccessibleObject accessible)
        => accessible.IsPatternSupported(UIA_PATTERN_ID.UIA_ExpandCollapsePatternId)
            && accessible.ExpandCollapseState is not ExpandCollapseState.ExpandCollapseState_LeafNode and var expanded
                ? expanded == ExpandCollapseState.ExpandCollapseState_Expanded
                : null;

    private static string? ReadValue(AccessibleObject accessible, Control? control, CocoaAccessibilityRole role, AccessibleStates state)
        => role switch
        {
            _ when role is CocoaAccessibilityRole.CheckBox or CocoaAccessibilityRole.RadioButton
                || accessible.Role == AccessibleRole.CheckButton
                => state.HasFlag(AccessibleStates.Checked) ? "on" : "off",
            _ => control switch
            {
                ScrollBar bar => bar.Value.ToString(CultureInfo.CurrentCulture),
                ProgressBar bar => bar.Value.ToString(CultureInfo.CurrentCulture),
                TextBoxBase or ComboBox or UpDownBase => control.Text,
                // A node of a tree has its text for both, which would be read twice.
                null => accessible.Value is { } value && value != accessible.Name ? value : null,
                _ => NullIfEmpty(accessible.Value),
            },
        };

    // AppKit has no rows of buttons or radio menus: what the client reads is what the element does.
    private static CocoaAccessibilityRole MapRole(AccessibleObject accessible, Control? control) => accessible.Role switch
    {
        // A pop-up button has a list to choose from, a combo box also takes text.
        AccessibleRole.ComboBox => control is ComboBox { DropDownStyle: ComboBoxStyle.DropDownList }
            ? CocoaAccessibilityRole.PopUpButton
            : CocoaAccessibilityRole.ComboBox,
        AccessibleRole.DropList => CocoaAccessibilityRole.PopUpButton,
        AccessibleRole.PushButton when accessible is GridEntry.GridEntryAccessibleObject => CocoaAccessibilityRole.TreeItem,
        AccessibleRole.PushButton => CocoaAccessibilityRole.Button,
        AccessibleRole.ButtonDropDown or AccessibleRole.ButtonDropDownGrid or AccessibleRole.ButtonMenu or AccessibleRole.SplitButton
            => accessible is GridEntry.GridEntryAccessibleObject ? CocoaAccessibilityRole.TreeItem : CocoaAccessibilityRole.PopUpButton,
        AccessibleRole.CheckButton => accessible is TreeNode.TreeNodeAccessibleObject
            ? CocoaAccessibilityRole.TreeItem
            : CocoaAccessibilityRole.CheckBox,
        AccessibleRole.RadioButton => CocoaAccessibilityRole.RadioButton,
        AccessibleRole.StaticText or AccessibleRole.HelpBalloon or AccessibleRole.ToolTip or AccessibleRole.Alert
            => CocoaAccessibilityRole.StaticText,
        AccessibleRole.Text => CocoaAccessibilityRole.TextField,
        AccessibleRole.List => CocoaAccessibilityRole.List,
        AccessibleRole.ListItem => CocoaAccessibilityRole.ListItem,
        AccessibleRole.Outline => CocoaAccessibilityRole.Tree,
        AccessibleRole.OutlineItem => CocoaAccessibilityRole.TreeItem,
        AccessibleRole.PageTabList => CocoaAccessibilityRole.TabGroup,
        AccessibleRole.PageTab => CocoaAccessibilityRole.TabItem,
        AccessibleRole.ProgressBar => CocoaAccessibilityRole.ProgressBar,
        AccessibleRole.Slider or AccessibleRole.Dial => CocoaAccessibilityRole.Slider,
        AccessibleRole.ScrollBar => CocoaAccessibilityRole.ScrollBar,
        AccessibleRole.SpinButton => CocoaAccessibilityRole.Incrementor,
        AccessibleRole.MenuBar => CocoaAccessibilityRole.MenuBar,
        AccessibleRole.MenuPopup => CocoaAccessibilityRole.Menu,
        AccessibleRole.MenuItem => CocoaAccessibilityRole.MenuItem,
        AccessibleRole.ToolBar => CocoaAccessibilityRole.Toolbar,
        AccessibleRole.StatusBar => CocoaAccessibilityRole.StatusBar,
        AccessibleRole.TitleBar => CocoaAccessibilityRole.TitleBar,
        AccessibleRole.Link => CocoaAccessibilityRole.Link,
        AccessibleRole.Graphic or AccessibleRole.Chart or AccessibleRole.Diagram or AccessibleRole.Animation
            => CocoaAccessibilityRole.Image,
        AccessibleRole.Table when control is PropertyGridView => CocoaAccessibilityRole.Tree,
        AccessibleRole.Table => CocoaAccessibilityRole.Table,
        AccessibleRole.Cell when accessible is GridEntry.GridEntryAccessibleObject => CocoaAccessibilityRole.TreeItem,
        AccessibleRole.Cell => CocoaAccessibilityRole.Cell,
        AccessibleRole.ColumnHeader or AccessibleRole.RowHeader => CocoaAccessibilityRole.Header,
        AccessibleRole.Grip or AccessibleRole.Indicator => CocoaAccessibilityRole.Handle,
        _ => control is PictureBox ? CocoaAccessibilityRole.Image : CocoaAccessibilityRole.Group,
    };

    private bool TryGet(string id, out AccessibleObject accessible, out Control owner)
    {
        if (!_disposed && _published.TryGetValue(id, out (AccessibleObject Accessible, Control Owner) element)
            && element.Owner is { IsDisposed: false, IsHandleCreated: true, Enabled: true, Visible: true }
            // It can have left the window since the client read it.
            && (element.Owner == _root || _root.Contains(element.Owner)))
        {
            (accessible, owner) = element;
            return !accessible.State.HasFlag(AccessibleStates.Unavailable);
        }

        (accessible, owner) = (null!, null!);
        return false;
    }

    // Not from inside the call of the client: the handler of a click can open a dialog, and the client would wait for it.
    private bool Post(Control owner, Action action)
    {
        owner.BeginInvoke(() =>
        {
            if (!owner.IsDisposed)
            {
                action();
                Revision++;
            }
        });
        return true;
    }

    private static Control? AsControl(AccessibleObject accessible)
        => (accessible as Control.ControlAccessibleObject)?.Owner;

    public bool PerformPress(string id)
    {
        if (!TryGet(id, out AccessibleObject accessible, out Control owner))
        {
            return false;
        }

        switch (AsControl(accessible))
        {
            case ButtonBase:
                return Post(owner, accessible.DoDefaultAction);
            case ComboBox { DropDownStyle: not ComboBoxStyle.Simple } combo:
                return Post(owner, () => combo.DroppedDown = !combo.DroppedDown);
            case { } control when control.AccessibleDefaultActionDescription is null && string.IsNullOrEmpty(accessible.DefaultAction):
                return control.CanSelect && control.Focus();
            case { }:
                return Post(owner, accessible.DoDefaultAction);
        }

        if (owner is ListBox dropDownList && ComboBox.IsPortableDropDownList(dropDownList, out Action? commit))
        {
            return Post(owner, () =>
            {
                accessible.Select(AccessibleSelection.TakeSelection);
                commit();
            });
        }

        // Pressing a row chooses it, as a click does. Its default action is that of a double click. A row with a check
        // box is a check box for the client.
        return accessible.Role != AccessibleRole.CheckButton && owner is ListBox or ListView or TreeView
            ? Post(owner, () => TrySetSelected(id, selected: true))
            : Post(owner, accessible.DoDefaultAction);
    }

    public bool TrySetValue(string id, string value)
    {
        if (!TryGet(id, out AccessibleObject accessible, out Control owner))
        {
            return false;
        }

        switch (AsControl(accessible))
        {
            case TextBoxBase { ReadOnly: true } or UpDownBase { ReadOnly: true } or ComboBox { DropDownStyle: ComboBoxStyle.DropDownList }:
                return false;
            case { } control and (TextBoxBase or ComboBox or UpDownBase):
                control.Text = value;
                break;
            case { }:
                return false;
            case null when !accessible.State.HasFlag(AccessibleStates.ReadOnly)
                && (accessible is GridEntry.GridEntryAccessibleObject || owner is DataGridView):
                accessible.Value = value;
                break;
            default:
                return false;
        }

        Revision++;
        return true;
    }

    public bool TryRequestFocus(string id)
    {
        if (!TryGet(id, out AccessibleObject accessible, out Control owner))
        {
            return false;
        }

        if (AsControl(accessible) is null)
        {
            if (owner is ToolStrip)
            {
                return false;
            }

            owner.Focus();
            accessible.Select(AccessibleSelection.TakeFocus | AccessibleSelection.TakeSelection);
        }
        else if (owner.CanSelect)
        {
            owner.Focus();
        }

        Revision++;
        return owner.ContainsFocus;
    }

    public bool TryIncrement(string id) => TryStep(id, 1);

    public bool TryDecrement(string id) => TryStep(id, -1);

    private bool TryStep(string id, int direction)
    {
        if (!TryGet(id, out AccessibleObject accessible, out _))
        {
            return false;
        }

        switch (AsControl(accessible))
        {
            case UpDownBase upDown when direction > 0:
                upDown.UpButton();
                break;
            case UpDownBase upDown:
                upDown.DownButton();
                break;
            case ScrollBar bar:
                int last = Math.Max(bar.Minimum, bar.Maximum - bar.LargeChange + 1);
                bar.Value = (int)Math.Clamp((long)bar.Value + (direction * bar.SmallChange), bar.Minimum, last);
                break;
            default:
                return false;
        }

        Revision++;
        return true;
    }

    public bool TryBringIntoView(string id)
    {
        if (!TryGet(id, out AccessibleObject accessible, out Control owner))
        {
            return false;
        }

        for (Control? parent = owner.ParentInternal; parent is not null; parent = parent.ParentInternal)
        {
            if (parent is ScrollableControl { AutoScroll: true } scrollable)
            {
                scrollable.ScrollControlIntoView(owner);
            }
        }

        if (AsControl(accessible) is null && accessible.IsPatternSupported(UIA_PATTERN_ID.UIA_ScrollItemPatternId))
        {
            accessible.ScrollIntoView();
        }

        Revision++;
        return true;
    }

    public bool TrySetSelected(string id, bool selected)
    {
        if (!TryGet(id, out AccessibleObject accessible, out Control owner) || AsControl(accessible) is not null)
        {
            return false;
        }

        switch (owner)
        {
            case TabControl when selected:
                accessible.DoDefaultAction();
                break;
            case TreeView when selected:
                accessible.SelectItem();
                break;
            case ListBox or ListView or DataGridView:
                accessible.Select(selected
                    ? AccessibleSelection.TakeSelection | AccessibleSelection.TakeFocus
                    : AccessibleSelection.RemoveSelection);
                break;
            default:
                return false;
        }

        Revision++;
        return accessible.State.HasFlag(AccessibleStates.Selected) == selected;
    }

    public bool TrySetExpanded(string id, bool expanded)
    {
        if (!TryGet(id, out AccessibleObject accessible, out Control owner) || ReadExpanded(accessible) is not { } current)
        {
            return false;
        }

        return current == expanded || Post(owner, expanded ? accessible.Expand : accessible.Collapse);
    }
}
#endif
