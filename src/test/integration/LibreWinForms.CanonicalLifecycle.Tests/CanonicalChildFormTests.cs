// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    /// <summary>
    ///  A form that is not top-level is a control in its parent, before and after its handle is made again.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChildFormLivesInItsParentWithoutAWindow(bool handleBeforeParent)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form owner = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using Panel panel = new() { Location = new Point(20, 10), Size = new Size(260, 180) };
        owner.Controls.Add(panel);
        using Form child = new()
        {
            FormBorderStyle = FormBorderStyle.None, ShowIcon = false, BackColor = Color.Olive, Size = new Size(200, 150), StartPosition = FormStartPosition.Manual,
        };
        using Button button = new() { Location = new Point(5, 6), Size = new Size(60, 30) };
        int clicks = 0;
        button.Click += (_, _) => clicks++;
        child.Controls.Add(button);
        if (handleBeforeParent)
        {
            // As a designer does with the form that it shows.
            _ = child.Handle;
        }

        child.TopLevel = false;
        panel.Controls.Add(child);
        child.Visible = true;
        owner.Show();
        Check();
        nint handle = child.Handle;
        child.RightToLeft = RightToLeft.Yes;
        Assert.NotEqual(handle, child.Handle);
        Check();
        child.ShowInTaskbar = false;
        child.FormBorderStyle = FormBorderStyle.FixedDialog;
        child.FormBorderStyle = FormBorderStyle.None;
        Check();

        void Check()
        {
            Assert.True(child.IsHandleCreated && child.Visible);
            using Bitmap bitmap = new(owner.ClientSize.Width, owner.ClientSize.Height);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                panel.DrawToBitmap(bitmap, new(Point.Empty, panel.Size));
            }

            Assert.Equal(Color.Olive.ToArgb(), bitmap.GetPixel(150, 120).ToArgb());
            int before = clicks;
            Point point = owner.PointToClient(button.PointToScreen(new Point(20, 12)));
            foreach (LibreInputEventKind kind in new[] { LibreInputEventKind.PointerDown, LibreInputEventKind.PointerUp })
            {
                platform.SendControlInput(owner, new(kind, 1, LibreInputModifiers.None, LibreKey.Unknown, null, new(point.X, point.Y), default, LibrePointerButton.Primary));
            }

            Assert.Equal(before + 1, clicks);
        }
    }
}
