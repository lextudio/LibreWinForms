// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

/// <summary>
///  What the tree view of comctl32 does with the pointer and the keyboard: clicks on nodes, drags, scroll bars and the
///  text box that edits a label.
/// </summary>
public partial class TreeView
{
    private enum PortableBar { None, Vertical, Horizontal }

    // The bar that was pressed, and where the pointer holds its thumb; negative when the press was beside it.
    private PortableBar _portablePressedBar;
    private float _portableThumbOffset = -1;

    // The node that was pressed, where, how many times, and whether another press on its label edits it.
    private TreeNode? _portablePressedNode;
    private Point _portablePressPoint;
    private int _portablePressClicks;
    private bool _portablePressEdits;
    private bool _portableDragStarted;

    private Timer? _portableEditTimer;
    private PortableLabelEditor? _portableLabelEditor;
    private PortableLabelEditor? _portableRetiredEditor;

    private string _portableSearch = string.Empty;
    private long _portableSearchTime;

    /// <summary>Takes the keys that end the edit before the accept and cancel buttons of the form do.</summary>
    private sealed class PortableLabelEditor : TextBox
    {
        protected override bool IsInputKey(Keys keyData)
            => (keyData & Keys.KeyCode) is Keys.Enter or Keys.Escape || base.IsInputKey(keyData);
    }

    internal override bool ProcessPortableMouseDownDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        StopPortableEditTimer();
        PortableTreeBars bars = GetPortableBars();
        _portablePressedBar = bars.Vertical.Contains(e.Location) ? PortableBar.Vertical
            : bars.Horizontal.Contains(e.Location) ? PortableBar.Horizontal : PortableBar.None;
        if (_portablePressedBar == PortableBar.None)
        {
            return true;
        }

        // On Windows the bars are outside the client area: a press on them is not a click on the tree.
        SetState(States.ValidationCancelled, true);
        bool vertical = _portablePressedBar == PortableBar.Vertical;
        (float start, float length) = GetPortableThumb(_portablePressedBar, bars);
        float position = vertical ? e.Y - bars.Vertical.Y : e.X - bars.Horizontal.X;
        _portableThumbOffset = position >= start && position < start + length ? position - start : -1;
        if (e.Button == MouseButtons.Left && _portableThumbOffset < 0)
        {
            // An arrow moves the tree by one row; beside the thumb it moves by one page.
            int arrow = PortableInnerScrollBar.HitArrow(vertical ? bars.Vertical : bars.Horizontal, vertical, position);
            int direction = arrow != 0 ? arrow : position < start ? -1 : 1;
            if (vertical)
            {
                SetPortableVerticalScrollOffset(_portableVerticalScrollOffset
                    + direction * (arrow != 0 ? 1 : Math.Max(1, GetPortableVisibleCount())) * GetPortableRowHeight());
            }
            else
            {
                SetPortableHorizontalScrollOffset(_portableHorizontalScrollOffset
                    + direction * (arrow != 0 ? GetPortableRowHeight() : bars.Viewport.Width));
            }
        }

        return context.IsCurrent;
    }

    internal override bool ProcessPortableMouseMoveDefault(MouseEventArgs e, in PortablePointerDispatchContext context)
    {
        if (e.Button == MouseButtons.None)
        {
            return true;
        }

        if (_portablePressedBar != PortableBar.None)
        {
            PortableTreeBars bars = GetPortableBars();
            bool vertical = _portablePressedBar == PortableBar.Vertical;
            Rectangle bar = vertical ? bars.Vertical : bars.Horizontal;
            float room = PortableInnerScrollBar.GetTrack(bar, vertical) - GetPortableThumb(_portablePressedBar, bars).Length;
            if (_portableThumbOffset >= 0 && room > 0)
            {
                float start = (vertical ? e.Y - bars.Vertical.Y : e.X - bars.Horizontal.X) - _portableThumbOffset
                    - PortableInnerScrollBar.GetArrow(bar, vertical);
                if (vertical)
                {
                    // The tree scrolls by whole rows.
                    int row = GetPortableRowHeight();
                    SetPortableVerticalScrollOffset((int)Math.Round(start / room * bars.MaximumVertical / row) * row);
                }
                else
                {
                    SetPortableHorizontalScrollOffset((int)Math.Round(start / room * bars.MaximumHorizontal));
                }
            }

            return false;
        }

        Size drag = SystemInformation.DragSize;
        if (_portablePressedNode?.TreeView == this && !_portableDragStarted && e.Button is MouseButtons.Left or MouseButtons.Right
            && (Math.Abs(e.X - _portablePressPoint.X) > drag.Width / 2 || Math.Abs(e.Y - _portablePressPoint.Y) > drag.Height / 2))
        {
            _portableDragStarted = true;
            OnItemDrag(new ItemDragEventArgs(e.Button, _portablePressedNode));
        }

        return context.IsCurrent;
    }

    internal override void InvokePortableMouseDown(MouseEventArgs e)
    {
        if (_portablePressedBar != PortableBar.None)
        {
            return;
        }

        TreeViewHitTestInfo hit = PortableHitTest(e.X, e.Y);
        TreeNode? node = hit.Node;
        _portablePressedNode = node;
        _portablePressPoint = e.Location;
        _portablePressClicks = e.Clicks;
        _portableDragStarted = false;
        _portablePressEdits = e is { Button: MouseButtons.Left, Clicks: 1 } && LabelEdit && hit.Location == TreeViewHitTestLocations.Label
            && GetPortableSelectedNode() == node;
        base.InvokePortableMouseDown(e);
        if (e.Button != MouseButtons.Left || node?.TreeView != this || ValidationCancelled || !IsHandleCreated)
        {
            return;
        }

        const TreeViewHitTestLocations OnItem = TreeViewHitTestLocations.Image | TreeViewHitTestLocations.Label;
        if (hit.Location == TreeViewHitTestLocations.PlusMinus)
        {
            node.Toggle();
        }
        else if (hit.Location == TreeViewHitTestLocations.StateImage && CheckBoxes)
        {
            if (!TreeViewBeforeCheck(node, TreeViewAction.ByMouse))
            {
                node.CheckedInternal = !node.CheckedInternal;
                TreeViewAfterCheck(node, TreeViewAction.ByMouse);
            }
        }
        else if ((hit.Location & OnItem) != 0 || FullRowSelect)
        {
            SetPortableSelectedNode(node, TreeViewAction.ByMouse);
            if (e.Clicks == 2 && node.TreeView == this && node.Nodes.Count > 0)
            {
                node.Toggle();
            }
        }
    }

    internal override void InvokePortableMouseUp(MouseEventArgs e, bool? nativeDoubleClick,
        bool nativeClickEligible, Func<bool>? isCurrentRelease)
    {
        PortableBar bar = _portablePressedBar;
        TreeNode? pressed = _portablePressedNode;
        bool edits = _portablePressEdits && !_portableDragStarted;
        _portablePressedBar = PortableBar.None;
        _portablePressedNode = null;
        if (bar != PortableBar.None)
        {
            return;
        }

        TreeNode? node = PortableHitTest(e.X, e.Y).Node;
        if (node is not null && !ValidationCancelled)
        {
            if (nativeDoubleClick ?? _portablePressClicks == 2)
            {
                OnNodeMouseDoubleClick(new TreeNodeMouseClickEventArgs(node, e.Button, 2, e.X, e.Y));
                OnDoubleClick(new MouseEventArgs(e.Button, 2, e.X, e.Y, 0));
                OnMouseDoubleClick(new MouseEventArgs(e.Button, 2, e.X, e.Y, 0));
            }
            else
            {
                if (node == pressed)
                {
                    OnNodeMouseClick(new TreeNodeMouseClickEventArgs(node, e.Button, 1, e.X, e.Y));
                }

                OnClick(new MouseEventArgs(e.Button, 1, e.X, e.Y, 0));
                OnMouseClick(new MouseEventArgs(e.Button, 1, e.X, e.Y, 0));
            }
        }

        base.InvokePortableMouseUp(e, nativeDoubleClick, nativeClickEligible, isCurrentRelease);
        if (edits && node == pressed && node?.TreeView == this && GetPortableSelectedNode() == node && IsHandleCreated && !IsDisposed)
        {
            // A second click makes it a double click instead.
            _portableEditTimer = new Timer { Interval = Math.Max(1, SystemInformation.DoubleClickTime) };
            _portableEditTimer.Tick += (_, _) =>
            {
                StopPortableEditTimer();
                if (Focused && GetPortableSelectedNode() == node)
                {
                    BeginPortableLabelEdit(node);
                }
            };
            _portableEditTimer.Start();
        }
    }

    private void StopPortableEditTimer()
    {
        _portableEditTimer?.Dispose();
        _portableEditTimer = null;
    }

    /// <summary>The node whose menu a WM_CONTEXTMENU opens, and where; none means the menu of the tree.</summary>
    private bool TryShowPortableNodeMenu(ref Message m)
    {
        bool keyboard = m.LParamInternal == -1;
        Point point = PointToClient(PARAM.ToPoint(m.LParamInternal));
        TreeNode? node = keyboard ? SelectedNode : PortableHitTest(point.X, point.Y).Node;
        if (node?.ContextMenuStrip is not { } menu)
        {
            return false;
        }

        if (keyboard)
        {
            Rectangle bounds = node.Bounds;
            point = new Point(bounds.X, bounds.Y + bounds.Height / 2);
        }

        if (ClientRectangle.Contains(point))
        {
            menu.ShowInternal(this, point, keyboard);
        }

        return true;
    }

    /// <summary>Opens a text box over the label of a node.</summary>
    internal void BeginPortableLabelEdit(TreeNode node)
    {
        EndPortableLabelEdit(commit: true);
        if (!LabelEdit || node.TreeView != this || !IsHandleCreated)
        {
            return;
        }

        NodeLabelEditEventArgs begin = new(node);
        OnBeforeLabelEdit(begin);
        if (begin.CancelEdit || node.TreeView != this)
        {
            return;
        }

        node.EnsureVisible();
        if (!TryGetPortableNodeLayout(node, out PortableNodeLayout layout))
        {
            return;
        }

        PortableLabelEditor editor = new()
        {
            AutoSize = false,
            BorderStyle = BorderStyle.FixedSingle,
            Font = node.NodeFont ?? Font,
            Text = node.Text,
            Bounds = new Rectangle(layout.TextBounds.X, layout.TextBounds.Y, Math.Max(40, layout.TextBounds.Width + 30), layout.TextBounds.Height)
        };
        _editNode = node;
        _portableLabelEditor = editor;
        editor.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                EndPortableLabelEdit(commit: e.KeyCode == Keys.Enter);
            }
        };
        editor.LostFocus += (_, _) => EndPortableLabelEdit(commit: true);
        Controls.Add(editor);
        editor.SelectAll();
        editor.Focus();
    }

    internal void EndPortableLabelEdit(bool commit)
    {
        if (_portableLabelEditor is not { } editor || _editNode is not { } node)
        {
            return;
        }

        string text = editor.Text;
        bool focused = editor.Focused;

        // Removing the text box takes its focus, which ends the edit again.
        _portableLabelEditor = null;
        _editNode = null;
        Controls.Remove(editor);
        if (focused && !Disposing && !IsDisposed)
        {
            Focus();
        }

        // The text box can be the source of the key that ends the edit.
        _portableRetiredEditor?.Dispose();
        _portableRetiredEditor = null;
        if (IsHandleCreated && !Disposing)
        {
            _portableRetiredEditor = editor;
            BeginInvoke(editor.Dispose);
        }
        else
        {
            editor.Dispose();
        }

        // Without a change or after Escape the label of the event is null.
        NodeLabelEditEventArgs end = new(node, commit && text != node.Text ? text : null);
        OnAfterLabelEdit(end);
        if (commit && !end.CancelEdit)
        {
            node._text = text;
        }

        Invalidate();
    }

    private void DisposePortableInput()
    {
        StopPortableEditTimer();
        _portableLabelEditor = null;
        _portableRetiredEditor?.Dispose();
        _portableRetiredEditor = null;
    }

    /// <summary>Goes to the next node whose text starts with what was typed, as the native control does.</summary>
    private void SearchPortableNode(KeyPressEventArgs e)
    {
        if (char.IsControl(e.KeyChar) || (ModifierKeys & (Keys.Control | Keys.Alt)) != 0)
        {
            return;
        }

        long now = Environment.TickCount64;
        bool continues = now - _portableSearchTime < 1000 && _portableSearch.Length > 0;
        _portableSearchTime = now;
        _portableSearch = continues ? _portableSearch + e.KeyChar : e.KeyChar.ToString();
        // The same character again goes on to the next node that starts with it.
        string text = _portableSearch.All(c => c == _portableSearch[0]) ? _portableSearch[..1] : _portableSearch;
        TreeNode[] nodes = [.. EnumeratePortableLayouts().Select(layout => layout.Node)];
        int selected = Array.IndexOf(nodes, GetPortableSelectedNode());
        for (int i = text.Length > 1 ? 0 : 1; i <= nodes.Length; i++)
        {
            TreeNode node = nodes[(Math.Max(selected, -1) + i + nodes.Length) % nodes.Length];
            if (node.Text.StartsWith(text, StringComparison.CurrentCultureIgnoreCase))
            {
                SetPortableSelectedNode(node, TreeViewAction.ByKeyboard);
                e.Handled = true;
                return;
            }
        }
    }
}
#endif
