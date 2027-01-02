// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

public partial class TreeView
{
    private const int PortableBorderInset = 1;

    internal override BorderStyle PortableWindowBorder => BorderStyle;
    private const int PortableGlyphWidth = 12;
    private const int PortableImageGap = 3;
    private const int PortableCheckSize = 13;
    private const int PortableLabelPadding = 2;

    private int _portableVerticalScrollOffset;

    private readonly record struct PortableNodeLayout(
        TreeNode Node,
        Rectangle RowBounds,
        Rectangle GlyphBounds,
        Rectangle CheckBounds,
        Rectangle ImageBounds,
        Rectangle TextBounds);

    internal Rectangle GetPortableNodeBounds(TreeNode node, bool textOnly)
        => TryGetPortableNodeLayout(node, out PortableNodeLayout layout)
            ? textOnly ? layout.TextBounds : layout.RowBounds
            : Rectangle.Empty;

    internal bool IsPortableNodeVisible(TreeNode node)
        => TryGetPortableNodeLayout(node, out PortableNodeLayout layout)
            && layout.RowBounds.Bottom > 0
            && layout.RowBounds.Top < GetPortableBars().Viewport.Bottom;

    internal void EnsurePortableNodeVisible(TreeNode node)
    {
        if (node.TreeView != this)
        {
            return;
        }

        for (TreeNode? ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            ancestor.Expand();
        }

        if (!TryGetPortableNodeLayout(node, out PortableNodeLayout layout))
        {
            return;
        }

        int viewportTop = PortableBorderInset;
        int viewportBottom = Math.Max(viewportTop, GetPortableBars().Viewport.Bottom);
        if (layout.RowBounds.Top < viewportTop)
        {
            SetPortableVerticalScrollOffset(
                _portableVerticalScrollOffset - (viewportTop - layout.RowBounds.Top));
        }
        else if (layout.RowBounds.Bottom > viewportBottom)
        {
            SetPortableVerticalScrollOffset(
                _portableVerticalScrollOffset + (layout.RowBounds.Bottom - viewportBottom));
        }
    }

    internal bool PortableBeforeExpand(TreeNode node)
    {
        TreeViewCancelEventArgs eventArgs = new(node, false, TreeViewAction.Expand);
        OnBeforeExpand(eventArgs);
        return !eventArgs.Cancel;
    }

    internal void PortableAfterExpand(TreeNode node)
        => OnAfterExpand(new TreeViewEventArgs(node, TreeViewAction.Expand));

    internal bool PortableBeforeCollapse(TreeNode node)
    {
        TreeViewCancelEventArgs eventArgs = new(node, false, TreeViewAction.Collapse);
        OnBeforeCollapse(eventArgs);
        return !eventArgs.Cancel;
    }

    internal void PortableAfterCollapse(TreeNode node)
        => OnAfterCollapse(new TreeViewEventArgs(node, TreeViewAction.Collapse));

    internal void PortableNodeChanged() => Invalidate();

    private TreeNode? GetPortableSelectedNode()
        => _selectedNode?.TreeView == this ? _selectedNode : null;

    private void SetPortableSelectedNode(TreeNode? node, TreeViewAction action)
    {
        if (ReferenceEquals(GetPortableSelectedNode(), node))
        {
            node?.EnsureVisible();
            return;
        }

        if (node is not null && node.TreeView != this)
        {
            // Preserve the canonical deferred-selection contract. TreeNodeCollection realizes
            // this cached node when it is subsequently attached to this TreeView.
            _selectedNode = node;
            return;
        }

        if (node is not null)
        {
            TreeViewCancelEventArgs eventArgs = new(node, false, action);
            OnBeforeSelect(eventArgs);
            if (eventArgs.Cancel)
            {
                return;
            }
        }

        _selectedNode = node;
        node?.EnsureVisible();
        Invalidate();
        if (node is not null)
        {
            OnAfterSelect(new TreeViewEventArgs(node, action));
        }
    }

    private TreeNode? GetPortableTopNode()
    {
        if (_topNode?.TreeView == this)
        {
            return _topNode;
        }

        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            if (layout.RowBounds.Bottom > PortableBorderInset)
            {
                return layout.Node;
            }
        }

        return null;
    }

    private void SetPortableTopNode(TreeNode? node)
    {
        if (node is null)
        {
            _topNode = null;
            SetPortableVerticalScrollOffset(0);
            return;
        }

        if (node.TreeView != this)
        {
            _topNode = node;
            return;
        }

        for (TreeNode? ancestor = node.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            ancestor.Expand();
        }

        if (TryGetPortableNodeLayout(node, out PortableNodeLayout layout))
        {
            _topNode = node;
            SetPortableVerticalScrollOffset(_portableVerticalScrollOffset + layout.RowBounds.Top - PortableBorderInset);
        }
    }

    private int GetPortableVisibleCount()
        => GetPortableBars().Viewport.Height / GetPortableRowHeight();

    private TreeViewHitTestInfo PortableHitTest(int x, int y)
    {
        if (x < 0)
        {
            return new TreeViewHitTestInfo(null, TreeViewHitTestLocations.LeftOfClientArea);
        }

        if (x >= ClientSize.Width)
        {
            return new TreeViewHitTestInfo(null, TreeViewHitTestLocations.RightOfClientArea);
        }

        if (y < 0)
        {
            return new TreeViewHitTestInfo(null, TreeViewHitTestLocations.AboveClientArea);
        }

        if (y >= ClientSize.Height)
        {
            return new TreeViewHitTestInfo(null, TreeViewHitTestLocations.BelowClientArea);
        }

        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            if (!layout.RowBounds.Contains(x, y))
            {
                continue;
            }

            TreeViewHitTestLocations location = layout.GlyphBounds.Contains(x, y)
                ? TreeViewHitTestLocations.PlusMinus
                : layout.CheckBounds.Contains(x, y)
                    ? TreeViewHitTestLocations.StateImage
                : layout.ImageBounds.Contains(x, y)
                    ? TreeViewHitTestLocations.Image
                    : layout.TextBounds.Contains(x, y)
                        ? TreeViewHitTestLocations.Label
                        : x < layout.TextBounds.Left
                            ? TreeViewHitTestLocations.Indent
                            : TreeViewHitTestLocations.RightOfLabel;
            return new TreeViewHitTestInfo(layout.Node, location);
        }

        return new TreeViewHitTestInfo(null, TreeViewHitTestLocations.None);
    }

    private TreeNode? GetPortableNodeAt(int x, int y) => PortableHitTest(x, y).Node;

    private bool ProcessPortableNavigationKey(KeyEventArgs eventArgs)
    {
        TreeNode? selected = GetPortableSelectedNode();
        TreeNode? target = null;
        switch (eventArgs.KeyCode)
        {
            case Keys.Home:
                target = GetPortableFirstVisibleNode();
                break;
            case Keys.End:
                target = GetPortableLastVisibleNode();
                break;
            case Keys.PageUp:
            case Keys.PageDown:
                target = GetPortablePageNode(selected, eventArgs.KeyCode == Keys.PageDown ? 1 : -1);
                break;
            case Keys.Back:
                target = selected?.Parent;
                break;
            case Keys.Add:
                selected?.Expand();
                break;
            case Keys.Subtract:
                selected?.Collapse(ignoreChildren: true);
                break;
            case Keys.Multiply:
                selected?.ExpandAll();
                break;
            case Keys.Up:
                target = selected is null ? GetPortableLastVisibleNode() : GetPortableAdjacentNode(selected, -1);
                break;
            case Keys.Down:
                target = selected is null ? GetPortableFirstVisibleNode() : GetPortableAdjacentNode(selected, 1);
                break;
            case Keys.Right:
                if (selected is null)
                {
                    target = GetPortableFirstVisibleNode();
                }
                else if (selected.Nodes.Count > 0 && !selected.IsExpanded)
                {
                    selected.Expand();
                }
                else if (selected.IsExpanded && selected.Nodes.Count > 0)
                {
                    target = selected.Nodes[0];
                }

                break;
            case Keys.Left:
                if (selected?.IsExpanded == true && selected.Nodes.Count > 0)
                {
                    selected.Collapse();
                }
                else
                {
                    target = selected?.Parent;
                }

                break;
            default:
                return false;
        }

        if (target is not null)
        {
            SetPortableSelectedNode(target, TreeViewAction.ByKeyboard);
        }

        eventArgs.Handled = true;
        return true;
    }

    /// <summary>The node one page of rows further, or the last one that way.</summary>
    private TreeNode? GetPortablePageNode(TreeNode? selected, int direction)
    {
        TreeNode[] nodes = [.. EnumeratePortableLayouts().Select(layout => layout.Node)];
        int index = Array.IndexOf(nodes, selected);
        return nodes.Length == 0 ? null
            : nodes[Math.Clamp(index + direction * Math.Max(1, GetPortableVisibleCount() - 1), 0, nodes.Length - 1)];
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta == 0)
        {
            return;
        }

        int wheelSteps = Math.Max(1, Math.Abs(e.Delta) / 120);
        int scrollLines = Math.Max(1, SystemInformation.MouseWheelScrollLines);
        int direction = e.Delta > 0 ? -1 : 1;
        SetPortableVerticalScrollOffset(
            _portableVerticalScrollOffset + (direction * wheelSteps * scrollLines * GetPortableRowHeight()));
        if (e is HandledMouseEventArgs handled && GetPortableBars().MaximumVertical > 0)
        {
            handled.Handled = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.Clear(BackColor);
        // Nodes that were closed or removed can leave the offsets too large.
        PortableTreeBars bars = GetPortableBars();
        _portableVerticalScrollOffset = Math.Min(_portableVerticalScrollOffset, bars.MaximumVertical);
        _portableHorizontalScrollOffset = Math.Min(_portableHorizontalScrollOffset, bars.MaximumHorizontal);
        int contentWidth = 0;
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            contentWidth = Math.Max(contentWidth, layout.TextBounds.Right + _portableHorizontalScrollOffset - PortableBorderInset);
            if (!layout.RowBounds.IntersectsWith(e.ClipRectangle) || layout.RowBounds.Top >= bars.Viewport.Bottom)
            {
                continue;
            }

            TreeNode node = layout.Node;
            bool chosen = ReferenceEquals(GetPortableSelectedNode(), node);
            // Without the focus the selection is gray, or not shown at all.
            bool selected = chosen && Focused;
            bool inactive = chosen && !selected && !HideSelection;
            TreeNodeStates state = (chosen ? TreeNodeStates.Selected : TreeNodeStates.Default)
                | (selected ? TreeNodeStates.Focused : TreeNodeStates.Default)
                | (node.Checked ? TreeNodeStates.Checked : TreeNodeStates.Default);
            if (DrawMode == TreeViewDrawMode.OwnerDrawAll)
            {
                DrawTreeNodeEventArgs drawAll = new(e.Graphics, node, layout.RowBounds, state);
                OnDrawNode(drawAll);
                if (!drawAll.DrawDefault)
                {
                    continue;
                }
            }

            Color backColor = selected ? SystemColors.Highlight : inactive ? SystemColors.Control : node.BackColor.IsEmpty ? BackColor : node.BackColor;
            Color foreColor = selected ? SystemColors.HighlightText : node.ForeColor.IsEmpty ? ForeColor : node.ForeColor;
            using (Brush background = new SolidBrush(backColor))
            {
                e.Graphics.FillRectangle(background, FullRowSelect ? layout.RowBounds : layout.TextBounds);
            }

            if (ShowLines)
            {
                PaintPortableLines(e.Graphics, layout);
            }

            if (!layout.GlyphBounds.IsEmpty)
            {
                int centerX = layout.GlyphBounds.Left + (layout.GlyphBounds.Width / 2);
                int centerY = layout.GlyphBounds.Top + (layout.GlyphBounds.Height / 2);
                using Pen glyphPen = new(ForeColor);
                using (Brush glyphBack = new SolidBrush(BackColor))
                {
                    e.Graphics.FillRectangle(glyphBack, centerX - 4, centerY - 4, 8, 8);
                }

                e.Graphics.DrawRectangle(glyphPen, centerX - 4, centerY - 4, 8, 8);
                e.Graphics.DrawLine(glyphPen, centerX - 2, centerY, centerX + 2, centerY);
                if (!node.IsExpanded)
                {
                    e.Graphics.DrawLine(glyphPen, centerX, centerY - 2, centerX, centerY + 2);
                }
            }

            PaintPortableCheck(e.Graphics, layout);
            Image? image = GetPortableNodeImage(node, chosen);
            if (image is not null && !layout.ImageBounds.IsEmpty)
            {
                e.Graphics.DrawImage(image, layout.ImageBounds);
            }

            Font font = node.NodeFont ?? Font;
            bool drawDefaultText = true;
            if (DrawMode == TreeViewDrawMode.OwnerDrawText)
            {
                DrawTreeNodeEventArgs drawText = new(e.Graphics, node, layout.TextBounds, state);
                OnDrawNode(drawText);
                drawDefaultText = drawText.DrawDefault;
            }

            if (drawDefaultText)
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    node.Text,
                    font,
                    Rectangle.Inflate(layout.TextBounds, -PortableLabelPadding, 0),
                    foreColor,
                    TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        PaintPortableBars(e.Graphics, bars);
        if (_portableContentWidth != contentWidth)
        {
            // The horizontal bar depends on the texts, which are measured only here.
            _portableContentWidth = contentWidth;
            if (GetPortableBars() != bars)
            {
                Invalidate();
            }
        }
    }

    /// <summary>Joins a node with its parent and the nodes next to it.</summary>
    private void PaintPortableLines(Graphics graphics, in PortableNodeLayout layout)
    {
        int middle = layout.RowBounds.Top + layout.RowBounds.Height / 2;
        using Pen pen = new(LineColor.IsEmpty ? SystemColors.ControlDark : LineColor) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
        int depth = layout.Node.Level;
        int x = GetPortableGlyphLeft(depth) + PortableGlyphWidth / 2;
        if (depth > 0 || ShowRootLines)
        {
            graphics.DrawLine(pen, x, middle, x + PortableGlyphWidth / 2, middle);
            if (layout.Node.PrevNode is not null || depth > 0)
            {
                graphics.DrawLine(pen, x, layout.RowBounds.Top, x, middle);
            }

            if (layout.Node.NextNode is not null)
            {
                graphics.DrawLine(pen, x, middle, x, layout.RowBounds.Bottom);
            }
        }

        for (TreeNode? parent = layout.Node.Parent; parent is not null; parent = parent.Parent)
        {
            depth--;
            if (parent.NextNode is not null && (depth > 0 || ShowRootLines))
            {
                x = GetPortableGlyphLeft(depth) + PortableGlyphWidth / 2;
                graphics.DrawLine(pen, x, layout.RowBounds.Top, x, layout.RowBounds.Bottom);
            }
        }
    }

    private void PaintPortableCheck(Graphics graphics, in PortableNodeLayout layout)
    {
        if (layout.CheckBounds.IsEmpty)
        {
            return;
        }

        if (GetPortableStateImage(layout.Node) is { } image)
        {
            graphics.DrawImage(image, layout.CheckBounds);
        }
        else if (CheckBoxes)
        {
            ControlPaint.DrawCheckBox(graphics, layout.CheckBounds, ButtonState.Flat | (layout.Node.Checked ? ButtonState.Checked : ButtonState.Normal));
        }
    }

    /// <summary>With check boxes the first two images are the clear and the checked box.</summary>
    private Image? GetPortableStateImage(TreeNode node)
    {
        int index = CheckBoxes ? (node.Checked ? 1 : 0) : node.StateImageIndexer.ActualIndex;
        return StateImageList is { } list && index >= 0 && index < list.Images.Count ? list.Images[index] : null;
    }

    private int GetPortableGlyphLeft(int depth)
        => PortableBorderInset - _portableHorizontalScrollOffset + (depth - (ShowRootLines ? 0 : 1)) * Indent;

    private bool TryGetPortableNodeLayout(TreeNode node, out PortableNodeLayout result)
    {
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            if (ReferenceEquals(layout.Node, node))
            {
                result = layout;
                return true;
            }
        }

        result = default;
        return false;
    }

    private IEnumerable<PortableNodeLayout> EnumeratePortableLayouts()
    {
        int visibleIndex = 0;
        Rectangle viewport = GetPortableBars().Viewport;
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts(Nodes, depth: 0, () => visibleIndex++, viewport))
        {
            yield return layout;
        }
    }

    private IEnumerable<PortableNodeLayout> EnumeratePortableLayouts(
        TreeNodeCollection nodes,
        int depth,
        Func<int> nextVisibleIndex,
        Rectangle viewport)
    {
        for (int index = 0; index < nodes.Count; index++)
        {
            TreeNode node = nodes[index];
            yield return CreatePortableNodeLayout(node, depth, nextVisibleIndex(), viewport);
            if (!node.IsExpanded)
            {
                continue;
            }

            foreach (PortableNodeLayout child in EnumeratePortableLayouts(node.Nodes, depth + 1, nextVisibleIndex, viewport))
            {
                yield return child;
            }
        }
    }

    private PortableNodeLayout CreatePortableNodeLayout(TreeNode node, int depth, int visibleIndex, Rectangle viewport)
    {
        int rowHeight = GetPortableRowHeight();
        int rowTop = PortableBorderInset + (visibleIndex * rowHeight) - _portableVerticalScrollOffset;
        int rowWidth = Math.Max(0, viewport.Width);
        Rectangle rowBounds = new(PortableBorderInset, rowTop, rowWidth, rowHeight);
        int glyphLeft = GetPortableGlyphLeft(depth);
        bool hasGlyph = depth > 0 || ShowRootLines;
        Rectangle glyphBounds = node.Nodes.Count == 0 || !ShowPlusMinus || !hasGlyph
            ? Rectangle.Empty
            : new Rectangle(glyphLeft, rowTop, PortableGlyphWidth, rowHeight);
        int contentLeft = hasGlyph ? glyphLeft + PortableGlyphWidth : PortableBorderInset - _portableHorizontalScrollOffset;
        Rectangle checkBounds = Rectangle.Empty;
        if (CheckBoxes || GetPortableStateImage(node) is not null)
        {
            int size = LogicalToDeviceUnits(PortableCheckSize);
            checkBounds = new Rectangle(contentLeft, rowTop + Math.Max(0, (rowHeight - size) / 2), size, size);
            contentLeft += size + PortableImageGap;
        }

        Image? image = GetPortableNodeImage(node, ReferenceEquals(GetPortableSelectedNode(), node));
        Rectangle imageBounds = Rectangle.Empty;
        if (image is not null && ImageList is not null)
        {
            Size imageSize = ImageList.ImageSize;
            imageBounds = new Rectangle(
                contentLeft,
                rowTop + Math.Max(0, (rowHeight - imageSize.Height) / 2),
                imageSize.Width,
                imageSize.Height);
            contentLeft += imageSize.Width + PortableImageGap;
        }

        Font font = node.NodeFont ?? Font;
        Size measured = TextRenderer.MeasureText(node.Text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        Rectangle textBounds = new(
            contentLeft,
            rowTop,
            measured.Width + (2 * PortableLabelPadding),
            rowHeight);
        return new PortableNodeLayout(node, rowBounds, glyphBounds, checkBounds, imageBounds, textBounds);
    }

    private Image? GetPortableNodeImage(TreeNode node, bool selected)
    {
        if (ImageList is null || ImageList.Images.Count == 0)
        {
            return null;
        }

        string key = selected ? node.SelectedImageKey : node.ImageKey;
        if (!string.IsNullOrEmpty(key) && ImageList.Images.ContainsKey(key))
        {
            return ImageList.Images[key];
        }

        int index = selected ? node.SelectedImageIndex : node.ImageIndex;
        if (index < 0)
        {
            index = selected ? SelectedImageIndex : ImageIndex;
        }

        return index >= 0 && index < ImageList.Images.Count ? ImageList.Images[index] : null;
    }

    private int GetPortableRowHeight()
        => Math.Max(ItemHeight, ImageList?.ImageSize.Height ?? 0);

    private int GetPortableMaximumScrollOffset() => GetPortableBars().MaximumVertical;

    private void SetPortableVerticalScrollOffset(int value)
    {
        int next = Math.Clamp(value, 0, GetPortableMaximumScrollOffset());
        if (_portableVerticalScrollOffset == next)
        {
            return;
        }

        _portableVerticalScrollOffset = next;
        _topNode = null;
        Invalidate();
    }

    private TreeNode? GetPortableFirstVisibleNode()
    {
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            return layout.Node;
        }

        return null;
    }

    private TreeNode? GetPortableLastVisibleNode()
    {
        TreeNode? result = null;
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            result = layout.Node;
        }

        return result;
    }

    /// <summary>The row before or after a node, or after the closest node above it that is not in a collapsed one.</summary>
    internal TreeNode? GetPortableVisibleNeighbor(TreeNode node, int direction)
    {
        TreeNode row = node;
        for (TreeNode? parent = node.Parent; parent is not null; parent = parent.Parent)
        {
            if (!parent.IsExpanded)
            {
                row = parent;
            }
        }

        return GetPortableAdjacentNode(row, direction);
    }

    /// <summary>The nodes whose rows can be seen now.</summary>
    internal IEnumerable<TreeNode> GetPortableNodesInView()
    {
        Rectangle client = ClientRectangle;
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            if (layout.RowBounds.Top >= client.Bottom)
            {
                yield break;
            }

            if (layout.RowBounds.Bottom > client.Top)
            {
                yield return layout.Node;
            }
        }
    }

    private TreeNode? GetPortableAdjacentNode(TreeNode node, int direction)
    {
        TreeNode? previous = null;
        bool returnNext = false;
        foreach (PortableNodeLayout layout in EnumeratePortableLayouts())
        {
            if (returnNext)
            {
                return layout.Node;
            }

            if (ReferenceEquals(layout.Node, node))
            {
                returnNext = direction > 0;
                if (direction < 0)
                {
                    return previous;
                }
            }

            previous = layout.Node;
        }

        return null;
    }
}
#pragma warning restore RS0016
#endif
