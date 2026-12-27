using System.Numerics;

namespace System.Drawing;

/// <summary>
/// The values of the system colors outside Windows. .NET has fixed ones there, those of the default theme of Windows XP
/// (Control is beige), which nothing can replace: Color.R and Color.ToArgb() keep giving them. What draws a color, or
/// calculates another one from it, asks here and gets the default colors of today's Windows, which LibreWPF has as well.
/// </summary>
internal static class PortableSystemColor
{
    internal static Vector4 ToVector(Color color)
    {
        color = Resolve(color);
        return new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
    }

    internal static Color Resolve(Color color)
    {
        if (!color.IsSystemColor || OperatingSystem.IsWindows())
            return color;
#pragma warning disable SYSLIB5002 // The colors of the dark mode are today's already.
        if (SystemColors.UseAlternativeColorSet)
            return color;
#pragma warning restore SYSLIB5002
        uint value = color.ToKnownColor() switch
        {
            KnownColor.ActiveBorder => 0xFFB4B4B4,
            KnownColor.ActiveCaption => 0xFF99B4D1,
            KnownColor.ActiveCaptionText => 0xFF000000,
            KnownColor.AppWorkspace => 0xFFABABAB,
            KnownColor.Control or KnownColor.Menu => 0xFFF0F0F0,
            KnownColor.ControlDark => 0xFFA0A0A0,
            KnownColor.ControlDarkDark => 0xFF696969,
            KnownColor.ControlLight => 0xFFE3E3E3,
            KnownColor.Desktop => 0xFF000000,
            KnownColor.GrayText => 0xFF6D6D6D,
            KnownColor.Highlight => 0xFF0078D7,
            KnownColor.HotTrack => 0xFF0066CC,
            KnownColor.InactiveBorder => 0xFFF4F7FC,
            KnownColor.InactiveCaption => 0xFFBFCDDB,
            KnownColor.InactiveCaptionText => 0xFF000000,
            KnownColor.ScrollBar => 0xFFC8C8C8,
            KnownColor.WindowFrame => 0xFF646464,
            _ => 0,
        };
        // The others have the same value in both.
        return value == 0 ? color : Color.FromArgb(unchecked((int)value));
    }
}
