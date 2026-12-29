// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using Silk.NET.Input;
using Silk.NET.Windowing;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>The keys held beside another key.</summary>
[Flags]
internal enum DesktopModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
    Super = 8,
}

/// <summary>
/// Which key was pressed and what is held with it. Windows Presentation Foundation and Windows Forms share it; each of them
/// only gives the result its own names. The text of the keys comes from <see cref="DesktopCharacterSequence"/>.
/// </summary>
internal static class DesktopKeyboard
{
    /// <summary>The key as the layout of the user names it. An AltGr key has no name here.</summary>
    /// <remarks>AltGr only chooses the characters of other keys. As an Alt key it would open the menu when it is let go.</remarks>
    internal static Key Translate(IKeyboard keyboard, Key place, int scanCode, IView? window) =>
        place == Key.AltRight && X11AltGr.IsRightAlt(window, scanCode)
            ? Key.Unknown
            : DesktopKeyboardLayout.Translate(keyboard, place, scanCode);

    /// <summary>What is held on any keyboard. AltGr is not Alt: it would turn the characters typed with it into shortcuts.</summary>
    internal static DesktopModifiers ReadModifiers(IInputContext? input, IView? window)
    {
        DesktopModifiers modifiers = DesktopModifiers.None;
        if (input is null)
        {
            return modifiers;
        }

        for (int i = 0; i < input.Keyboards.Count; i++)
        {
            IKeyboard keyboard = input.Keyboards[i];
            if (IsHeld(keyboard, Key.ShiftLeft) || IsHeld(keyboard, Key.ShiftRight))
            {
                modifiers |= DesktopModifiers.Shift;
            }

            if (IsHeld(keyboard, Key.ControlLeft) || IsHeld(keyboard, Key.ControlRight))
            {
                modifiers |= DesktopModifiers.Control;
            }

            if (IsHeld(keyboard, Key.AltLeft) || (IsHeld(keyboard, Key.AltRight) && !X11AltGr.IsRightAlt(window)))
            {
                modifiers |= DesktopModifiers.Alt;
            }

            if (IsHeld(keyboard, Key.SuperLeft) || IsHeld(keyboard, Key.SuperRight))
            {
                modifiers |= DesktopModifiers.Super;
            }
        }

        return modifiers;
    }

    /// <summary>
    /// The character that Alt with a letter or digit reports beside its key, for a window that reports none while Alt is held:
    /// access keys such as Alt+F are found by it. GLFW reports it itself, see <see cref="DesktopCharacterSequence"/>.
    /// </summary>
    internal static char? GetAccessKey(Key key, DesktopModifiers modifiers) =>
        (modifiers & ~DesktopModifiers.Shift) != DesktopModifiers.Alt ? null : key switch
        {
            >= Key.A and <= Key.Z => (char)('a' + (key - Key.A)),
            >= Key.Number0 and <= Key.Number9 => (char)('0' + (key - Key.Number0)),
            _ => null,
        };

    private static bool IsHeld(IKeyboard keyboard, Key key)
    {
        try
        {
            return keyboard.IsKeyPressed(key);
        }
        catch (InvalidOperationException)
        {
            // The window of the keyboard is closing.
            return false;
        }
    }
}
