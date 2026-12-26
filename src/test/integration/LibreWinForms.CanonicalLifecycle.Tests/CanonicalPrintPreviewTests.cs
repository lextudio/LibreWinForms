// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;
using LibreWinForms.ProGPU;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PrintPreviewDialogShowsThePagesOfADocument()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        platform.ActualTextRenderer = new ProGpuTextRendererService();
        try
        {
            ShowPreview(platform);
        }
        finally
        {
            platform.ActualTextRenderer = null;
        }
    }

    private static void ShowPreview(HeadlessPlatform platform)
    {
        using PrintDocument document = new() { PrintController = new StandardPrintController() };
        int pages = 0;
        document.PrintPage += (_, e) =>
        {
            e.Graphics!.FillRectangle(Brushes.Red, e.PageBounds);
            e.HasMorePages = ++pages < 2;
        };
        using PrintPreviewDialog dialog = new() { Document = document, ShowIcon = false, ClientSize = new Size(400, 300) };
        dialog.Show();
        using Bitmap bitmap = new(dialog.PrintPreviewControl.Width, dialog.PrintPreviewControl.Height);
        dialog.PrintPreviewControl.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));

        // The first paint posts the making of the pages.
        RunPosted(platform);
        dialog.PrintPreviewControl.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
        Assert.Equal(2, pages);
        Assert.Equal(Color.Red.ToArgb(), bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2).ToArgb());
    }
}
