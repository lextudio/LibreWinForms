# WebBrowser

LibreWinForms hosts no ActiveX control, so `WebBrowser` does not host Internet Explorer, on Windows as little as
anywhere else: it shows its pages in a web view that the application provides and reaches the document through
scripts. The sources that drove the COM browser (the event sink, the site, the `Html*` shims) are gone.

## Structure

- `WebBrowser.cs` and the `Html*.cs` files beside it are the only implementation, with the public members that
  Windows Forms has always had.
- `WebBrowserBase` stays the base class, and `WebBrowserSiteBase` stays for derived classes to compile against.
  Neither has an ActiveX state: what served the ActiveX control does nothing and is obsolete.
- `System.Windows.Forms` sees the web view only as `ILibreWebBrowser` (`LibreWinForms.Platform`, `WebBrowser.cs`).
  LibreWinForms has no browser of its own: an application registers one with `LibreWebBrowsers.Register` before it
  creates the control, for example `LeXtudio.Web.WebView2.WinForms.WebBrowserOnCore.Register()`. Without one the
  control stays empty and its members give empty values.
- The web view is a native view in the window of the form (`LibreNativeViews`), not a control: it lies above
  everything the form draws, and the control moves it when the control or one of its ancestors moves, resizes, hides
  or changes its parent. As a child window of Windows is clipped by the windows it lies in, the view is clipped by the
  client areas of the control's containers (`ILibreWebBrowser.Show` takes that clip); nothing of it shows while none of
  it is inside them. It keeps its place in the Tab order then, as such a child window does; the page gets the
  keyboard once the view shows again.
- The focus works as with a child window: the control is in the Tab order of the form once its view is shown. Tab
  and Shift+Tab into it give the focus to the first and the last element of the page (`Select` tells which), other
  ways in give the page back the element it had, and a click into the page gives the control the focus
  (`ILibreWebBrowserClient.GotFocus`). Tab past the last element or Shift+Tab before the first moves on to the next
  control of the form (`ILibreWebBrowserClient.MoveFocus`), or round the page when there is none. When another
  control takes the focus, the keyboard goes back to the window (`ILibreWebBrowser.ReleaseFocus`).
- `WebScript.cs` holds two scripts that run in every document before its own. One makes `window.external` the
  `ObjectForScripting`: a call goes through `prompt()`, the one way a page can wait for the application. The other
  gives the elements of the document numbers, by which `HtmlElement` names them, and posts the events that the
  application listens to.

## What works

- Navigation: `Url`, the `Navigate` overloads with posted data and headers, `GoBack`, `GoForward`, `Refresh`, `Stop`,
  `DocumentText`, `DocumentStream`, `AllowNavigation`, and the events `Navigating` (which can cancel), `Navigated`,
  `DocumentCompleted`, `DocumentTitleChanged`, `CanGoBackChanged`, `CanGoForwardChanged`, `EncryptionLevelChanged`
  and `NewWindow`. `ProgressChanged` is raised when a navigation starts and when it ends.
- State: `DocumentTitle`, `DocumentType`, `ReadyState`, `IsBusy`, `IsOffline`, `CanGoBack`, `CanGoForward`, `Version`
  (of the browser engine), `EncryptionLevel` (`Bit128` for https, as the strength is not known).
- `IsWebBrowserContextMenuEnabled` and `ScrollBarsEnabled`, applied to each document when it has loaded. Without
  scroll bars the document hides what overflows; what the page had set for that comes back with them.
- `ObjectForScripting`: public methods, properties and fields, with strings, numbers, booleans and null.
- `HtmlDocument`, `HtmlElement`, `HtmlWindow` and `HtmlHistory`: reading and changing the document, `InvokeScript`,
  `InvokeMember`, `ExecCommand`, and the events of elements, the document and the window.
- `HtmlWindow.Alert`, `Confirm` and `Prompt`, and the same calls of a page, as dialogs of the application.

## Differences

- Every member of the `Html*` classes runs a script in the page and waits for it. While a script of the page waits
  for the application (inside a call of `window.external` or a script dialog) no other script can run: the members
  give empty values and change nothing. The same holds for an element or document that is gone.
- Event handlers run after the page has gone on, so `HtmlElementEventArgs.ReturnValue` and `BubbleEvent` cannot stop
  what the page does. Listeners end with the document they were added to.
- `HtmlElementCollection` holds the elements as they were when it was read.
- A new window that a page asks for, `Navigate` with `newWindow`, and the target `_blank` open in the browser of the
  system. A named target is passed to the page (`window.open`), without posted data or headers.
- `HtmlHistory.Go(string)` navigates to the address.
- An address given as text is completed as Internet Explorer read it: a full path becomes a `file:` address, and a
  text without a scheme is taken for a host and gets `http://`.
- Controls of the form never lie above the web view, even where they come later in the z-order: only the
  containers of the control clip it.
- `HtmlDocument.GetElementFromPoint` and the mouse positions of events count in the units of the page.

## No effect: marked obsolete

These members are there so that code compiles, do nothing, and carry `[Obsolete]` so that the compiler says so.

- `WebBrowser`: `AllowWebBrowserDrop`, `ScriptErrorsSuppressed`, `WebBrowserShortcutsEnabled`, `StatusText` and
  `StatusTextChanged`, `FileDownload`, `GoHome`, `GoSearch`, `Print`, `ShowPageSetupDialog`, `ShowPrintDialog`,
  `ShowPrintPreviewDialog`, `ShowPropertiesDialog`, `ShowSaveAsDialog`.
- `WebBrowserBase.ActiveXInstance` (always null). `AttachInterfaces`, `DetachInterfaces`, `CreateSink`, `DetachSink`
  and `CreateWebBrowserSiteBase` are never called. `WebBrowserSiteBase` and `WebBrowser.WebBrowserSite` are sites
  of nothing.
- The COM objects `HtmlDocument.DomDocument`, `HtmlElement.DomElement`, `HtmlWindow.DomWindow` and
  `HtmlHistory.DomHistory` are placeholders.
- `HtmlDocument`: the setter of `Encoding`, the event `Stop`.
- `HtmlWindow`: `Frames` (empty) and the indexers of `HtmlWindowCollection`, `Opener`, `WindowFrameElement`,
  `IsClosed`, `Close`, `MoveTo`, `ResizeTo`, the setter of `Size`, `Open` and `OpenNew`.
- `HtmlElementEventArgs`: the setters of `ReturnValue` and `BubbleEvent`.

## Tests

`CanonicalWebBrowserTests` runs the control against a web view that the test plays, in the ordinary source lane
(`--filter-method '*PortableWebBrowser*'`), the Tab order with the headless platform's keys. A real web view is tried
by `samples/WinFormsProbe` of WebView2 Core, with Tab, Shift+Tab and clicks sent through the system's event queue.
