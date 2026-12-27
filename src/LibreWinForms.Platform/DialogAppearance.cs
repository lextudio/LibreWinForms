// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Drawing.Drawing2D;

namespace LibreWinForms.Platform;

/// <summary>What the color and the font dialog look like. The defaults are the system colors of the program.</summary>
public sealed class LibreDialogAppearance : IDisposable
{
    private const LibreTextFormat LabelFormat = LibreTextFormat.SingleLine | LibreTextFormat.VerticalCenter | LibreTextFormat.NoPrefix;
    internal const int Margin = 20;
    internal const int ButtonHeight = 30;
    private const int ButtonPadding = 16;
    private const int CommandMargin = 14;

    /// <summary>In units of the window, 96 to the inch. Null for the default font of the program.</summary>
    public Font? Font { get; init; }

    public Color Window { get; init; } = SystemColors.Window;
    public Color CommandArea { get; init; } = SystemColors.Control;
    public Color Separator { get; init; } = SystemColors.ControlDark;
    public Color Text { get; init; } = SystemColors.WindowText;
    public Color Button { get; init; } = SystemColors.Window;
    public Color ButtonHover { get; init; } = SystemColors.ControlLight;
    public Color ButtonPressed { get; init; } = SystemColors.ControlDark;
    public Color ButtonBorder { get; init; } = SystemColors.ControlDarkDark;
    public Color Accent { get; init; } = SystemColors.Highlight;
    public Color AccentText { get; init; } = SystemColors.HighlightText;
    public Color Focus { get; init; } = SystemColors.WindowText;

    public Color ScrollThumb { get; init; } = SystemColors.ControlDarkDark;

    /// <summary>High contrast has square corners and a thicker focus.</summary>
    public bool IsHighContrast { get; init; }

    public string OK { get; init; } = "OK";
    public string Cancel { get; init; } = "Cancel";
    public string Help { get; init; } = "Help";

    /// <summary>Gives the window its frame, before it is shown.</summary>
    public Action<ILibreWindow>? PrepareWindow { get; init; }

    public void Dispose() => Font?.Dispose();

    /// <summary>The top of the buttons in a window of this height.</summary>
    internal static int GetButtonTop(int height) => height - CommandMargin - ButtonHeight;

    internal void DrawBackground(Graphics graphics, LibreRectangle surface, int height)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int commandTop = GetButtonTop(height) - CommandMargin;
        using var window = new SolidBrush(Window);
        using var commandArea = new SolidBrush(CommandArea);
        using var separator = new SolidBrush(Separator);
        graphics.FillRectangle(commandArea, 0, 0, surface.Width, surface.Height);
        graphics.FillRectangle(window, 0, 0, surface.Width, commandTop);
        graphics.FillRectangle(separator, 0, commandTop, surface.Width, 1);
    }

    /// <summary>A border of a whole number of units inside of <paramref name="bounds"/>.</summary>
    internal void DrawBox(Graphics graphics, Rectangle bounds, Color fill, Color border, float thickness = 1f)
    {
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(border, thickness);
        RectangleF inner = RectangleF.Inflate(bounds, -thickness / 2f, -thickness / 2f);
        if (IsHighContrast)
        {
            graphics.FillRectangle(brush, inner);
            graphics.DrawRectangle(pen, inner.X, inner.Y, inner.Width, inner.Height);
            return;
        }

        graphics.FillRoundedRectangle(brush, inner, new SizeF(8f, 8f));
        graphics.DrawRoundedRectangle(pen, inner, new SizeF(8f, 8f));
    }

    /// <summary>What part of a list with more rows than <paramref name="visible"/> is seen.</summary>
    internal void DrawScrollThumb(Graphics graphics, Rectangle list, int count, int visible, int scroll)
    {
        float track = list.Height - 6f;
        float height = Math.Max(16f, track * visible / count);
        float top = list.Y + 3f + ((track - height) * scroll / (count - visible));
        using var brush = new SolidBrush(ScrollThumb);
        RectangleF thumb = new(list.Right - 9f, top, 6f, height);
        if (IsHighContrast) graphics.FillRectangle(brush, thumb);
        else graphics.FillRoundedRectangle(brush, thumb, new SizeF(6f, 6f));
    }

    internal void DrawFocus(Graphics graphics, Rectangle bounds)
    {
        using var pen = new Pen(Focus, IsHighContrast ? 2f : 1.5f);
        RectangleF outer = RectangleF.Inflate(bounds, 2.5f, 2.5f);
        if (IsHighContrast) graphics.DrawRectangle(pen, outer.X, outer.Y, outer.Width, outer.Height);
        else graphics.DrawRoundedRectangle(pen, outer, new SizeF(8f, 8f));
    }

    internal void DrawButton(
        Graphics graphics, ILibreTextRendererService text, Rectangle bounds, string value, bool isDefault, bool hot, bool pressed, bool showFocus)
    {
        Color fill = isDefault ? Accent : pressed ? ButtonPressed : hot ? ButtonHover : Button;
        if (isDefault && !IsHighContrast)
        {
            fill = Blend(fill, Window, pressed ? 0.18f : hot ? 0.09f : 0f);
        }

        DrawBox(graphics, bounds, fill, isDefault ? fill : ButtonBorder);
        if (showFocus) DrawFocus(graphics, bounds);
        text.DrawText(graphics, value, Font, bounds, isDefault ? AccentText : Text, Color.Transparent,
            LabelFormat | LibreTextFormat.HorizontalCenter);
    }

    internal void DrawCheckBox(
        Graphics graphics, ILibreTextRendererService text, Rectangle bounds, string value, bool isChecked, bool hot, bool showFocus)
    {
        var box = new Rectangle(bounds.X, bounds.Y + ((bounds.Height - 16) / 2), 16, 16);
        DrawBox(graphics, box, isChecked ? Accent : hot ? ButtonHover : Button, isChecked ? Accent : ButtonBorder);
        if (isChecked)
        {
            using var mark = new Pen(AccentText, 1.75f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            graphics.DrawLines(mark, [new PointF(box.X + 4f, box.Y + 8.2f), new PointF(box.X + 7f, box.Y + 11.2f), new PointF(box.X + 12.2f, box.Y + 5.2f)]);
        }

        if (showFocus) DrawFocus(graphics, bounds);
        DrawLabel(graphics, text, value, new Rectangle(bounds.X + 24, bounds.Y, bounds.Width - 24, bounds.Height), Text);
    }

    internal void DrawLabel(Graphics graphics, ILibreTextRendererService text, string value, Rectangle bounds, Color color)
        => text.DrawText(graphics, value, Font, bounds, color, Color.Transparent, LabelFormat | LibreTextFormat.EndEllipsis);

    /// <summary>The width of a button with this text, not less than <paramref name="minimum"/>.</summary>
    internal int GetButtonWidth(ILibreTextRendererService text, string value, int minimum = 88)
        => Math.Max(minimum, MeasureWidth(text, value) + (2 * ButtonPadding));

    internal int MeasureWidth(ILibreTextRendererService text, string value)
        => text.MeasureText(null, value, Font, new Size(int.MaxValue, int.MaxValue), LabelFormat).Width;

    private static Color Blend(Color from, Color to, float amount)
        => Color.FromArgb(
            (int)(from.R + ((to.R - from.R) * amount)),
            (int)(from.G + ((to.G - from.G) * amount)),
            (int)(from.B + ((to.B - from.B) * amount)));
}
