using System.Drawing.Drawing2D;
using ProGPU.Scene;
using Xunit;

namespace System.Drawing.Tests;

/// <summary>A clip that stays as it is costs no commands.</summary>
public sealed class GraphicsClipCommandTests
{
    [Theory]
    [InlineData(0, 0, 100, 40, 0)] // the clip itself
    [InlineData(-5, -5, 200, 200, 0)] // around it
    [InlineData(10, 0, 50, 40, 4)] // smaller: to it and back
    public void TextInsideAnEqualClipAddsNoClip(int x, int y, int width, int height, int expected)
    {
        var context = new DrawingContext();
        using Graphics graphics = Graphics.FromProGpuDrawingContext(context);
        graphics.SetClip(new Rectangle(0, 0, 100, 40));
        int before = context.Commands.Count;
        GraphicsState state = graphics.Save();
        graphics.SetClip(new Rectangle(x, y, width, height), CombineMode.Intersect);
        Assert.Equal(RectangleF.Intersect(new(0, 0, 100, 40), new(x, y, width, height)), graphics.ClipBounds);
        graphics.Restore(state);
        Assert.Equal(new RectangleF(0, 0, 100, 40), graphics.ClipBounds);
        Assert.Equal(expected, context.Commands.Count - before);
    }

    [Fact]
    public void AClipUnderAnotherTransformOrShapeIsIntersected()
    {
        var context = new DrawingContext();
        using Graphics graphics = Graphics.FromProGpuDrawingContext(context);
        graphics.SetClip(new Rectangle(0, 0, 100, 40));
        graphics.TranslateTransform(50, 0);
        graphics.SetClip(new Rectangle(0, 0, 100, 40), CombineMode.Intersect);
        graphics.ResetTransform();
        Assert.Equal(new RectangleF(50, 0, 50, 40), graphics.ClipBounds);

        using var path = new GraphicsPath();
        path.AddEllipse(0, 0, 100, 40);
        graphics.SetClip(path);
        graphics.SetClip(new Rectangle(0, 0, 50, 40), CombineMode.Intersect);
        Assert.Equal(50, graphics.ClipBounds.Right, 0.01);
    }

    [Fact]
    public void RestoreBringsBackAClipThatWasReplacedAndKeepsTheStackPaired()
    {
        var context = new DrawingContext();
        using (Graphics graphics = Graphics.FromProGpuDrawingContext(context))
        {
            graphics.SetClip(new Rectangle(0, 0, 100, 40));
            GraphicsState outer = graphics.Save();
            GraphicsState inner = graphics.Save();
            graphics.ResetClip();
            graphics.Restore(inner);
            Assert.Equal(new RectangleF(0, 0, 100, 40), graphics.ClipBounds);

            // The clip of the state stands again, so this adds nothing.
            int before = context.Commands.Count;
            graphics.Restore(outer);
            Assert.Equal(before, context.Commands.Count);

            GraphicsState state = graphics.Save();
            GraphicsContainer container = graphics.BeginContainer();
            graphics.SetClip(new Rectangle(5, 5, 10, 10));
            graphics.Restore(state);
            Assert.Equal(new RectangleF(0, 0, 100, 40), graphics.ClipBounds);

            state = graphics.Save();
            graphics.CompositingMode = CompositingMode.SourceCopy;
            graphics.Restore(state);
            Assert.Equal(CompositingMode.SourceOver, graphics.CompositingMode);
            GC.KeepAlive(container);
        }

        int depth = 0;
        foreach (RenderCommand command in context.Commands)
        {
            if (command.Type is RenderCommandType.PushGeometryClip or RenderCommandType.PushBlendMode) depth++;
            if (command.Type is RenderCommandType.PopGeometryClip or RenderCommandType.PopBlendMode) depth--;
            Assert.True(depth >= 0);
        }

        Assert.Equal(0, depth);
    }
}
