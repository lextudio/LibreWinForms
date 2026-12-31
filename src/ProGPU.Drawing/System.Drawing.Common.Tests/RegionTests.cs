using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Xunit;

namespace ProGPU.SystemDrawing.Tests;

public sealed class RegionTests
{
    [Fact]
    public void RectangleDifferenceProducesExactDeterministicScans()
    {
        using var region = new Region(new RectangleF(0, 0, 10, 10));
        region.Exclude(new RectangleF(2, 2, 6, 6));

        RectangleF[] scans = region.GetRegionScans(new Matrix());

        Assert.Equal(
            new[]
            {
                new RectangleF(0, 0, 10, 2),
                new RectangleF(0, 2, 2, 6),
                new RectangleF(8, 2, 2, 6),
                new RectangleF(0, 8, 10, 2),
            },
            scans);
        Assert.True(region.IsVisible(1f, 1f));
        Assert.False(region.IsVisible(5f, 5f));
        Assert.False(region.IsVisible(new RectangleF(3, 3, 1, 1)));
        Assert.True(region.IsVisible(new RectangleF(1, 3, 2, 1)));
    }

    [Fact]
    public void RegionsOfRectanglesDrawWhatTheyContain()
    {
        var random = new Random(1);
        for (int round = 0; round < 6; round++)
        {
            using var region = new Region(new Rectangle(10, 10, 80, 80));
            for (int step = 0; step < 24; step++)
            {
                var rectangle = new Rectangle(random.Next(80), random.Next(80), 4 + random.Next(40), 4 + random.Next(40));
                switch (random.Next(6))
                {
                    case 0: region.Exclude(rectangle); break;
                    case 1: region.Xor(rectangle); break;
                    case 2: region.Intersect(new Rectangle(step / 4, step / 4, 100, 100)); break;
                    case 3 when step % 8 == 0: region.Complement(new Rectangle(0, 0, 110, 110)); break;
                    default: region.Union(rectangle); break;
                }
            }

            using var bitmap = new Bitmap(120, 120);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(Color.White);
                graphics.FillRegion(Brushes.Navy, region);
            }

            // Whole coordinates, so each pixel is in or out, whole.
            for (int y = 1; y < 120; y += 3)
            {
                for (int x = 1; x < 120; x += 3)
                {
                    Assert.True(region.IsVisible(x + 0.5f, y + 0.5f) == (bitmap.GetPixel(x, y).R < 128), $"round {round}, {x},{y}");
                }
            }
        }
    }

    [Fact]
    public void ManyRectanglesThatNearlyTouchClipWithoutHoles()
    {
        const int Rows = 19;
        const float RowHeight = 13.4f;
        using var region = new Region();
        region.MakeEmpty();
        for (int row = 0; row < Rows; row++)
        {
            region.Union(new RectangleF(3.3f, 2 + (row * RowHeight), 170.6f + row, RowHeight));
        }

        using var bitmap = new Bitmap(220, 270);
        using (Graphics graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.White);
            graphics.SetClip(region, CombineMode.Intersect);
            for (int row = 0; row < Rows; row++)
            {
                // A second clip, as for each line of a text.
                GraphicsState state = graphics.Save();
                graphics.IntersectClip(new RectangleF(0, 2 + (row * RowHeight), 220, RowHeight));
                graphics.FillRectangle(Brushes.Navy, 0, 0, 220, 270);
                graphics.Restore(state);
            }
        }

        for (int row = 0; row < Rows; row++)
        {
            int y = (int)(2 + ((row + 0.5f) * RowHeight));
            for (int x = 6; x < 172; x += 5)
            {
                Assert.Equal(Color.Navy.ToArgb(), bitmap.GetPixel(x, y).ToArgb());
            }

            Assert.Equal(Color.White.ToArgb(), bitmap.GetPixel(200, y).ToArgb());
        }
    }

    [Fact]
    public void InfiniteComplementStaysSymbolicAndHitTestsExactly()
    {
        using var region = new Region();
        region.Exclude(new RectangleF(10, 20, 30, 40));

        Assert.False(region.IsVisible(20f, 30f));
        Assert.True(region.IsVisible(-100f, -100f));
        Assert.False(region.GetRegionScans(new Matrix()).AsSpan().IsEmpty);
    }

    [Fact]
    public void RegionDataRoundTripsCurvesAndBooleanOperations()
    {
        using var path = new GraphicsPath(FillMode.Winding);
        path.AddEllipse(0, 0, 20, 10);
        using var original = new Region(path);
        original.Xor(new RectangleF(5, 2, 3, 4));

        RegionData data = original.GetRegionData();
        using var restored = new Region(data);

        Assert.Equal(original.IsVisible(1f, 5f), restored.IsVisible(1f, 5f));
        Assert.Equal(original.IsVisible(6f, 4f), restored.IsVisible(6f, 4f));
        Assert.Equal(original.IsVisible(30f, 30f), restored.IsVisible(30f, 30f));
    }

    [Fact]
    public void RegionSnapshotsInputPathAndCloneSharesValueSemantics()
    {
        using var path = new GraphicsPath();
        path.AddRectangle(new RectangleF(0, 0, 10, 10));
        using var original = new Region(path);
        using Region clone = original.Clone();

        path.Reset();
        original.Translate(100f, 0f);

        Assert.True(clone.IsVisible(5f, 5f));
        Assert.False(original.IsVisible(5f, 5f));
        Assert.True(original.IsVisible(105f, 5f));
    }

    [Fact]
    public void CurvedScanExtractionDoesNotClaimFalsePrecision()
    {
        using var path = new GraphicsPath();
        path.AddEllipse(0, 0, 20, 10);
        using var region = new Region(path);

        Assert.Throws<NotSupportedException>(() => region.GetRegionScans(new Matrix()));
    }

    [Fact]
    public void InvalidPortableRegionDataIsRejected()
    {
        using var source = new Region(new Rectangle(0, 0, 1, 1));
        RegionData data = source.GetRegionData();
        byte[] bytes = data.Data;
        bytes[0] ^= 0xff;
        data.Data = bytes;

        Assert.Throws<ArgumentException>(() => new Region(data));
    }
}
