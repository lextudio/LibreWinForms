// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
namespace System.Windows.Forms;

public abstract partial class ScrollBar
{
    private protected override bool PortableWantsArrows => true;

    internal override bool ProcessPortableDefaultKeyMessage(ref Message message)
    {
        // The native scroll bar takes the arrows of both directions, whatever its own direction is.
        ScrollEventType? type = (Keys)(int)message.WParamInternal switch
        {
            Keys.Left or Keys.Up => ScrollEventType.SmallDecrement,
            Keys.Right or Keys.Down => ScrollEventType.SmallIncrement,
            Keys.PageUp => ScrollEventType.LargeDecrement,
            Keys.PageDown => ScrollEventType.LargeIncrement,
            Keys.Home => ScrollEventType.First,
            Keys.End => ScrollEventType.Last,
            _ => null
        };

        if (type is not { } scroll || !Enabled)
            return base.ProcessPortableDefaultKeyMessage(ref message);

        switch (message.MsgInternal)
        {
            case PInvokeCore.WM_KEYDOWN:
                DoScroll(scroll);
                return true;
            case PInvokeCore.WM_KEYUP:
                DoScroll(ScrollEventType.EndScroll);
                return true;
            default:
                return base.ProcessPortableDefaultKeyMessage(ref message);
        }
    }
}
#endif
