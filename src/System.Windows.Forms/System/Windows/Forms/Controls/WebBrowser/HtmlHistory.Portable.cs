// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
namespace System.Windows.Forms;

/// <summary>The history of a window, outside Windows.</summary>
public sealed class HtmlHistory : IDisposable
{
    private readonly WebBrowser _browser;
    private readonly int _generation;
    private readonly object _placeholder = new();

    internal HtmlHistory(WebBrowser browser, int generation)
    {
        _browser = browser;
        _generation = generation;
    }

    public void Dispose()
    {
    }

    public int Length => _browser.ScriptNumber(_generation, "history.length");

    public void Back(int numberBack)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(numberBack);
        Go(-numberBack);
    }

    public void Forward(int numberForward)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(numberForward);
        Go(numberForward);
    }

    public void Go(Uri url) => Go(url.ToString());

    /// <summary>Navigates to the address, which may be relative to the page; the web view cannot look for it in the history.</summary>
    public void Go(string urlString) => _browser.Run(_generation, $"location.href = {WebScript.Quote(urlString)};");

    public void Go(int relativePosition)
    {
        if (relativePosition != 0)
        {
            _browser.Run(_generation, WebScript.Js($"history.go({relativePosition});"));
        }
    }

    [Obsolete(WebBrowser.NoObject)]
    public object DomHistory => _placeholder;
}
#endif
