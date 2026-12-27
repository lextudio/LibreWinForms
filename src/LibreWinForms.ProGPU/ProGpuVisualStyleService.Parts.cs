// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Drawing.Drawing2D;

namespace LibreWinForms.ProGPU;

// The parts that are more than a filled rectangle: their glyphs, their shape and what they leave transparent.
public sealed partial class ProGpuVisualStyleService
{
    private enum PartState
    {
        Normal,
        Hot,
        Pressed,
        Disabled,
        Focused,
    }

    private enum Direction
    {
        Up,
        Down,
        Left,
        Right,
    }

    /// <summary>The colors of one color mode. The dark ones go with those that SystemColors has in dark mode.</summary>
    private sealed record Palette
    {
        internal Color Line { get; init; } = Color.FromArgb(112, 112, 112);
        internal Color LightLine { get; init; } = Color.FromArgb(191, 191, 191);
        internal Color Accent { get; init; } = Color.FromArgb(0, 120, 215);
        internal Color PressedLine { get; init; } = Color.FromArgb(0, 84, 153);
        internal Color Glyph { get; init; } = Color.FromArgb(51, 51, 51);
        internal Color DisabledGlyph { get; init; } = Color.FromArgb(160, 160, 160);
        internal Color Text { get; init; } = Color.Black;
        internal Color DisabledText { get; init; } = Color.FromArgb(109, 109, 109);
        internal Color Face { get; init; } = Color.FromArgb(250, 250, 250);
        internal Color HotFace { get; init; } = Color.FromArgb(229, 241, 251);
        internal Color PressedFace { get; init; } = Color.FromArgb(204, 228, 247);
        internal Color Control { get; init; } = Color.FromArgb(240, 240, 240);
        internal Color Box { get; init; } = Color.White;
        internal Color Page { get; init; } = Color.FromArgb(250, 250, 250);
        internal Color Tab { get; init; } = Color.FromArgb(240, 240, 240);
        internal Color Header { get; init; } = Color.White;
        internal Color HotHeader { get; init; } = Color.FromArgb(217, 235, 249);
        internal Color PressedHeader { get; init; } = Color.FromArgb(188, 220, 244);
        internal Color HeaderLine { get; init; } = Color.FromArgb(229, 229, 229);
        internal Color Track { get; init; } = Color.FromArgb(240, 240, 240);
        internal Color TrackEdge { get; init; } = Color.White;
        internal Color ProgressTrack { get; init; } = Color.FromArgb(230, 230, 230);
        internal Color StatusLine { get; init; } = Color.FromArgb(215, 215, 215);
        internal Color HotItem { get; init; } = Color.FromArgb(229, 243, 255);
        internal Color SelectedItem { get; init; } = Color.FromArgb(204, 232, 255);
        internal Color UnfocusedItem { get; init; } = Color.FromArgb(217, 217, 217);
        internal Color ItemLine { get; init; } = Color.FromArgb(153, 209, 255);
    }

    private static readonly Palette s_light = new();
    private static readonly Palette s_dark = new()
    {
        Line = Color.FromArgb(155, 155, 155),
        LightLine = Color.FromArgb(100, 100, 100),
        Accent = Color.FromArgb(76, 194, 255),
        PressedLine = Color.FromArgb(153, 216, 255),
        Glyph = Color.FromArgb(240, 240, 240),
        DisabledGlyph = Color.FromArgb(120, 120, 120),
        Text = Color.FromArgb(240, 240, 240),
        DisabledText = Color.FromArgb(150, 150, 150),
        Face = Color.FromArgb(51, 51, 51),
        HotFace = Color.FromArgb(69, 69, 69),
        PressedFace = Color.FromArgb(85, 85, 85),
        Control = Color.FromArgb(32, 32, 32),
        Box = Color.FromArgb(50, 50, 50),
        Page = Color.FromArgb(32, 32, 32),
        Tab = Color.FromArgb(51, 51, 51),
        Header = Color.FromArgb(50, 50, 50),
        HotHeader = Color.FromArgb(69, 69, 69),
        PressedHeader = Color.FromArgb(85, 85, 85),
        HeaderLine = Color.FromArgb(100, 100, 100),
        Track = Color.FromArgb(43, 43, 43),
        TrackEdge = Color.FromArgb(55, 55, 55),
        ProgressTrack = Color.FromArgb(60, 60, 60),
        StatusLine = Color.FromArgb(60, 60, 60),
        HotItem = Color.FromArgb(55, 65, 75),
        SelectedItem = Color.FromArgb(38, 79, 120),
        UnfocusedItem = Color.FromArgb(70, 70, 70),
        ItemLine = Color.FromArgb(90, 140, 190),
    };

    // Application.SetColorMode switches the system colors.
#pragma warning disable SYSLIB5002
    private static bool IsDark => SystemColors.UseAlternativeColorSet;
#pragma warning restore SYSLIB5002

    private static Palette Colors => IsDark ? s_dark : s_light;

    /// <summary>What a state number means for this part; the numbers differ from part to part.</summary>
    private static PartState GetPartState(string className, int part, int state)
    {
        int index = className.ToUpperInvariant() switch
        {
            // Unchecked, checked and mixed have four states each.
            "BUTTON" when part is 2 or 3 && state > 0 => ((state - 1) % 4) + 1,
            // Tracks and ticks have one state. A thumb has the focus before it is disabled.
            "TRACKBAR" => state switch { 4 => 5, 5 => 4, _ => state },
            "TAB" when part is 9 or 10 => 1,
            _ => state,
        };
        return index switch
        {
            2 => PartState.Hot,
            3 => PartState.Pressed,
            4 => PartState.Disabled,
            5 => PartState.Focused,
            _ => PartState.Normal,
        };
    }

    private static Color FaceOf(PartState state) => state switch
    {
        PartState.Hot => Colors.HotFace,
        PartState.Pressed => Colors.PressedFace,
        PartState.Disabled => Colors.Control,
        _ => Colors.Face,
    };

    private static Color LineOf(PartState state) => state switch
    {
        PartState.Hot or PartState.Focused => Colors.Accent,
        PartState.Pressed => Colors.PressedLine,
        PartState.Disabled => Colors.LightLine,
        _ => Colors.Line,
    };

    private static Color GlyphOf(PartState state) => state == PartState.Disabled ? Colors.DisabledGlyph : Colors.Glyph;

    /// <summary>True for the parts that show what is behind them somewhere.</summary>
    private static bool IsTransparent(string className, int part) => className.ToUpperInvariant() switch
    {
        "BUTTON" => part is 2 or 4,
        "COMBOBOX" => part is 6 or 7,
        "HEADER" => part == 4,
        "REBAR" or "TOOLBAR" => part > 0,
        "SCROLLBAR" => part is 8 or 9,
        "STATUS" => part == 3,
        "TAB" => part is >= 1 and <= 8,
        "TRACKBAR" => part is >= 3 and <= 10,
        "TREEVIEW" or "LISTVIEW" => part == 1,
        "EXPLORER::TREEVIEW" => true,
        _ => false,
    };

    /// <summary>Draws a part that has a look of its own. False: the part is a filled rectangle with a border.</summary>
    private static bool TryDrawPart(Graphics graphics, string className, int part, int stateNumber, Rectangle bounds)
    {
        PartState state = GetPartState(className, part, stateNumber);
        bool drawn = true;
        switch (className.ToUpperInvariant(), part)
        {
            case ("BUTTON", 1):
                DrawFace(graphics, bounds, state);
                break;
            case ("BUTTON", 2):
                DrawRadioButton(graphics, bounds, state, isChecked: stateNumber > 4);
                break;
            case ("BUTTON", 3):
                DrawCheckBox(graphics, bounds, state, isChecked: stateNumber is > 4 and <= 8, isMixed: stateNumber is > 8 and <= 12);
                break;
            case ("BUTTON", 4):
                DrawFrame(graphics, bounds, Colors.LightLine);
                break;
            case ("SPIN" or "PAGE", >= 1 and <= 4):
                DrawFace(graphics, bounds, state);
                DrawArrow(graphics, bounds, part switch
                {
                    1 => Direction.Up,
                    2 => Direction.Down,
                    3 => Direction.Right,
                    _ => Direction.Left,
                }, GlyphOf(state));
                break;
            case ("COMBOBOX", 1 or 6 or 7):
                // The buttons at the edge of the box show themselves only under the mouse.
                if (part == 1 || state is PartState.Hot or PartState.Pressed)
                {
                    DrawFace(graphics, bounds, state);
                }

                DrawArrow(graphics, bounds, Direction.Down, GlyphOf(state));
                break;
            case ("COMBOBOX", 4) or ("EDIT", 1):
                // Read only is the sixth state of a text box; it is gray like a disabled one.
                Fill(graphics, bounds, state == PartState.Disabled || stateNumber == 6 ? Colors.Control : Colors.Box);
                DrawFrame(graphics, bounds, state == PartState.Pressed ? Colors.Accent : LineOf(state));
                break;
            case ("TAB", >= 1 and <= 8):
                DrawTab(graphics, bounds, state);
                break;
            case ("TAB", 9):
                Fill(graphics, bounds, Colors.Page);
                DrawFrame(graphics, bounds, Colors.LightLine);
                break;
            case ("TAB", 10):
                Fill(graphics, bounds, Colors.Page);
                break;
            case ("PROGRESS", 1 or 2):
                Fill(graphics, bounds, Colors.ProgressTrack);
                DrawFrame(graphics, bounds, Colors.LightLine);
                break;
            case ("PROGRESS", 3 or 4):
                Fill(graphics, bounds, Color.FromArgb(6, 176, 37));
                break;
            case ("TRACKBAR", >= 3 and <= 8):
                DrawThumb(graphics, bounds, part, state);
                break;
            case ("TRACKBAR", 9 or 10):
                Fill(graphics, bounds, Colors.LightLine);
                break;
            case ("TREEVIEW", 2):
                DrawExpander(graphics, bounds, isOpen: stateNumber == 2);
                break;
            case ("EXPLORER::TREEVIEW", 2 or 4):
                DrawArrow(graphics, bounds, stateNumber == 2 ? Direction.Down : Direction.Right, part == 4 ? Colors.Accent : Colors.Line);
                break;
            case ("TREEVIEW" or "LISTVIEW", 1):
                DrawItem(graphics, bounds, stateNumber);
                break;
            case ("HEADER", 4):
                DrawArrow(graphics, bounds, stateNumber == 2 ? Direction.Down : Direction.Up, Colors.Line);
                break;
            case ("STATUS", 0 or 1 or 2):
                Fill(graphics, bounds, Colors.Control);
                Fill(graphics, new Rectangle(bounds.X, bounds.Y, bounds.Width, 1), Colors.StatusLine);
                break;
            case ("STATUS", 3):
                DrawSizeGrip(graphics, bounds, atLeft: false);
                break;
            case ("SCROLLBAR", 10):
                Fill(graphics, bounds, Colors.Control);
                DrawSizeGrip(graphics, bounds, atLeft: stateNumber == 2);
                break;
            case ("REBAR", 1 or 2):
                DrawGripper(graphics, bounds, vertical: part == 1);
                break;
            case ("REBAR" or "TOOLBAR", 0):
                Fill(graphics, bounds, Colors.Control);
                break;
            case ("REBAR", 3):
                break;
            case ("REBAR", 4 or 5):
                DrawToolButton(graphics, bounds, stateNumber);
                DrawArrow(graphics, bounds, part == 4 ? Direction.Right : Direction.Down, GlyphOf(state));
                break;
            case ("TOOLBAR", >= 1 and <= 4):
                DrawToolButton(graphics, bounds, stateNumber);
                if (part == 4)
                {
                    DrawArrow(graphics, bounds, Direction.Down, GlyphOf(state));
                }

                break;
            case ("TOOLBAR", 5): // between buttons side by side
                Fill(graphics, new Rectangle(bounds.X + (bounds.Width / 2), bounds.Y, Math.Min(1, bounds.Width), bounds.Height), Colors.LightLine);
                break;
            case ("TOOLBAR", 6): // between buttons one below the other
                Fill(graphics, new Rectangle(bounds.X, bounds.Y + (bounds.Height / 2), bounds.Width, Math.Min(1, bounds.Height)), Colors.LightLine);
                break;
            default:
                drawn = false;
                break;
        }

        return drawn;
    }

    private static void Fill(Graphics graphics, Rectangle bounds, Color color)
    {
        using var brush = new SolidBrush(color);
        graphics.FillRectangle(brush, bounds);
    }

    private static void DrawFrame(Graphics graphics, Rectangle bounds, Color color)
    {
        using var pen = new Pen(color);
        graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
    }

    private static void DrawFace(Graphics graphics, Rectangle bounds, PartState state)
    {
        Fill(graphics, bounds, FaceOf(state));
        DrawFrame(graphics, bounds, LineOf(state));
    }

    private static void DrawCheckBox(Graphics graphics, Rectangle bounds, PartState state, bool isChecked, bool isMixed)
    {
        Fill(graphics, bounds, state == PartState.Normal ? Colors.Box : FaceOf(state));
        DrawFrame(graphics, bounds, LineOf(state));
        Color color = state == PartState.Normal ? Colors.Glyph : state == PartState.Disabled ? Colors.DisabledGlyph : LineOf(state);
        if (isMixed)
        {
            int inset = Math.Max(2, (int)MathF.Round(Math.Min(bounds.Width, bounds.Height) * 0.23f));
            Rectangle inner = Rectangle.Inflate(bounds, -inset, -inset);
            if (inner.Width > 0 && inner.Height > 0)
            {
                Fill(graphics, inner, color);
            }
        }
        else if (isChecked)
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float width = bounds.Width, height = bounds.Height;
            using var pen = new Pen(color, Math.Max(1.2f, Math.Min(width, height) * 0.125f));
            graphics.DrawLines(pen,
            [
                new PointF(bounds.X + (width * 0.22f), bounds.Y + (height * 0.51f)),
                new PointF(bounds.X + (width * 0.42f), bounds.Y + (height * 0.71f)),
                new PointF(bounds.X + (width * 0.79f), bounds.Y + (height * 0.30f)),
            ]);
        }
    }

    private static void DrawRadioButton(Graphics graphics, Rectangle bounds, PartState state, bool isChecked)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float size = Math.Min(bounds.Width, bounds.Height);
        float line = Math.Max(1f, size / 13f);
        float x = bounds.X + ((bounds.Width - size) / 2f), y = bounds.Y + ((bounds.Height - size) / 2f);
        // An ellipse in the color of the line and a smaller one on it: a drawn thin circle has gaps in its coverage.
        using (var brush = new SolidBrush(LineOf(state)))
        {
            graphics.FillEllipse(brush, x, y, size, size);
        }

        using (var brush = new SolidBrush(state == PartState.Normal ? Colors.Box : FaceOf(state)))
        {
            graphics.FillEllipse(brush, x + line, y + line, size - (2 * line), size - (2 * line));
        }

        if (isChecked)
        {
            float inset = size * 0.27f;
            using var brush = new SolidBrush(state == PartState.Normal ? Colors.Glyph : state == PartState.Disabled ? Colors.DisabledGlyph : LineOf(state));
            graphics.FillEllipse(brush, x + inset, y + inset, size - (2 * inset), size - (2 * inset));
        }
    }

    // A tab at the top of its page, open towards it. Pressed is the number of the selected state.
    private static void DrawTab(Graphics graphics, Rectangle bounds, PartState state)
    {
        Fill(graphics, bounds, state switch
        {
            PartState.Hot => FaceOf(PartState.Hot),
            PartState.Pressed or PartState.Focused => Colors.Page,
            _ => Colors.Tab,
        });
        using var brush = new SolidBrush(Colors.LightLine);
        graphics.FillRectangle(brush, bounds.X, bounds.Y, bounds.Width, 1);
        graphics.FillRectangle(brush, bounds.X, bounds.Y, 1, bounds.Height);
        graphics.FillRectangle(brush, bounds.Right - 1, bounds.Y, 1, bounds.Height);
    }

    private static void DrawThumb(Graphics graphics, Rectangle bounds, int part, PartState state)
    {
        if (part is 3 or 6)
        {
            DrawFace(graphics, bounds, state);
            return;
        }

        float left = bounds.X + 0.5f, top = bounds.Y + 0.5f, right = bounds.Right - 0.5f, bottom = bounds.Bottom - 0.5f;
        float point = part is 4 or 5 ? (right - left) / 2f : (bottom - top) / 2f;
        float middleX = (left + right) / 2f, middleY = (top + bottom) / 2f;
        PointF[] shape = part switch
        {
            4 => [new(left, top), new(right, top), new(right, bottom - point), new(middleX, bottom), new(left, bottom - point)],
            5 => [new(left, bottom), new(right, bottom), new(right, top + point), new(middleX, top), new(left, top + point)],
            7 => [new(right, top), new(right, bottom), new(left + point, bottom), new(left, middleY), new(left + point, top)],
            _ => [new(left, top), new(left, bottom), new(right - point, bottom), new(right, middleY), new(right - point, top)],
        };
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(FaceOf(state));
        using var pen = new Pen(LineOf(state));
        graphics.FillPolygon(brush, shape);
        graphics.DrawPolygon(pen, shape);
    }

    // Selected, selected without the focus, and hot. An ordinary item has no background.
    private static void DrawItem(Graphics graphics, Rectangle bounds, int state)
    {
        Color? fill = state switch
        {
            2 => Colors.HotItem,
            3 or 6 => Colors.SelectedItem,
            5 => Colors.UnfocusedItem,
            _ => null,
        };
        if (fill is { } color)
        {
            Fill(graphics, bounds, color);
        }

        if (state == 6)
        {
            DrawFrame(graphics, bounds, Colors.ItemLine);
        }
    }

    // A tool button at rest shows only the bar behind it.
    private static void DrawToolButton(Graphics graphics, Rectangle bounds, int state)
    {
        if (state is 2 or 3 or 5 or 6)
        {
            Fill(graphics, bounds, FaceOf(state is 3 or 6 ? PartState.Pressed : PartState.Hot));
            DrawFrame(graphics, bounds, Colors.Accent);
        }
    }

    private static void DrawExpander(Graphics graphics, Rectangle bounds, bool isOpen)
    {
        Fill(graphics, bounds, Colors.Box);
        DrawFrame(graphics, bounds, Colors.Line);
        int length = Math.Min(bounds.Width, bounds.Height) - 4;
        if (length < 1)
        {
            return;
        }

        int width = Math.Max(1, length / 8);
        Fill(graphics, new Rectangle(bounds.X + ((bounds.Width - length) / 2), bounds.Y + ((bounds.Height - width) / 2), length, width), Colors.Glyph);
        if (!isOpen)
        {
            Fill(graphics, new Rectangle(bounds.X + ((bounds.Width - width) / 2), bounds.Y + ((bounds.Height - length) / 2), width, length), Colors.Glyph);
        }
    }

    // A row of dots in the middle of the narrow side.
    private static void DrawGripper(Graphics graphics, Rectangle bounds, bool vertical)
    {
        int dot = Math.Max(1, Math.Min(bounds.Width, bounds.Height) / 3);
        int length = vertical ? bounds.Height : bounds.Width;
        for (int along = dot; along + dot <= length - dot; along += 2 * dot)
        {
            Fill(graphics, vertical
                ? new Rectangle(bounds.X + ((bounds.Width - dot) / 2), bounds.Y + along, dot, dot)
                : new Rectangle(bounds.X + along, bounds.Y + ((bounds.Height - dot) / 2), dot, dot), Colors.DisabledGlyph);
        }
    }

    // Three, two and one dots towards the lower corner.
    private static void DrawSizeGrip(Graphics graphics, Rectangle bounds, bool atLeft)
    {
        int dot = Math.Max(1, Math.Min(bounds.Width, bounds.Height) / 8);
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3 - row; column++)
            {
                int across = (2 * column * dot) + (2 * dot);
                Fill(graphics, new Rectangle(
                    atLeft ? bounds.X + across - dot : bounds.Right - across,
                    bounds.Bottom - (2 * row * dot) - (2 * dot),
                    dot,
                    dot), Colors.DisabledGlyph);
            }
        }
    }

    // Rows of whole pixels, each two shorter than the one before: sharp without anti-aliasing at every size.
    private static void DrawArrow(Graphics graphics, Rectangle bounds, Direction direction, Color color)
    {
        bool vertical = direction is Direction.Up or Direction.Down;
        int smaller = Math.Min(bounds.Width, bounds.Height);
        int height = Math.Clamp((int)MathF.Round(smaller * 0.25f, MidpointRounding.AwayFromZero), 1, Math.Max(1, smaller / 2));
        int centerX = bounds.X + (bounds.Width / 2), centerY = bounds.Y + (bounds.Height / 2);
        int start = (vertical ? centerY : centerX) - (height / 2);
        using var brush = new SolidBrush(color);
        for (int row = 0; row < height; row++)
        {
            int half = direction is Direction.Up or Direction.Left ? row : height - 1 - row;
            graphics.FillRectangle(brush, vertical
                ? new Rectangle(centerX - half, start + row, (2 * half) + 1, 1)
                : new Rectangle(start + row, centerY - half, 1, (2 * half) + 1));
        }
    }
}
