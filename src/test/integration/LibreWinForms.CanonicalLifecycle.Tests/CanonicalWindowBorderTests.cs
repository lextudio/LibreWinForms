// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Numerics;
using System.Windows.Forms;
using ProGPU.Scene;
using PrimitivePathGeometry = ProGPU.Vector.PrimitivePathGeometry;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Theory]
    [InlineData(BorderStyle.None)]
    [InlineData(BorderStyle.FixedSingle)]
    [InlineData(BorderStyle.Fixed3D)]
    public void BorderLiesOutsideTheClientAreaAndItsChildren(BorderStyle style)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        // The test platform has unusual sizes, the same as Windows may have.
        Size border = style switch
        {
            BorderStyle.FixedSingle => SystemInformation.BorderSize,
            BorderStyle.Fixed3D => SystemInformation.Border3DSize,
            _ => Size.Empty,
        };
        using Panel panel = new() { Size = new(100, 90), BackColor = Color.Yellow, BorderStyle = style };
        using UserControl user = new() { Size = new(100, 90), BackColor = Color.Yellow, BorderStyle = style };
        using PictureBox picture = new() { Size = new(100, 90), BackColor = Color.Yellow, BorderStyle = style };
        using TreeView tree = new() { Size = new(100, 90), BackColor = Color.Yellow, BorderStyle = style };
        panel.Controls.Add(new Panel { BackColor = Color.Red, Size = new(10, 10) });
        foreach (Control control in new Control[] { panel, user, picture, tree })
        {
            ForceBorderHandle(control);
            Assert.Equal(new Size(100, 90) - border - border, control.ClientSize);
            using Bitmap bitmap = DrawBordered(control);
            if (style == BorderStyle.FixedSingle)
            {
                Assert.Equal(PortableSystemColor.Resolve(SystemColors.WindowFrame).ToArgb(), bitmap.GetPixel(0, 20).ToArgb());
                Assert.Equal(PortableSystemColor.Resolve(SystemColors.WindowFrame).ToArgb(), bitmap.GetPixel(99, 89).ToArgb());
            }
            else if (style == BorderStyle.Fixed3D)
            {
                Assert.Equal(PortableSystemColor.Resolve(SystemColors.ControlDark).ToArgb(), bitmap.GetPixel(0, 20).ToArgb());
            }

            Assert.Equal(Color.Yellow.ToArgb(), bitmap.GetPixel(border.Width, 50).ToArgb());
        }

        using Bitmap drawn = DrawBordered(panel);
        Assert.Equal(Color.Red.ToArgb(), drawn.GetPixel(border.Width, border.Height).ToArgb());
        Assert.Equal(Color.Red.ToArgb(), drawn.GetPixel(border.Width + 9, border.Height + 9).ToArgb());
        Assert.Equal(Color.Yellow.ToArgb(), drawn.GetPixel(border.Width + 10, border.Height + 10).ToArgb());

        panel.BorderStyle = BorderStyle.None;
        Assert.Equal(panel.Size, panel.ClientSize);
    }

    [Fact]
    public void LabelHasAThinBorderInBothStyles()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        using Label label = new() { Size = new(60, 50), BackColor = Color.Yellow, BorderStyle = BorderStyle.FixedSingle };
        ForceBorderHandle(label);
        Assert.Equal(new Size(60, 50) - SystemInformation.BorderSize - SystemInformation.BorderSize, label.ClientSize);
        using (Bitmap bitmap = DrawBordered(label))
        {
            Assert.Equal(PortableSystemColor.Resolve(SystemColors.WindowFrame).ToArgb(), bitmap.GetPixel(30, 0).ToArgb());
            Assert.Equal(Color.Yellow.ToArgb(), bitmap.GetPixel(30, SystemInformation.BorderSize.Height).ToArgb());
        }

        label.BorderStyle = BorderStyle.Fixed3D;
        Assert.Equal(new Size(60, 50) - SystemInformation.BorderSize - SystemInformation.BorderSize, label.ClientSize);
        using (Bitmap bitmap = DrawBordered(label))
        {
            Assert.Equal(PortableSystemColor.Resolve(SystemColors.ControlDark).ToArgb(), bitmap.GetPixel(30, 0).ToArgb());
            Assert.Equal(Color.Yellow.ToArgb(), bitmap.GetPixel(30, SystemInformation.BorderSize.Height).ToArgb());
        }
    }

    [Fact]
    public void ProgressBarShowsTheEmptyPartInAFrame()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        System.Windows.Forms.VisualStyles.VisualStyleState before = Application.VisualStyleState;
        Application.VisualStyleState = System.Windows.Forms.VisualStyles.VisualStyleState.NoneEnabled;
        try
        {
            using ProgressBar bar = new() { Size = new(102, 20), Value = 50 };
            ForceBorderHandle(bar);
            using Bitmap bitmap = DrawBordered(bar);
            Assert.NotEqual(bitmap.GetPixel(25, 10).ToArgb(), bitmap.GetPixel(75, 10).ToArgb());
            Assert.NotEqual(bitmap.GetPixel(0, 10).ToArgb(), bitmap.GetPixel(25, 10).ToArgb());
            Assert.NotEqual(bitmap.GetPixel(75, 0).ToArgb(), bitmap.GetPixel(75, 10).ToArgb());
        }
        finally
        {
            Application.VisualStyleState = before;
        }
    }

    [Theory]
    [InlineData(BorderStyle.None, LeftRightAlignment.Right, RightToLeft.No)]
    [InlineData(BorderStyle.FixedSingle, LeftRightAlignment.Right, RightToLeft.No)]
    [InlineData(BorderStyle.Fixed3D, LeftRightAlignment.Right, RightToLeft.No)]
    [InlineData(BorderStyle.Fixed3D, LeftRightAlignment.Left, RightToLeft.No)]
    [InlineData(BorderStyle.Fixed3D, LeftRightAlignment.Right, RightToLeft.Yes)]
    public void UpDownHasAWindowBorderWithoutVisualStyles(BorderStyle style, LeftRightAlignment align, RightToLeft rtl)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        System.Windows.Forms.VisualStyles.VisualStyleState before = Application.VisualStyleState;
        Application.VisualStyleState = System.Windows.Forms.VisualStyles.VisualStyleState.NoneEnabled;
        try
        {
            Size border = style switch
            {
                BorderStyle.FixedSingle => SystemInformation.BorderSize,
                BorderStyle.Fixed3D => SystemInformation.Border3DSize,
                _ => Size.Empty,
            };
            foreach (UpDownBase box in new UpDownBase[] { new NumericUpDown(), new DomainUpDown() })
            {
                using (box)
                {
                    box.Width = 100;
                    box.BorderStyle = style;
                    box.UpDownAlign = align;
                    box.RightToLeft = rtl;
                    ForceBorderHandle(box);
                    Assert.Equal(box.PreferredHeight, box.Height);
                    Assert.Equal(box.Size - border - border, box.ClientSize);
                    Rectangle edit = box.Controls[1].Bounds, buttons = box.Controls[0].Bounds;
                    Assert.True(box.ClientRectangle.Contains(edit), $"{edit} in {box.ClientRectangle}");
                    Assert.True(box.ClientRectangle.Contains(buttons), $"{buttons} in {box.ClientRectangle}");
                    Assert.False(edit.IntersectsWith(buttons));
                    Assert.True(edit.Height >= box.Font.Height, $"{edit.Height} for a font of {box.Font.Height}");
                    bool buttonsAtTheLeft = (align == LeftRightAlignment.Left) != (rtl == RightToLeft.Yes);
                    Assert.Equal(buttonsAtTheLeft, buttons.X < edit.X);

                    using Bitmap bitmap = DrawBordered(box);
                    int middle = box.Height / 2, right = box.Width - 1, bottom = box.Height - 1;
                    if (style == BorderStyle.FixedSingle)
                    {
                        int frame = PortableSystemColor.Resolve(SystemColors.WindowFrame).ToArgb();
                        Assert.All(new[] { (0, middle), (50, 0), (right, middle), (50, bottom) },
                            p => Assert.Equal(frame, bitmap.GetPixel(p.Item1, p.Item2).ToArgb()));
                    }
                    else if (style == BorderStyle.Fixed3D)
                    {
                        int dark = PortableSystemColor.Resolve(SystemColors.ControlDark).ToArgb();
                        int light = PortableSystemColor.Resolve(SystemColors.ControlLightLight).ToArgb();
                        Assert.Equal(dark, bitmap.GetPixel(0, middle).ToArgb());
                        Assert.Equal(dark, bitmap.GetPixel(50, 0).ToArgb());
                        Assert.Equal(light, bitmap.GetPixel(right, middle).ToArgb());
                        Assert.Equal(light, bitmap.GetPixel(50, bottom).ToArgb());
                    }
                }
            }
        }
        finally
        {
            Application.VisualStyleState = before;
        }
    }

    [Fact]
    public void UpDownDrawsItsOwnFrameWithVisualStyles()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        System.Windows.Forms.VisualStyles.VisualStyleState before = Application.VisualStyleState;
        Application.EnableVisualStyles();
        Application.VisualStyleState = System.Windows.Forms.VisualStyles.VisualStyleState.ClientAndNonClientAreasEnabled;
        try
        {
            Assert.True(Application.RenderWithVisualStyles);
            foreach (LeftRightAlignment align in new[] { LeftRightAlignment.Right, LeftRightAlignment.Left })
            {
                using NumericUpDown box = new() { Width = 100, UpDownAlign = align };
                ForceBorderHandle(box);
                Assert.Equal(box.Size, box.ClientSize);
                using Bitmap bitmap = DrawBordered(box);
                int back = box.BackColor.ToArgb();
                Assert.NotEqual(back, bitmap.GetPixel(50, 0).ToArgb());
                Assert.NotEqual(back, bitmap.GetPixel(50, box.Height - 1).ToArgb());
                Assert.NotEqual(back, bitmap.GetPixel(align == LeftRightAlignment.Right ? 0 : box.Width - 1, box.Height / 2).ToArgb());
            }
        }
        finally
        {
            Application.VisualStyleState = before;
        }
    }

    // Any other clip needs a mask, whose shaders took more than ten seconds in the first frame on Windows without a GPU.
    [Theory]
    [InlineData(BorderStyle.FixedSingle)]
    [InlineData(BorderStyle.Fixed3D)]
    public void BordersClipWithRectanglesOnly(BorderStyle style)
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        foreach (Control control in new Control[]
        {
            new Label { BorderStyle = style },
            new Panel { BorderStyle = style },
            new PictureBox { BorderStyle = style },
            new TextBox { BorderStyle = style, Multiline = true },
            new MaskedTextBox { BorderStyle = style },
            new TreeView { BorderStyle = style },
            new NumericUpDown { BorderStyle = style },
        })
        {
            using (control)
            {
                control.Size = new(100, 90);
                ForceBorderHandle(control);
                DrawingContext context = new();
                using (Graphics graphics = Graphics.FromProGpuDrawingContext(context, new(0, 0, 100, 90), Matrix4x4.Identity, 96, 96))
                {
                    LibreControlHosting.Paint(control, graphics, new Rectangle(0, 0, 100, 90));
                }

                RenderCommand[] clips = context.Commands.Where(c => c.Type == RenderCommandType.PushGeometryClip).ToArray();
                Assert.NotEmpty(clips);
                Assert.All(clips, c => Assert.True(
                    PrimitivePathGeometry.TryGetAxisAlignedRectangleBounds(c.Path!, out _, out _), control.GetType().Name));
            }
        }
    }

    private static void ForceBorderHandle(Control control) => _ = control.Handle;

    private static Bitmap DrawBordered(Control control)
    {
        Bitmap bitmap = new(control.Width, control.Height);
        control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, control.Size));
        return bitmap;
    }
}
