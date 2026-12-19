// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

/// <summary>
///  The window of a page, outside Windows: the one the control shows. Frames and other windows cannot be reached.
/// </summary>
public sealed class HtmlWindow
{
    private const int Self = -2; // the number of the window for event listeners

    private readonly WebBrowser _browser;
    private readonly int _generation;
    private readonly object _placeholder = new();

    internal HtmlWindow(WebBrowser browser, int generation)
    {
        _browser = browser;
        _generation = generation;
    }

    public HtmlDocument? Document => _browser.Document is { } document && document.IsOf(_browser, _generation) ? document : null;

    [Obsolete(WebBrowser.NoObject)]
    public object DomWindow => _placeholder;

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindowCollection? Frames => new();

    public HtmlHistory? History => new(_browser, _generation);

    [Obsolete(WebBrowser.NoEffect)]
    public bool IsClosed => false;

    public string Name
    {
        get => _browser.ScriptText(_generation, "window.name");
        set => _browser.Run(_generation, $"window.name = {WebScript.Quote(value)};");
    }

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? Opener => null;

    /// <summary>The window itself: it is the top one.</summary>
    public HtmlWindow? Parent => this;

    /// <summary>The place of the window that holds the page on the screen, as the page sees it.</summary>
    public Point Position => new(_browser.ScriptNumber(_generation, "window.screenX"), _browser.ScriptNumber(_generation, "window.screenY"));

    /// <summary>The size of the page's view. It follows the control and cannot be set.</summary>
    public Size Size
    {
        get => new(_browser.ScriptNumber(_generation, "window.innerWidth"), _browser.ScriptNumber(_generation, "window.innerHeight"));
        [Obsolete(WebBrowser.NoEffect)]
        set
        {
        }
    }

    public string StatusBarText
    {
        get => _browser.ScriptText(_generation, "window.status");
        set => _browser.Run(_generation, $"window.status = {WebScript.Quote(value)};");
    }

    public Uri? Url => Uri.TryCreate(_browser.ScriptText(_generation, "location.href"), UriKind.Absolute, out Uri? url) ? url : null;

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlElement? WindowFrameElement => null;

    public void Alert(string message) => _browser.ShowAlert(message);

    public void AttachEventHandler(string eventName, EventHandler eventHandler) =>
        _browser.AddScriptHandler(_generation, Self, HtmlElement.EventType(eventName), eventHandler);

    [Obsolete(WebBrowser.NoEffect)]
    public void Close()
    {
    }

    public bool Confirm(string message) => _browser.ShowConfirm(message);

    public void DetachEventHandler(string eventName, EventHandler eventHandler) =>
        _browser.RemoveScriptHandler(_generation, Self, HtmlElement.EventType(eventName), eventHandler);

    public void Focus() => _browser.Run(_generation, "window.focus();");

    [Obsolete(WebBrowser.NoEffect)]
    public void MoveTo(int x, int y)
    {
    }

    [Obsolete(WebBrowser.NoEffect)]
    public void MoveTo(Point point)
    {
    }

    public void Navigate(Uri url) => Navigate(url.ToString());

    /// <summary>Navigates the window to an address, which may be relative to the page.</summary>
    public void Navigate(string urlString) => _browser.Run(_generation, $"location.href = {WebScript.Quote(urlString)};");

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? Open(string urlString, string target, string windowOptions, bool replaceEntry) => null;

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? Open(Uri url, string target, string windowOptions, bool replaceEntry) => null;

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? OpenNew(string urlString, string windowOptions) => null;

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? OpenNew(Uri url, string windowOptions) => null;

    public string? Prompt(string message, string defaultInputValue) => _browser.ShowPrompt(message, defaultInputValue);

    public void RemoveFocus() => _browser.Run(_generation, "window.blur();");

    [Obsolete(WebBrowser.NoEffect)]
    public void ResizeTo(int width, int height)
    {
    }

    [Obsolete(WebBrowser.NoEffect)]
    public void ResizeTo(Size size)
    {
    }

    public void ScrollTo(int x, int y) => _browser.Run(_generation, WebScript.Js($"window.scrollTo({x}, {y});"));

    public void ScrollTo(Point point) => ScrollTo(point.X, point.Y);

    public event HtmlElementErrorEventHandler? Error
    {
        add => _browser.AddScriptHandler(_generation, Self, "error", value);
        remove => _browser.RemoveScriptHandler(_generation, Self, "error", value);
    }

    public event HtmlElementEventHandler? GotFocus
    {
        add => Add("focus", value);
        remove => Remove("focus", value);
    }

    public event HtmlElementEventHandler? Load
    {
        add => Add("load", value);
        remove => Remove("load", value);
    }

    public event HtmlElementEventHandler? LostFocus
    {
        add => Add("blur", value);
        remove => Remove("blur", value);
    }

    public event HtmlElementEventHandler? Resize
    {
        add => Add("resize", value);
        remove => Remove("resize", value);
    }

    public event HtmlElementEventHandler? Scroll
    {
        add => Add("scroll", value);
        remove => Remove("scroll", value);
    }

    public event HtmlElementEventHandler? Unload
    {
        add => Add("unload", value);
        remove => Remove("unload", value);
    }

    public static bool operator ==(HtmlWindow? left, HtmlWindow? right) =>
        left is null ? right is null : right is not null && ReferenceEquals(left._browser, right._browser) && left._generation == right._generation;

    public static bool operator !=(HtmlWindow? left, HtmlWindow? right) => !(left == right);

    public override int GetHashCode() => HashCode.Combine(_browser, _generation);

    public override bool Equals(object? obj) => this == (obj as HtmlWindow);

    private void Add(string type, HtmlElementEventHandler? handler) => _browser.AddScriptHandler(_generation, Self, type, handler);

    private void Remove(string type, HtmlElementEventHandler? handler) => _browser.RemoveScriptHandler(_generation, Self, type, handler);
}
#endif
