// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using Silk.NET.GLFW;
using Silk.NET.Input;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>
/// Names a key after the keyboard layout. GLFW names it after its place on a US keyboard, so on a German one Ctrl+Z
/// would arrive as Ctrl+Y. Windows Presentation Foundation and Windows Forms share it.
/// </summary>
internal static class DesktopKeyboardLayout
{
    /// <summary>The key GLFW reported, as the current layout names it. Keys of other keyboards stay as they are.</summary>
    internal static Key Translate(IKeyboard keyboard, Key place, int scanCode)
    {
        if (!FollowsLayout(place) ||
            !(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) ||
            !IsGlfw(keyboard))
        {
            return place;
        }

        return Translate(place, GlfwProvider.GLFW.Value.GetKeyName((int)place, scanCode));
    }

    /// <summary>
    /// Letters and punctuation follow the layout, as virtual keys do on Windows. Digits, the keypad and layouts without
    /// Latin letters go by the place of the key.
    /// </summary>
    /// <param name="place">The key by its place on a US keyboard.</param>
    /// <param name="name">What the key types without modifiers; null or empty for nothing.</param>
    internal static Key Translate(Key place, string? name)
    {
        if (!FollowsLayout(place) || name is not { Length: 1 })
            return place;

        char character = char.ToLowerInvariant(name[0]);
        if (character is >= 'a' and <= 'z')
            return Key.A + (character - 'a');
        if (character is >= '0' and <= '9')
            return Key.Number0 + (character - '0');
        // Windows names the keys of the digit row after the digits, also where they type something else first.
        if (place is >= Key.Number0 and <= Key.Number9)
            return place;

        return character switch
        {
            ',' => Key.Comma,
            '.' => Key.Period,
            '/' => Key.Slash,
            ';' => Key.Semicolon,
            '\'' => Key.Apostrophe,
            '[' => Key.LeftBracket,
            ']' => Key.RightBracket,
            '-' => Key.Minus,
            '=' => Key.Equal,
            '`' => Key.GraveAccent,
            '\\' when place != Key.World1 => Key.BackSlash,
            _ => place,
        };
    }

    // The keys that type text, without the space bar and the keypad.
    private static bool FollowsLayout(Key place) =>
        place is (> Key.Space and <= Key.GraveAccent) or Key.World1 or Key.World2;

    // The own Wayland windows have a keyboard that knows the layout, and may run without GLFW.
    private static bool IsGlfw(IKeyboard keyboard) =>
        keyboard.GetType().Assembly == typeof(Silk.NET.Input.Glfw.GlfwInput).Assembly;
}
