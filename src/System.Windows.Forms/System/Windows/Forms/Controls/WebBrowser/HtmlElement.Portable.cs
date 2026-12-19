// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

/// <summary>
///  An element of a page, outside Windows. Every member runs a script in the page and waits for it; when the element
///  or its document is gone, or no script can run, it gives an empty value and changes nothing.
/// </summary>
public sealed class HtmlElement
{
    private readonly WebBrowser _browser;
    private readonly int _generation;
    private readonly int _id;
    private readonly object _placeholder = new();

    internal HtmlElement(WebBrowser browser, int generation, int id)
    {
        _browser = browser;
        _generation = generation;
        _id = id;
    }

    /// <summary>The element, as a script names it.</summary>
    internal string Me => WebScript.Js($"__lwf.el({_id})");

    internal bool IsOf(WebBrowser browser, int generation) => ReferenceEquals(_browser, browser) && _generation == generation;

    public HtmlElementCollection All => _browser.Elements(_generation, $"{Me}.querySelectorAll('*')");

    public HtmlElementCollection Children => _browser.Elements(_generation, $"{Me}.children");

    public bool CanHaveChildren => _browser.ScriptFlag(
        _generation,
        $"!['AREA','BASE','BR','COL','EMBED','HR','IMG','INPUT','LINK','META','PARAM','SOURCE','TRACK','WBR'].includes({Me}.tagName)");

    public Rectangle ClientRectangle => Rectangle("client");

    public HtmlDocument? Document => _browser.Document is { } document && document.IsOf(_browser, _generation) ? document : null;

    public bool Enabled
    {
        get => !_browser.ScriptFlag(_generation, $"{Me}.disabled === true");
        set => _browser.Run(_generation, $"{Me}.disabled = {(value ? "false" : "true")};");
    }

    public HtmlElement? FirstChild => _browser.Element(_generation, $"{Me}.firstElementChild");

    public string Id
    {
        get => Text("id");
        set => Set("id", value);
    }

    public string InnerHtml
    {
        get => Text("innerHTML");
        set => Set("innerHTML", value);
    }

    public string InnerText
    {
        get => Text("innerText");
        set => Set("innerText", value);
    }

    public string Name
    {
        get => GetAttribute("name");
        set => SetAttribute("name", value);
    }

    public HtmlElement? NextSibling => _browser.Element(_generation, $"{Me}.nextElementSibling");

    public Rectangle OffsetRectangle => Rectangle("offset");

    public HtmlElement? OffsetParent => _browser.Element(_generation, $"{Me}.offsetParent");

    public string OuterHtml
    {
        get => Text("outerHTML");
        set => Set("outerHTML", value);
    }

    public string OuterText
    {
        get => Text("outerText");
        set => Set("outerText", value);
    }

    public HtmlElement? Parent => _browser.Element(_generation, $"{Me}.parentElement");

    public Rectangle ScrollRectangle => Rectangle("scroll");

    public int ScrollLeft
    {
        get => _browser.ScriptNumber(_generation, $"{Me}.scrollLeft");
        set => _browser.Run(_generation, WebScript.Js($"{Me}.scrollLeft = {value};"));
    }

    public int ScrollTop
    {
        get => _browser.ScriptNumber(_generation, $"{Me}.scrollTop");
        set => _browser.Run(_generation, WebScript.Js($"{Me}.scrollTop = {value};"));
    }

    public string Style
    {
        get => _browser.ScriptText(_generation, $"{Me}.style.cssText");
        set => _browser.Run(_generation, $"{Me}.style.cssText = {WebScript.Quote(value)};");
    }

    public string TagName => Text("tagName");

    public short TabIndex
    {
        get => (short)Math.Clamp(_browser.ScriptNumber(_generation, $"{Me}.tabIndex"), short.MinValue, short.MaxValue);
        set => _browser.Run(_generation, WebScript.Js($"{Me}.tabIndex = {value};"));
    }

    [Obsolete(WebBrowser.NoObject)]
    public object DomElement => _placeholder;

    public HtmlElement? AppendChild(HtmlElement newElement) => InsertAdjacentElement(HtmlElementInsertionOrientation.BeforeEnd, newElement);

    public void AttachEventHandler(string eventName, EventHandler eventHandler) =>
        _browser.AddScriptHandler(_generation, _id, EventType(eventName), eventHandler);

    public void DetachEventHandler(string eventName, EventHandler eventHandler) =>
        _browser.RemoveScriptHandler(_generation, _id, EventType(eventName), eventHandler);

    public void Focus() => _browser.Run(_generation, $"{Me}.focus();");

    /// <summary>The attribute or, as a script reads it, the property of that name; an empty text when there is none.</summary>
    public string GetAttribute(string attributeName) => _browser.ScriptText(
        _generation,
        $"(e => {{ const n = {WebScript.Quote(attributeName)}; const v = e.getAttribute(n); return v !== null ? v : e[n] === undefined || e[n] === null || typeof e[n] === 'object' || typeof e[n] === 'function' ? '' : String(e[n]); }})({Me})");

    public HtmlElementCollection GetElementsByTagName(string tagName) =>
        _browser.Elements(_generation, $"{Me}.getElementsByTagName({WebScript.Quote(tagName)})");

    public HtmlElement? InsertAdjacentElement(HtmlElementInsertionOrientation orientation, HtmlElement newElement)
    {
        ArgumentNullException.ThrowIfNull(newElement);
        string position = orientation switch
        {
            HtmlElementInsertionOrientation.BeforeBegin => "beforebegin",
            HtmlElementInsertionOrientation.AfterBegin => "afterbegin",
            HtmlElementInsertionOrientation.BeforeEnd => "beforeend",
            _ => "afterend"
        };
        return newElement.IsOf(_browser, _generation)
            ? _browser.Element(_generation, $"{Me}.insertAdjacentElement('{position}', {newElement.Me})")
            : null;
    }

    public object? InvokeMember(string methodName) => InvokeMember(methodName, null);

    /// <summary>Calls a method of the element with strings, numbers, booleans and null; null when it cannot be called.</summary>
    public object? InvokeMember(string methodName, params object[]? parameter)
    {
        return _browser.Evaluate(_generation, WebScript.GetInvocation(methodName, parameter ?? [], Me)) is { Length: > 0 } answer
            ? WebScript.GetResult(answer)
            : null;
    }

    public void RemoveFocus() => _browser.Run(_generation, $"{Me}.blur();");

    public void RaiseEvent(string eventName) =>
        _browser.Run(_generation, $"{Me}.dispatchEvent(new Event({WebScript.Quote(EventType(eventName))}, {{ bubbles: true, cancelable: true }}));");

    public void ScrollIntoView(bool alignWithTop) => _browser.Run(_generation, $"{Me}.scrollIntoView({(alignWithTop ? "true" : "false")});");

    public void SetAttribute(string attributeName, string value) =>
        _browser.Run(_generation, $"{Me}.setAttribute({WebScript.Quote(attributeName)}, {WebScript.Quote(value)});");

    public event HtmlElementEventHandler? Click
    {
        add => Add("click", value);
        remove => Remove("click", value);
    }

    public event HtmlElementEventHandler? DoubleClick
    {
        add => Add("dblclick", value);
        remove => Remove("dblclick", value);
    }

    public event HtmlElementEventHandler? Drag
    {
        add => Add("drag", value);
        remove => Remove("drag", value);
    }

    public event HtmlElementEventHandler? DragEnd
    {
        add => Add("dragend", value);
        remove => Remove("dragend", value);
    }

    public event HtmlElementEventHandler? DragLeave
    {
        add => Add("dragleave", value);
        remove => Remove("dragleave", value);
    }

    public event HtmlElementEventHandler? DragOver
    {
        add => Add("dragover", value);
        remove => Remove("dragover", value);
    }

    public event HtmlElementEventHandler? Focusing
    {
        add => Add("focusin", value);
        remove => Remove("focusin", value);
    }

    public event HtmlElementEventHandler? GotFocus
    {
        add => Add("focus", value);
        remove => Remove("focus", value);
    }

    public event HtmlElementEventHandler? LosingFocus
    {
        add => Add("focusout", value);
        remove => Remove("focusout", value);
    }

    public event HtmlElementEventHandler? LostFocus
    {
        add => Add("blur", value);
        remove => Remove("blur", value);
    }

    public event HtmlElementEventHandler? KeyDown
    {
        add => Add("keydown", value);
        remove => Remove("keydown", value);
    }

    public event HtmlElementEventHandler? KeyPress
    {
        add => Add("keypress", value);
        remove => Remove("keypress", value);
    }

    public event HtmlElementEventHandler? KeyUp
    {
        add => Add("keyup", value);
        remove => Remove("keyup", value);
    }

    public event HtmlElementEventHandler? MouseMove
    {
        add => Add("mousemove", value);
        remove => Remove("mousemove", value);
    }

    public event HtmlElementEventHandler? MouseDown
    {
        add => Add("mousedown", value);
        remove => Remove("mousedown", value);
    }

    public event HtmlElementEventHandler? MouseOver
    {
        add => Add("mouseover", value);
        remove => Remove("mouseover", value);
    }

    public event HtmlElementEventHandler? MouseUp
    {
        add => Add("mouseup", value);
        remove => Remove("mouseup", value);
    }

    public event HtmlElementEventHandler? MouseEnter
    {
        add => Add("mouseenter", value);
        remove => Remove("mouseenter", value);
    }

    public event HtmlElementEventHandler? MouseLeave
    {
        add => Add("mouseleave", value);
        remove => Remove("mouseleave", value);
    }

    public static bool operator ==(HtmlElement? left, HtmlElement? right) =>
        left is null ? right is null : right is not null && ReferenceEquals(left._browser, right._browser) && left._generation == right._generation && left._id == right._id;

    public static bool operator !=(HtmlElement? left, HtmlElement? right) => !(left == right);

    public override int GetHashCode() => HashCode.Combine(_browser, _generation, _id);

    public override bool Equals(object? obj) => this == (obj as HtmlElement);

    /// <summary>The name of an event as a script listens to it: Internet Explorer wrote "onclick" for "click".</summary>
    internal static string EventType(string eventName)
    {
        ArgumentNullException.ThrowIfNull(eventName);
        return eventName.StartsWith("on", StringComparison.OrdinalIgnoreCase) ? eventName[2..].ToLowerInvariant() : eventName;
    }

    private void Add(string type, HtmlElementEventHandler? handler) => _browser.AddScriptHandler(_generation, _id, type, handler);

    private void Remove(string type, HtmlElementEventHandler? handler) => _browser.RemoveScriptHandler(_generation, _id, type, handler);

    private string Text(string property) => _browser.ScriptText(_generation, $"{Me}.{property}");

    private void Set(string property, string value) => _browser.Run(_generation, $"{Me}.{property} = {WebScript.Quote(value)};");

    private Rectangle Rectangle(string kind) => new(
        _browser.ScriptNumber(_generation, $"{Me}.{kind}Left"),
        _browser.ScriptNumber(_generation, $"{Me}.{kind}Top"),
        _browser.ScriptNumber(_generation, $"{Me}.{kind}Width"),
        _browser.ScriptNumber(_generation, $"{Me}.{kind}Height"));
}
#endif
