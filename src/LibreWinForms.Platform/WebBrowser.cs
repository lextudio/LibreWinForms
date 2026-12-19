// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;

namespace LibreWinForms.Platform;

/// <summary>
/// What shows the pages of a <c>WebBrowser</c> control. LibreWinForms has no browser of its own: an application
/// registers one with <see cref="LibreWebBrowsers.Register"/>, and without one the control stays empty.
/// </summary>
public interface ILibreWebBrowserService
{
    /// <summary>
    /// A web view for one control, or null where there is none on this system. <paramref name="documentScript"/>
    /// runs in every document before its own scripts.
    /// </summary>
    ILibreWebBrowser? Create(ILibreWebBrowserClient client, string documentScript);
}

/// <summary>The control, as its web view sees it. Called on the thread of the control.</summary>
public interface ILibreWebBrowserClient
{
    /// <summary>A navigation is about to start; false cancels it.</summary>
    bool Navigating(string url);

    /// <summary>
    /// Another document, the one at the address, begins to show. Not for a navigation within the document (to a
    /// fragment or through the history API of scripts): what the control holds of a document ends with this call.
    /// </summary>
    void Navigated(string url);

    /// <summary>The navigation to the address has ended, with or without a document.</summary>
    void Completed(string url);

    void TitleChanged();

    void HistoryChanged();

    /// <summary>The page asks for another window; false refuses it.</summary>
    bool NewWindow(string url);

    /// <summary>A value that a script has posted with <c>window.chrome.webview.postMessage</c>, as JSON.</summary>
    void Message(string json);

    void Alert(string message);

    bool Confirm(string message);

    /// <summary>The answer to a script's <c>prompt</c>, or null for none. The script waits for it.</summary>
    string? Prompt(string message, string defaultText);

    /// <summary>The user put the keyboard into the web view (a click): the control takes the focus of the form.</summary>
    void GotFocus();

    /// <summary>The user tabbed out of the page, forward or backward.</summary>
    /// <returns>True when the focus has moved to another control; otherwise the view keeps it.</returns>
    bool MoveFocus(bool forward);
}

/// <summary>How the keyboard focus comes to a web view.</summary>
public enum LibreWebBrowserFocus
{
    /// <summary>Code or the system gave it: the element that had it in the page gets it again.</summary>
    Programmatic,

    /// <summary>Tab: the first element of the page gets it.</summary>
    Next,

    /// <summary>Shift+Tab: the last element of the page gets it.</summary>
    Previous,
}

/// <summary>One web view. Calls made before it is first shown wait until then.</summary>
public interface ILibreWebBrowser : IDisposable
{
    /// <summary>The address of the document, or of the navigation that waits; null before any.</summary>
    string? Url { get; }

    string Title { get; }

    bool CanGoBack { get; }

    bool CanGoForward { get; }

    /// <summary>The name and version of the browser engine, such as <c>WebKit 619.1</c>; an empty text when not known.</summary>
    string EngineVersion { get; }

    void Navigate(string url, byte[]? postData, string? headers);

    void NavigateToHtml(string html);

    void Stop();

    void GoBack();

    void GoForward();

    void Refresh();

    /// <summary>
    /// Runs a script in the document and waits for the text that it returns. Null when no script can run now: before
    /// the view is first shown, while a script of the page waits for the application, or when the script fails or
    /// returns no text.
    /// </summary>
    string? Evaluate(string script);

    /// <summary>
    /// Shows the view in the top-level window with the given handle. <paramref name="bounds"/> lie in the client
    /// area of that window, whose size is <paramref name="client"/>; only the part inside <paramref name="clip"/> (the
    /// containers of the control) is drawn and takes input.
    /// </summary>
    void Show(nint windowHandle, Rectangle bounds, Rectangle clip, Size client);

    void Hide();

    /// <summary>Whether the view has the keyboard.</summary>
    bool HasFocus { get; }

    /// <summary>Gives the view the keyboard.</summary>
    void Focus(LibreWebBrowserFocus reason);

    /// <summary>Gives the keyboard back to the window when the view has it: another control has the focus now.</summary>
    void ReleaseFocus();
}

/// <summary>The browser that <c>WebBrowser</c> controls use.</summary>
public static class LibreWebBrowsers
{
    private static ILibreWebBrowserService? s_current;

    /// <summary>The registered browser, or null.</summary>
    public static ILibreWebBrowserService? Current => Volatile.Read(ref s_current);

    /// <summary>
    /// Makes <paramref name="service"/> the browser of the controls created from now on. Disposing the result takes
    /// it away again, unless another one was registered since.
    /// </summary>
    public static IDisposable Register(ILibreWebBrowserService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        Volatile.Write(ref s_current, service);
        return new Registration(service);
    }

    private sealed class Registration(ILibreWebBrowserService service) : IDisposable
    {
        public void Dispose() => Interlocked.CompareExchange(ref s_current, null, service);
    }
}
