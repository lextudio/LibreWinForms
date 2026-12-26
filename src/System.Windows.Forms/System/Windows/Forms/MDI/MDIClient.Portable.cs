// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

#pragma warning disable RS0016 // Portable overrides implement inherited API without adding new public contracts.

namespace System.Windows.Forms;

/// <summary>
///  Stands in for the MDICLIENT window class: which child is active, and where the children are.
/// </summary>
public sealed partial class MdiClient
{
    /// <summary>How far each window of a cascade is from the one behind it.</summary>
    private const int CascadeOffset = 26;

    /// <summary>The children that show, the one in front first.</summary>
    private Form[] GetPortableVisibleChildren() => [.. Controls.OfType<Form>().Where(child => child.Visible)];

    internal void ActivatePortableChild(Form child)
    {
        if (ParentInternal is not Form parent || !child.Visible || parent.ActiveMdiChildInternal == child)
        {
            return;
        }

        child.BringToFront();
        parent.ActivatePortableMdiChild(child);
    }

    /// <summary>Activates the next child, or the one before, and puts the old one behind the others.</summary>
    internal void ActivateNextPortableChild(bool forward)
    {
        Form[] children = GetPortableVisibleChildren();
        if (children.Length < 2)
        {
            return;
        }

        if (forward)
        {
            children[0].SendToBack();
        }

        children[forward ? 1 : ^1].Activate();
    }

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control is Form child)
        {
            child.VisibleChanged += OnPortableChildVisibleChanged;
            OnPortableChildVisibleChanged(child, EventArgs.Empty);
        }
    }

    protected override void OnControlRemoved(ControlEventArgs e)
    {
        base.OnControlRemoved(e);
        if (e.Control is Form child)
        {
            child.VisibleChanged -= OnPortableChildVisibleChanged;
            LeavePortableChild(child);
        }
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        foreach (Form child in GetPortableVisibleChildren())
        {
            child.UpdatePortableMdiChildBounds();
        }
    }

    private void OnPortableChildVisibleChanged(object? sender, EventArgs e)
    {
        Form child = (Form)sender!;
        if (child.Visible)
        {
            ActivatePortableChild(child);
        }
        else
        {
            LeavePortableChild(child);
        }
    }

    private void LeavePortableChild(Form child)
    {
        if (ParentInternal is Form parent && parent.ActiveMdiChildInternal == child)
        {
            parent.ActivatePortableMdiChild(GetPortableVisibleChildren().FirstOrDefault(other => other != child));
        }
    }

    private void LayoutPortableMdi(MdiLayout value)
    {
        Form[] children = [.. GetPortableVisibleChildren().Where(child => child.WindowState != FormWindowState.Minimized)];
        Size area = ClientSize;
        if (children.Length == 0 || value == MdiLayout.ArrangeIcons)
        {
            return;
        }

        foreach (Form child in children)
        {
            child.WindowState = FormWindowState.Normal;
        }

        if (value == MdiLayout.Cascade)
        {
            // The window in front is the last of the cascade.
            Size size = new(area.Width * 3 / 4, area.Height * 3 / 4);
            int steps = Math.Max(1, Math.Min(area.Width - size.Width, area.Height - size.Height) / CascadeOffset + 1);
            for (int i = 0; i < children.Length; i++)
            {
                int offset = i % steps * CascadeOffset;
                children[^(i + 1)].Bounds = new Rectangle(new Point(offset, offset), size);
            }

            return;
        }

        int rows = (int)Math.Sqrt(children.Length);
        int columns = children.Length / rows;
        if (value == MdiLayout.TileHorizontal)
        {
            (rows, columns) = (columns, rows);
        }

        int index = 0;
        for (int column = 0; column < columns; column++)
        {
            // The last columns take the windows that are left over.
            int count = children.Length / columns + (column >= columns - children.Length % columns ? 1 : 0);
            int left = area.Width * column / columns;
            int right = area.Width * (column + 1) / columns;
            for (int row = 0; row < count; row++)
            {
                int top = area.Height * row / count;
                children[index++].Bounds = Rectangle.FromLTRB(left, top, right, area.Height * (row + 1) / count);
            }
        }
    }
}
#endif
