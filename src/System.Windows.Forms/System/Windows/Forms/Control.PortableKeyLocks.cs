// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Runtime.InteropServices;

namespace System.Windows.Forms;

public unsafe partial class Control
{
    /// <summary>
    ///  Reads the state of a lock key where there is no GetKeyState. A key that the platform does not lock is never locked.
    /// </summary>
    private static bool IsPortableKeyLocked(Keys key)
    {
        if (OperatingSystem.IsMacOS())
        {
            const int CombinedSessionState = 0;
            const ulong AlphaShift = 0x10000;

            // Apple keyboards have no other lock key.
            return key == Keys.CapsLock && (CGEventSourceFlagsState(CombinedSessionState) & AlphaShift) != 0;
        }

        if (OperatingSystem.IsLinux())
        {
            return IsLedOn("/sys/class/leds", key);
        }

        return false;
    }

    /// <summary>
    ///  Looks for a lit keyboard light. The kernel names them after the keyboard, such as "input3::capslock".
    /// </summary>
    internal static bool IsLedOn(string directory, Keys key)
    {
        string? name = key switch
        {
            Keys.CapsLock => "capslock",
            Keys.NumLock => "numlock",
            Keys.Scroll => "scrolllock",
            _ => null
        };

        if (name is null || !Directory.Exists(directory))
        {
            return false;
        }

        foreach (string light in Directory.EnumerateFileSystemEntries(directory, $"*::{name}"))
        {
            try
            {
                if (File.ReadAllText(Path.Join(light, "brightness")).Trim() is not ("" or "0"))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The keyboard is gone.
            }
        }

        return false;
    }

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics", ExactSpelling = true)]
    private static extern ulong CGEventSourceFlagsState(int stateID);
}
#endif
