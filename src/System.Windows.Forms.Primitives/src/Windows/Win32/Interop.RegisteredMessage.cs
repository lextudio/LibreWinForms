// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Windows.Win32;

internal static class RegisteredMessage
{
    private static uint s_wmMouseEnterMessage;
    private static uint s_wmUnSubclass;

    public static MessageId WM_MOUSEENTER
    {
        get
        {
            if (s_wmMouseEnterMessage == 0)
            {
                s_wmMouseEnterMessage = Register("WinFormsMouseEnter", 0xFFF0);
            }

            return s_wmMouseEnterMessage;
        }
    }

    public static MessageId WM_UIUNSUBCLASS
    {
        get
        {
            if (s_wmUnSubclass == 0)
            {
                s_wmUnSubclass = Register("WinFormsUnSubclass", 0xFFF1);
            }

            return s_wmUnSubclass;
        }
    }

    // Without USER32 a message only has to differ from the others of this process.
    private static uint Register(string name, uint portable)
#if LIBREWINFORMS_PORTABLE
        => OperatingSystem.IsWindows() ? PInvoke.RegisterWindowMessage(name) : portable;
#else
        => PInvoke.RegisterWindowMessage(name);
#endif
}
