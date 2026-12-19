// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;

namespace System.Windows.Forms;

/// <summary>
///  The document of a page, outside Windows. Every member runs a script in the page and waits for it; once another
///  document is shown, or while no script can run, it gives an empty value and changes nothing.
/// </summary>
public sealed class HtmlDocument
{
    private const int Self = -1; // the number of the document for event listeners

    private readonly WebBrowser _browser;
    private readonly int _generation;
    private readonly object _placeholder = new();
    private HtmlWindow? _window;

    internal HtmlDocument(WebBrowser browser, int generation)
    {
        _browser = browser;
        _generation = generation;
    }

    internal bool IsOf(WebBrowser browser, int generation) => ReferenceEquals(_browser, browser) && _generation == generation;

    public HtmlElement? ActiveElement => _browser.Element(_generation, "document.activeElement");

    public HtmlElement? Body => _browser.Element(_generation, "document.body");

    public string Domain
    {
        get => Text("document.domain");
        set => _browser.Run(_generation, $"document.domain = {WebScript.Quote(value)};");
    }

    public string Title
    {
        get => Text("document.title");
        set => _browser.Run(_generation, $"document.title = {WebScript.Quote(value)};");
    }

    public Uri? Url => Uri.TryCreate(Text("location.href"), UriKind.Absolute, out Uri? url) ? url : null;

    public HtmlWindow? Window => _window ??= new HtmlWindow(_browser, _generation);

    public Color BackColor
    {
        get => GetColor("bgColor");
        set => SetColor("bgColor", value);
    }

    public Color ForeColor
    {
        get => GetColor("fgColor");
        set => SetColor("fgColor", value);
    }

    public Color LinkColor
    {
        get => GetColor("linkColor");
        set => SetColor("linkColor", value);
    }

    public Color ActiveLinkColor
    {
        get => GetColor("alinkColor");
        set => SetColor("alinkColor", value);
    }

    public Color VisitedLinkColor
    {
        get => GetColor("vlinkColor");
        set => SetColor("vlinkColor", value);
    }

    public bool Focused => _browser.ScriptFlag(_generation, "document.hasFocus()");

    [Obsolete(WebBrowser.NoObject)]
    public object DomDocument => _placeholder;

    public string Cookie
    {
        get => Text("document.cookie");
        set => _browser.Run(_generation, $"document.cookie = {WebScript.Quote(value)};");
    }

    public bool RightToLeft
    {
        get => string.Equals(Text("document.dir"), "rtl", StringComparison.OrdinalIgnoreCase);
        set => _browser.Run(_generation, $"document.dir = '{(value ? "rtl" : "ltr")}';");
    }

    /// <summary>The encoding of the document. A document that is shown cannot be read again in another one.</summary>
    public string Encoding
    {
        get => Text("document.characterSet");
        [Obsolete(WebBrowser.NoEffect)]
        set
        {
        }
    }

    public string DefaultEncoding => Text("document.characterSet");

    public HtmlElementCollection All => _browser.Elements(_generation, "document.querySelectorAll('*')");

    public HtmlElementCollection Links => _browser.Elements(_generation, "document.links");

    public HtmlElementCollection Images => _browser.Elements(_generation, "document.images");

    public HtmlElementCollection Forms => _browser.Elements(_generation, "document.forms");

    public void Write(string text) => _browser.Run(_generation, $"document.write({WebScript.Quote(text)});");

    public void ExecCommand(string command, bool showUI, object value) => _browser.Run(
        _generation,
        $"document.execCommand({WebScript.Quote(command)}, {(showUI ? "true" : "false")}, {(value is null ? "null" : WebScript.Quote(Convert.ToString(value, Globalization.CultureInfo.InvariantCulture)!))});");

    public void Focus() => _browser.Run(_generation, "window.focus();");

    public HtmlElement? GetElementById(string id) => _browser.Element(_generation, $"document.getElementById({WebScript.Quote(id)})");

    /// <summary>The element at a point of the page, in the units of the page.</summary>
    public HtmlElement? GetElementFromPoint(Point point) => _browser.Element(_generation, WebScript.Js($"document.elementFromPoint({point.X}, {point.Y})"));

    public HtmlElementCollection GetElementsByTagName(string tagName) =>
        _browser.Elements(_generation, $"document.getElementsByTagName({WebScript.Quote(tagName)})");

    /// <summary>Empties the document for <see cref="Write"/>. The entry in the history stays as it is.</summary>
    public HtmlDocument? OpenNew(bool replaceInHistory)
    {
        _browser.Run(_generation, "document.open();");
        return this;
    }

    public HtmlElement? CreateElement(string elementTag) => _browser.Element(_generation, $"document.createElement({WebScript.Quote(elementTag)})");

    public object? InvokeScript(string scriptName) => InvokeScript(scriptName, null);

    /// <summary>Calls a function of the page with strings, numbers, booleans and null; null when it cannot be called.</summary>
    public object? InvokeScript(string scriptName, object[]? args)
    {
        return _browser.Evaluate(_generation, WebScript.GetInvocation(scriptName, args ?? [])) is { Length: > 0 } answer
            ? WebScript.GetResult(answer)
            : null;
    }

    public void AttachEventHandler(string eventName, EventHandler eventHandler) =>
        _browser.AddScriptHandler(_generation, Self, HtmlElement.EventType(eventName), eventHandler);

    public void DetachEventHandler(string eventName, EventHandler eventHandler) =>
        _browser.RemoveScriptHandler(_generation, Self, HtmlElement.EventType(eventName), eventHandler);

    public event HtmlElementEventHandler? Click
    {
        add => Add("click", value);
        remove => Remove("click", value);
    }

    public event HtmlElementEventHandler? ContextMenuShowing
    {
        add => Add("contextmenu", value);
        remove => Remove("contextmenu", value);
    }

    public event HtmlElementEventHandler? Focusing
    {
        add => Add("focusin", value);
        remove => Remove("focusin", value);
    }

    public event HtmlElementEventHandler? LosingFocus
    {
        add => Add("focusout", value);
        remove => Remove("focusout", value);
    }

    public event HtmlElementEventHandler? MouseDown
    {
        add => Add("mousedown", value);
        remove => Remove("mousedown", value);
    }

    public event HtmlElementEventHandler? MouseLeave
    {
        add => Add("mouseout", value);
        remove => Remove("mouseout", value);
    }

    public event HtmlElementEventHandler? MouseMove
    {
        add => Add("mousemove", value);
        remove => Remove("mousemove", value);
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

    /// <summary>Never raised outside Windows.</summary>
    [Obsolete(WebBrowser.NoEffect)]
    public event HtmlElementEventHandler? Stop
    {
        add { }
        remove { }
    }

    public static bool operator ==(HtmlDocument? left, HtmlDocument? right) =>
        left is null ? right is null : right is not null && right.IsOf(left._browser, left._generation);

    public static bool operator !=(HtmlDocument? left, HtmlDocument? right) => !(left == right);

    public override int GetHashCode() => HashCode.Combine(_browser, _generation);

    public override bool Equals(object? obj) => this == (obj as HtmlDocument);

    private void Add(string type, HtmlElementEventHandler? handler) => _browser.AddScriptHandler(_generation, Self, type, handler);

    private void Remove(string type, HtmlElementEventHandler? handler) => _browser.RemoveScriptHandler(_generation, Self, type, handler);

    private string Text(string expression) => _browser.ScriptText(_generation, expression);

    private Color GetColor(string property)
    {
        string text = Text($"document.{property}");
        try
        {
            return text.Length == 0 ? Color.Empty : ColorTranslator.FromHtml(text);
        }
        catch (Exception e) when (e is ArgumentException or FormatException or InvalidOperationException)
        {
            return Color.Empty; // a name that only browsers know
        }
    }

    private void SetColor(string property, Color color) =>
        _browser.Run(_generation, WebScript.Js($"document.{property} = '#{color.R:x2}{color.G:x2}{color.B:x2}';"));
}
#endif
