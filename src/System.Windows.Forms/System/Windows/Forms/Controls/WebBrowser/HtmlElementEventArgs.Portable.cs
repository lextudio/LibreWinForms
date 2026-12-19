// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Text.Json;

namespace System.Windows.Forms;

/// <summary>
///  What a script event of a page tells, outside Windows. The handler runs after the page has gone on, so it cannot
///  change what the page does with the event.
/// </summary>
public sealed class HtmlElementEventArgs : EventArgs
{
    private readonly WebBrowser _browser;
    private readonly int _generation;
    private readonly int _from;
    private readonly int _to;
    private bool _bubbleEvent = true;
    private bool _returnValue = true;

    internal HtmlElementEventArgs(WebBrowser browser, int generation, JsonElement message)
    {
        _browser = browser;
        _generation = generation;
        EventType = message.GetProperty("type").GetString() ?? string.Empty;
        AltKeyPressed = message.GetProperty("alt").GetBoolean();
        CtrlKeyPressed = message.GetProperty("ctrl").GetBoolean();
        ShiftKeyPressed = message.GetProperty("shift").GetBoolean();
        KeyPressedCode = message.GetProperty("key").GetInt32();
        int buttons = message.GetProperty("buttons").GetInt32();
        MouseButtonsPressed = ((buttons & 1) != 0 ? MouseButtons.Left : MouseButtons.None)
            | ((buttons & 2) != 0 ? MouseButtons.Right : MouseButtons.None)
            | ((buttons & 4) != 0 ? MouseButtons.Middle : MouseButtons.None);
        ClientMousePosition = new Point(message.GetProperty("cx").GetInt32(), message.GetProperty("cy").GetInt32());
        OffsetMousePosition = new Point(message.GetProperty("ox").GetInt32(), message.GetProperty("oy").GetInt32());
        MousePosition = new Point(message.GetProperty("sx").GetInt32(), message.GetProperty("sy").GetInt32());
        _from = message.GetProperty("from").GetInt32();
        _to = message.GetProperty("to").GetInt32();
    }

    public MouseButtons MouseButtonsPressed { get; }

    public Point ClientMousePosition { get; }

    public Point OffsetMousePosition { get; }

    public Point MousePosition { get; }

    public bool BubbleEvent
    {
        get => _bubbleEvent;
        [Obsolete(WebBrowser.NoEffect)]
        set => _bubbleEvent = value;
    }

    public int KeyPressedCode { get; }

    public bool AltKeyPressed { get; }

    public bool CtrlKeyPressed { get; }

    public bool ShiftKeyPressed { get; }

    public string EventType { get; }

    public bool ReturnValue
    {
        get => _returnValue;
        [Obsolete(WebBrowser.NoEffect)]
        set => _returnValue = value;
    }

    public HtmlElement? FromElement => _from > 0 ? new HtmlElement(_browser, _generation, _from) : null;

    public HtmlElement? ToElement => _to > 0 ? new HtmlElement(_browser, _generation, _to) : null;
}
#endif
