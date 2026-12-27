// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel.Design;
using System.Drawing;
using System.Drawing.Design;
using System.Reflection;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // One control is selected by a click, made wider by its handle and moved, and another is drawn from the toolbox.
    [Fact]
    public void DesignSurfaceInAWindowFollowsTheMouse()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using DesignSurface surface = new();
        IDesignerHost host = (IDesignerHost)surface.GetService(typeof(IDesignerHost))!;
        IToolboxService toolbox = DispatchProxy.Create<IToolboxService, OneToolToolbox>();
        host.AddService(typeof(IToolboxService), toolbox);
        surface.BeginLoad(typeof(UserControl));
        surface.IsLoaded.Should().BeTrue(string.Join("; ", surface.LoadErrors.Cast<object>()));
        UserControl root = (UserControl)host.RootComponent;
        root.Size = new Size(300, 200);
        Button child = (Button)host.CreateComponent(typeof(Button));
        child.Bounds = new Rectangle(40, 40, 80, 32);
        root.Controls.Add(child);

        using Form window = new() { ShowIcon = false, ClientSize = new Size(400, 300) };
        Control view = (Control)surface.View;
        view.Dock = DockStyle.Fill;
        window.Controls.Add(view);
        window.Show();
        platform.SendFormInput(window, LibreInputEventKind.FocusGained);
        ISelectionService selection = (ISelectionService)host.GetService(typeof(ISelectionService))!;
        selection.SetSelectedComponents(new object[] { root });
        int clicked = 0;
        child.Click += (_, _) => clicked++;

        Point middle = child.PointToScreen(new Point(30, 16));
        Send(LibreInputEventKind.PointerMove, middle);
        Send(LibreInputEventKind.PointerDown, middle);
        Send(LibreInputEventKind.PointerUp, middle);
        selection.PrimarySelection.Should().BeSameAs(child);
        clicked.Should().Be(0);

        // The handle lies just outside the middle of the right edge.
        Drag(child.PointToScreen(new Point(child.Width + 3, child.Height / 2)), 40, 0);
        child.Bounds.Width.Should().BeGreaterThan(100);
        child.Location.Should().Be(new Point(40, 40));

        Point start = child.PointToScreen(new Point(50, 16));
        platform.DragDropHandler = (_, session) =>
        {
            LibrePoint near = new(start.X + 20, start.Y + 10);
            LibrePoint end = new(start.X + 40, start.Y + 20);
            LibreDragTransition entered = session.Enter(session.HitTest(near), 1, near, LibreDragDropEffects.Move);
            LibreDragDropEffects effect = session.Over(session.HitTest(end), 1, end, LibreDragDropEffects.Move);
            session.GiveFeedback(effect);
            return session.Drop(entered.Target, 0, end, effect);
        };
        Send(LibreInputEventKind.PointerMove, start);
        Send(LibreInputEventKind.PointerDown, start);
        Send(LibreInputEventKind.PointerMove, start + new Size(12, 6));
        Send(LibreInputEventKind.PointerUp, start + new Size(40, 20));
        child.Left.Should().BeInRange(70, 90);
        child.Top.Should().BeInRange(52, 68);

        ((OneToolToolbox)(object)toolbox).Tool = new ToolboxItem(typeof(CheckBox));
        Drag(root.PointToScreen(new Point(40, 120)), 90, 40);
        CheckBox drawn = root.Controls.OfType<CheckBox>().Should().ContainSingle().Subject;
        drawn.Left.Should().BeInRange(32, 48);
        drawn.Width.Should().BeInRange(80, 100);

        void Drag(Point from, int x, int y)
        {
            Send(LibreInputEventKind.PointerMove, from);
            Send(LibreInputEventKind.PointerDown, from);
            Send(LibreInputEventKind.PointerMove, from + new Size(x / 2, y / 2));
            Send(LibreInputEventKind.PointerMove, from + new Size(x, y));
            Send(LibreInputEventKind.PointerUp, from + new Size(x, y));
        }

        void Send(LibreInputEventKind kind, Point screen)
        {
            Point point = window.PointToClient(screen);
            platform.SendControlInput(window, new LibreInputEvent(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null,
                new LibrePoint(point.X, point.Y), default,
                kind == LibreInputEventKind.PointerMove ? LibrePointerButton.None : LibrePointerButton.Primary));
        }
    }

    // The designer of a panel without a border draws one, over the panel.
    [Fact]
    public void DesignerPaintsOverItsControl()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using DesignSurface surface = new();
        surface.BeginLoad(typeof(UserControl));
        IDesignerHost host = (IDesignerHost)surface.GetService(typeof(IDesignerHost))!;
        UserControl root = (UserControl)host.RootComponent;
        root.Size = new Size(200, 150);
        Panel panel = (Panel)host.CreateComponent(typeof(Panel));
        panel.Bounds = new Rectangle(20, 20, 60, 40);
        panel.BackColor = Color.White;
        root.Controls.Add(panel);
        using Bitmap picture = new(60, 40);
        panel.DrawToBitmap(picture, new Rectangle(0, 0, 60, 40));
        Enumerable.Range(0, 60).Should().Contain(x => picture.GetPixel(x, 0).GetBrightness() < 0.9f);
        picture.GetPixel(30, 20).ToArgb().Should().Be(Color.White.ToArgb());
    }

    public class OneToolToolbox : DispatchProxy
    {
        internal ToolboxItem? Tool { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case nameof(IToolboxService.GetSelectedToolboxItem):
                    return Tool;
                case nameof(IToolboxService.SelectedToolboxItemUsed):
                    Tool = null;
                    return null;
                default:
                    return targetMethod.ReturnType.IsValueType && targetMethod.ReturnType != typeof(void) ? Activator.CreateInstance(targetMethod.ReturnType) : null;
            }
        }
    }
}
