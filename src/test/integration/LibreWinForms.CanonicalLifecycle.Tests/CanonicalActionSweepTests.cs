// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    /// <summary>Every control takes the pointer, the wheel, keys and text without a call into Windows.</summary>
    [Fact]
    public void InputToShownControlsNeedsNoNativeCall()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        List<string> failures = [];
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        foreach (Type type in typeof(Control).Assembly.GetExportedTypes()
            .Where(type => type.IsSubclassOf(typeof(Control)) && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) is not null)
            .Where(type => type.GetCustomAttribute<ObsoleteAttribute>() is null && !typeof(IDataGridViewEditingControl).IsAssignableFrom(type)
                && !type.IsAssignableTo(typeof(Form)) && !type.IsAssignableTo(typeof(ToolStripDropDown)) && type != typeof(TabPage))
            .OrderBy(type => type.Name))
        {
            using Form form = new() { ShowIcon = false, ClientSize = new Size(300, 200) };
            Control control = (Control)Activator.CreateInstance(type)!;
            Fill(control);
            control.Bounds = new Rectangle(0, 0, 200, 150);
            form.Controls.Add(control);
            Step("show", form.Show);
            Step("activate", () => platform.SendFormInput(form, LibreInputEventKind.FocusGained));
            foreach (Point point in new Point[] { new(5, 5), new(30, 30), new(190, 10), new(190, 140) })
            {
                Step("move", () => SendPointer(platform, form, LibreInputEventKind.PointerMove, point));
                Step("hover", () => typeof(Control).GetMethod("OnMouseHover", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(control, [EventArgs.Empty]));
                foreach (LibrePointerButton button in new[] { LibrePointerButton.Primary, LibrePointerButton.Primary, LibrePointerButton.Secondary })
                {
                    Step($"press {button}", () => Send(LibreInputEventKind.PointerDown, point, button));
                    Step($"release {button}", () => Send(LibreInputEventKind.PointerUp, point, button));
                }

                Step("wheel", () => platform.SendControlInput(form, new(LibreInputEventKind.PointerWheel, 1, LibreInputModifiers.None, LibreKey.Unknown,
                    null, new(point.X, point.Y), new(0, -120), LibrePointerButton.None)));
            }

            Step("focus", () => control.Focus());
            foreach (LibreKey key in Enum.GetValues<LibreKey>())
            {
                Step($"key {key}", () => SendDropdownKey(platform, form, key));
            }

            foreach (LibreKey key in new[] { LibreKey.A, LibreKey.C, LibreKey.V, LibreKey.X, LibreKey.Z, LibreKey.Home, LibreKey.End, LibreKey.Tab })
            {
                Step($"Ctrl+{key}", () => SendDropdownKey(platform, form, key, LibreInputModifiers.Control));
                Step($"Alt+{key}", () => SendDropdownKey(platform, form, key, LibreInputModifiers.Alt));
            }

            Step("text a", () => SendDropdownText(platform, form, "a"));
            Step("text 1", () => SendDropdownText(platform, form, "1"));
            Step("invalidate", () => control.Invalidate(new Region(new Rectangle(1, 1, 5, 5))));
            Step("leave", () => platform.SendFormInput(form, LibreInputEventKind.FocusLost));
            Step("close", form.Close);

            void Send(LibreInputEventKind kind, Point point, LibrePointerButton button)
                => platform.SendControlInput(form, new(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null, new(point.X, point.Y), default, button));

            void Step(string name, Action action) => RunSweepStep(platform, $"{type.Name} {name}", action, failures);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    /// <summary>The methods that programs call on shown controls work without a call into Windows.</summary>
    [Fact]
    public void MethodsOfShownControlsNeedNoNativeCall()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        List<string> failures = [];
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);

        On<TreeView>("BeginEdit and EndEdit", c =>
        {
            c.LabelEdit = true;
            c.Nodes[0].BeginEdit();
            c.Nodes[0].EndEdit(cancel: true);
        });
        On<TreeView>("nodes", c =>
        {
            c.Nodes[0].Nodes.Add("child").Nodes.Add("grandchild");
            c.ExpandAll();
            c.CollapseAll();
            c.Nodes[0].Toggle();
            c.Nodes[0].EnsureVisible();
            c.SelectedNode = c.Nodes[0];
            _ = c.Nodes[0].Bounds;
            _ = c.Nodes[0].NextVisibleNode;
            c.GetNodeAt(5, 5);
            c.HitTest(5, 5);
            c.Nodes[0].Checked = true;
            c.Nodes[0].ForeColor = Color.Red;
            c.Nodes[0].Text = "new";
            c.Sort();
            c.BeginUpdate();
            c.EndUpdate();
            c.Nodes.RemoveAt(0);
            c.Nodes.Clear();
        });
        On<ListView>("items", c =>
        {
            c.View = View.Details;
            c.Columns.Add("a");
            c.Columns.Add("b");
            c.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
            c.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            ListViewItem item = c.Items.Add("new");
            item.SubItems.Add("sub");
            item.Group = c.Groups.Add("g", "group");
            item.Selected = true;
            item.Checked = true;
            item.EnsureVisible();
            c.LabelEdit = true;
            item.BeginEdit();
            c.FindItemWithText("new");
            c.HitTest(5, 5);
            c.GetItemAt(5, 5);
            c.Sort();
            c.ArrangeIcons();
            c.RedrawItems(0, 0, true);
            c.Columns.RemoveAt(0);
            c.Items.Remove(item);
            c.Clear();
        });
        On<TabControl>("pages", c =>
        {
            c.TabPages.Add("one");
            c.TabPages.Add("two");
            c.SelectTab(1);
            c.TabPages[0].Text = "new";
            c.TabPages.Insert(0, "zero");
            c.GetTabRect(0);
            c.DeselectTab(1);
            c.TabPages[0].ToolTipText = "tip";
            c.TabPages.RemoveAt(0);
            c.TabPages.Clear();
        });
        foreach (ComboBoxStyle style in Enum.GetValues<ComboBoxStyle>())
        {
            On<ComboBox>($"items {style}", c =>
            {
                c.DropDownStyle = style;
                c.Items.AddRange(["x", "xy"]);
                c.SelectedIndex = 1;
                c.FindString("x");
                c.DroppedDown = true;
                c.Items.Insert(0, "first");
                c.Items.RemoveAt(1);
                c.DropDownHeight = 50;
                c.BeginUpdate();
                c.EndUpdate();
                c.DroppedDown = false;
                c.Select(0, 1);
                c.SelectAll();
                c.Text = "xy";
            });
        }

        On<TextBox>("editing", EditText);
        On<MaskedTextBox>("editing", EditText);
        On<RichTextBox>("editing", c =>
        {
            EditText(c);
            c.SelectionColor = Color.Red;
            c.SelectionFont = c.Font;
            c.Find("line");
        });
        On<NumericUpDown>("steps", c =>
        {
            c.UpButton();
            c.DownButton();
            c.Select(0, 1);
            c.Validate();
        });
        On<DomainUpDown>("steps", c =>
        {
            c.Items.Add("x");
            c.UpButton();
            c.DownButton();
        });
        On<DataGridView>("cells", c =>
        {
            c.Columns.Clear();
            c.Columns.Add("a", "a");
            c.Columns.Add(new DataGridViewComboBoxColumn { Items = { "x", "y" }, DropDownWidth = 200 });
            c.Columns.Add(new DataGridViewCheckBoxColumn());
            c.Columns.Add(new DataGridViewLinkColumn());
            for (int i = 0; i < 60; i++)
            {
                c.Rows.Add("text", "x", true, "link");
            }

            c.FirstDisplayedScrollingRowIndex = 5;
            c.FirstDisplayedScrollingRowIndex = 6;
            for (int column = 0; column < 4; column++)
            {
                c.CurrentCell = c.Rows[7].Cells[column];
                c.BeginEdit(selectAll: true);
                if (c.EditingControl is ComboBox combo)
                {
                    combo.DroppedDown = true;
                    combo.DroppedDown = false;
                }

                c.NotifyCurrentCellDirty(true);
                c.EndEdit();
            }

            c.CancelEdit();
            c.AutoResizeColumns();
            c.AutoResizeRows();
            c.Sort(c.Columns[0], System.ComponentModel.ListSortDirection.Descending);
            c.HorizontalScrollingOffset = 5;
            c.SelectAll();
            c.GetClipboardContent();
            c.Rows.RemoveAt(0);
            c.CurrentCell = null;
        });
        On<PropertyGrid>("view", c =>
        {
            c.SelectedObject = new Button();
            c.PropertySort = PropertySort.Alphabetical;
            c.ExpandAllGridItems();
            c.CollapseAllGridItems();
            c.Refresh();
            c.ResetSelectedProperty();
            c.SelectedObject = null;
        });
        On<Panel>("scrolling", c =>
        {
            c.AutoScroll = true;
            c.Controls.Add(new Button { Location = new Point(900, 900) });
            c.AutoScrollPosition = new Point(20, 20);
            c.ScrollControlIntoView(c.Controls[^1]);
        });
        On<Panel>("tool tip and error", c =>
        {
            using ToolTip tip = new();
            tip.SetToolTip(c, "tip");
            tip.Show("tip", c, 100);
            tip.Hide(c);
            using ErrorProvider error = new() { ContainerControl = c.FindForm()! };
            error.SetError(c, "error");
            error.SetIconAlignment(c, ErrorIconAlignment.MiddleLeft);
            error.SetError(c, "other error");
            error.Clear();
        });
        On<Panel>("general", c =>
        {
            c.Region = new Region(new Rectangle(0, 0, 50, 50));
            c.Region = null;
            c.Invalidate(new Region(new Rectangle(0, 0, 5, 5)), invalidateChildren: true);
            c.Capture = true;
            c.Capture = false;
            c.BringToFront();
            c.SendToBack();
            c.Scale(new SizeF(1.5f, 1.5f));
            c.Hide();
            c.Show();
            c.Enabled = false;
            c.Enabled = true;
            c.Cursor = Cursors.Hand;
            c.UseWaitCursor = true;
            c.PointToScreen(default);
            _ = Control.MouseButtons;
            _ = Control.ModifierKeys;
            _ = Control.MousePosition;
            Control.IsKeyLocked(Keys.CapsLock);
            Control.FromHandle(c.Handle);
            Control.FromChildHandle(c.Handle);
            using Graphics graphics = c.CreateGraphics();
            c.Parent = null;
            c.Dispose();
        });
        On<Panel>("cursors", c =>
        {
            LinkLabel link = new() { Text = "link" };
            SplitContainer split = new();
            c.Controls.AddRange([link, split]);
            foreach (Control child in c.Controls)
            {
                PropertyInfo cursor = child.GetType().GetProperty("OverrideCursor", BindingFlags.NonPublic | BindingFlags.Instance)!;
                cursor.SetValue(child, Cursors.Hand);
                cursor.SetValue(child, null);
            }
        });
        On<ToolStrip>("items", c =>
        {
            ToolStripTextBox text = new();
            ToolStripComboBox combo = new() { Items = { "x" } };
            ToolStripDropDownButton down = new("down") { DropDownItems = { "one", "two" } };
            c.Items.AddRange([text, combo, down, new ToolStripButton("button"), new ToolStripProgressBar { Value = 50 }]);
            text.Focus();
            combo.Focus();
            combo.DroppedDown = true;
            combo.DroppedDown = false;
            down.ShowDropDown();
            down.HideDropDown();
            c.Items[^2].PerformClick();
        });
        On<Panel>("dialog owner", c =>
        {
            Form owner = c.FindForm()!;
            using Form child = new() { Owner = owner, ShowInTaskbar = false };
            child.Show();
            child.Activate();
            child.TopMost = true;
            child.WindowState = FormWindowState.Maximized;
            child.WindowState = FormWindowState.Normal;
            child.FormBorderStyle = FormBorderStyle.None;
            child.Close();
        });

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));

        static void EditText(TextBoxBase c)
        {
            c.Text = "one line";
            c.AppendText(" more");
            c.Select(0, 3);
            c.SelectedText = "two";
            c.SelectAll();
            c.DeselectAll();
            c.ScrollToCaret();
            c.GetCharIndexFromPosition(new Point(5, 5));
            c.GetPositionFromCharIndex(2);
            c.GetLineFromCharIndex(2);
            c.GetFirstCharIndexFromLine(0);
            _ = c.Lines;
            _ = c.CanUndo;
            c.Undo();
            c.ClearUndo();
            c.ReadOnly = true;
            c.ReadOnly = false;
            c.Clear();
        }

        void On<TControl>(string name, Action<TControl> action)
            where TControl : Control, new()
        {
            using Form form = new() { ShowIcon = false, ClientSize = new Size(300, 200) };
            TControl control = new() { Bounds = new Rectangle(0, 0, 200, 150) };
            Fill(control);
            form.Controls.Add(control);
            form.Show();
            platform.SendFormInput(form, LibreInputEventKind.FocusGained);
            RunSweepStep(platform, $"{typeof(TControl).Name} {name}", () => action(control), failures);
        }
    }

    [Fact]
    public void MdiParentKeepsAndArrangesItsChildren()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form parent = new() { IsMdiContainer = true, ClientSize = new Size(400, 300), ShowIcon = false };
        parent.Show();
        Form first = new() { MdiParent = parent, ShowIcon = false };
        Form second = new() { MdiParent = parent, ShowIcon = false };
        second.Controls.Add(new TextBox());
        first.Show();
        second.Show();
        Assert.Same(second, parent.ActiveMdiChild);
        first.Activate();
        Assert.Same(first, parent.ActiveMdiChild);
        second.Select();
        Assert.Same(second, parent.ActiveMdiChild);
        foreach (MdiLayout layout in Enum.GetValues<MdiLayout>())
        {
            parent.LayoutMdi(layout);
        }

        Assert.Equal(0, second.Left);
        Assert.True(first.Left >= second.Right);
        Rectangle bounds = second.Bounds;
        second.WindowState = FormWindowState.Maximized;
        Assert.Equal(parent.Controls.OfType<MdiClient>().Single().ClientRectangle, second.Bounds);
        second.WindowState = FormWindowState.Normal;
        Assert.Equal(bounds, second.Bounds);
        platform.SendFormInput(parent, LibreInputEventKind.FocusGained);
        SendDropdownKey(platform, parent, LibreKey.Tab, LibreInputModifiers.Control);
        Assert.Same(first, parent.ActiveMdiChild);
        SendPointer(platform, parent, LibreInputEventKind.PointerDown, InForm(parent, second, new Point(50, 50)));
        Assert.Same(second, parent.ActiveMdiChild);
        SendPointer(platform, parent, LibreInputEventKind.PointerUp, InForm(parent, second, new Point(50, 50)));
        second.Close();
        Assert.Same(first, parent.ActiveMdiChild);
        first.Hide();
        Assert.Null(parent.ActiveMdiChild);
        first.Show();
        SendDropdownKey(platform, parent, LibreKey.F4, LibreInputModifiers.Control);
        Assert.Empty(parent.MdiChildren);
        parent.IsMdiContainer = false;
    }

    private static void RunSweepStep(HeadlessPlatform platform, string name, Action action, List<string> failures)
    {
        try
        {
            action();
            for (int i = 0; i < 20; i++)
            {
                platform.PumpOnce();
            }
        }
        catch (Exception exception)
        {
            Exception inner = exception;
            while (inner is TargetInvocationException { InnerException: { } next })
            {
                inner = next;
            }

            // The step opened a dialog, which waits for the user.
            if (inner is InvalidOperationException && inner.Message.Contains("nested modal loop", StringComparison.Ordinal))
            {
                return;
            }

            string at = string.Join(" < ", (inner.StackTrace ?? "").Split('\n').Select(line => line.Trim())
                .Where(line => line.Contains(" System.Windows.Forms.", StringComparison.Ordinal)).Take(3)
                .Select(line => line[3..].Split('(')[0].Replace("System.Windows.Forms.", "", StringComparison.Ordinal)));
            string message = $"{inner.GetType().Name} {inner.Message.Split('\n')[0].Split(" or one of")[0]} {at}";
            if (!failures.Any(failure => failure.EndsWith(message, StringComparison.Ordinal)))
            {
                failures.Add($"{name}: {message}");
            }
        }
    }
}
