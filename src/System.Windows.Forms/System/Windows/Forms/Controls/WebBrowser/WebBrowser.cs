// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Text;
using System.Text.Json;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

/// <summary>
///  The WebBrowser control. LibreWinForms hosts no Internet Explorer, on any system: the pages are shown by the browser
///  registered with <see cref="LibreWebBrowsers"/>, and the document object model is reached through scripts.
///  docs/web-browser.md lists what works and what does not.
/// </summary>
[DefaultProperty(nameof(Url))]
[DefaultEvent(nameof(DocumentCompleted))]
[Docking(DockingBehavior.AutoDock)]
[SRDescription(nameof(SR.DescriptionWebBrowser))]
[Designer($"System.Windows.Forms.Design.WebBrowserDesigner, {Assemblies.SystemDesign}")]
public partial class WebBrowser : WebBrowserBase
{
    internal const string NoEffect = "This member has no effect: LibreWinForms shows pages in the web view of the system, which has no counterpart for it.";
    internal const string NoObject = "LibreWinForms has no COM object of a page: the value is a placeholder.";

    private const long ProgressMaximum = 10000;

    private ILibreWebBrowser? _view; // null without a registered browser, and once disposed
    private readonly List<Control> _ancestors = [];
    private readonly Dictionary<(int Target, string Type), List<Delegate>> _scriptHandlers = [];
    private object? _objectForScripting;
    private HtmlDocument? _document;
    private WebBrowserEncryptionLevel _encryptionLevel = WebBrowserEncryptionLevel.Unknown;
    private WebBrowserReadyState _readyState = WebBrowserReadyState.Uninitialized;
    private bool _allowNavigation = true;
    private bool _allowDrop = true;
    private bool _scriptErrorsSuppressed;
    private bool _shortcutsEnabled = true;
    private bool _contextMenuEnabled = true;
    private bool _scrollBarsEnabled = true;
    private bool _canGoBack;
    private bool _canGoForward;
    private bool _isBusy;
    private bool _hasDocument;
    private bool _isShown;
    private bool _isPlaced; // in a shown form, though maybe clipped out of sight by its containers
    private LibreWebBrowserFocus _focusReason; // while the control is selected
    private LibreWebBrowserFocus? _pendingFocus; // the control got the focus while its view was not shown
    private int _generation;

    public WebBrowser()
    {
        _view = LibreWebBrowsers.Current?.Create(new Client(this), WebScript.DocumentScript + WebScript.PageScript);
    }

    [SRDescription(nameof(SR.WebBrowserAllowNavigationDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [DefaultValue(true)]
    public bool AllowNavigation
    {
        get => _allowNavigation;
        set => _allowNavigation = value;
    }

    [SRDescription(nameof(SR.WebBrowserAllowWebBrowserDropDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [DefaultValue(true)]
    [Obsolete(NoEffect)]
    public bool AllowWebBrowserDrop
    {
        get => _allowDrop;
        set => _allowDrop = value;
    }

    [SRDescription(nameof(SR.WebBrowserScriptErrorsSuppressedDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [DefaultValue(false)]
    [Obsolete(NoEffect)]
    public bool ScriptErrorsSuppressed
    {
        get => _scriptErrorsSuppressed;
        set => _scriptErrorsSuppressed = value;
    }

    internal override bool SupportsUiaProviders => true;

    [SRDescription(nameof(SR.WebBrowserWebBrowserShortcutsEnabledDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [DefaultValue(true)]
    [Obsolete(NoEffect)]
    public bool WebBrowserShortcutsEnabled
    {
        get => _shortcutsEnabled;
        set => _shortcutsEnabled = value;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool CanGoBack => _canGoBack;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool CanGoForward => _canGoForward;

    /// <summary>
    ///  The document that is shown, or null before the first one. Its members run scripts in the page and wait for
    ///  them, so they give empty values while a script of the page waits for the application.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public HtmlDocument? Document => _hasDocument ? _document ??= new HtmlDocument(this, _generation) : null;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Stream? DocumentStream
    {
        get => Document is null ? null : new MemoryStream(Encoding.UTF8.GetBytes(DocumentText), writable: false);
        set
        {
            if (value is null)
            {
                DocumentText = string.Empty;
                return;
            }

            // As a browser reads a file: a byte order mark decides, else UTF-8.
            using StreamReader reader = new(value, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: -1, leaveOpen: true);
            DocumentText = reader.ReadToEnd();
        }
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    [AllowNull]
    public string DocumentText
    {
        get => ScriptText(_generation, "document.documentElement ? document.documentElement.outerHTML : ''");
        set => _view?.NavigateToHtml(value ?? string.Empty);
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string DocumentTitle => _view?.Title ?? string.Empty;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string DocumentType => ScriptText(_generation, "document.contentType");

    /// <summary>Whether the document came over an encrypted connection; the strength of the encryption is not known.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public WebBrowserEncryptionLevel EncryptionLevel => _hasDocument ? _encryptionLevel : WebBrowserEncryptionLevel.Unknown;

    public override bool Focused => base.Focused;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsBusy => _isBusy;

    [SRDescription(nameof(SR.WebBrowserIsOfflineDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsOffline => ScriptFlag(_generation, "navigator.onLine === false");

    [SRDescription(nameof(SR.WebBrowserIsWebBrowserContextMenuEnabledDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [DefaultValue(true)]
    public bool IsWebBrowserContextMenuEnabled
    {
        get => _contextMenuEnabled;
        set
        {
            _contextMenuEnabled = value;
            ApplyPageSettings();
        }
    }

    /// <summary>
    ///  The object that scripts of the page reach as <c>window.external</c>: its public methods, properties and
    ///  fields, with strings, numbers, booleans and null as values.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public object? ObjectForScripting
    {
        get => _objectForScripting;
        set => _objectForScripting = value;
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public new Padding Padding
    {
        get => base.Padding;
        set => base.Padding = value;
    }

    [Browsable(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SRCategory(nameof(SR.CatLayout))]
    [SRDescription(nameof(SR.ControlOnPaddingChangedDescr))]
    public new event EventHandler? PaddingChanged
    {
        add => base.PaddingChanged += value;
        remove => base.PaddingChanged -= value;
    }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public WebBrowserReadyState ReadyState => _hasDocument ? _readyState : WebBrowserReadyState.Uninitialized;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    [Obsolete(NoEffect)]
    public virtual string StatusText => string.Empty;

    [SRDescription(nameof(SR.WebBrowserUrlDescr))]
    [Bindable(true)]
    [SRCategory(nameof(SR.CatBehavior))]
    [TypeConverter(typeof(WebBrowserUriTypeConverter))]
    [DefaultValue(null)]
    public Uri? Url
    {
        get => Uri.TryCreate(_view?.Url, UriKind.Absolute, out Uri? url) ? url : null;
        set
        {
            if (value is not null && value.ToString().Length == 0)
            {
                value = null;
            }

            NavigateCore(ReadyNavigateToUrl(value), newWindow: false, targetFrameName: null, postData: null, headers: null);
        }
    }

    /// <summary>The version of the browser engine; 0.0 when it is not known.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Version Version
    {
        get
        {
            // The engine gives its name with the numbers, as in "WebKit 619.1".
            string text = _view?.EngineVersion ?? string.Empty;
            int start = text.AsSpan().IndexOfAnyInRange('0', '9');
            if (start < 0)
            {
                return new Version(0, 0);
            }

            // At most four numbers make a version; WebKit gives five.
            int[] numbers = new int[4];
            int count = 0;
            foreach (string part in text[start..].Split('.'))
            {
                int digits = 0;
                while (digits < part.Length && char.IsAsciiDigit(part[digits]))
                {
                    digits++;
                }

                if (count == numbers.Length || digits == 0 || !int.TryParse(part.AsSpan(0, digits), out numbers[count]))
                {
                    break;
                }

                count++;
                if (digits < part.Length)
                {
                    break;
                }
            }

            return count switch
            {
                0 => new Version(0, 0),
                1 or 2 => new Version(numbers[0], numbers[1]),
                3 => new Version(numbers[0], numbers[1], numbers[2]),
                _ => new Version(numbers[0], numbers[1], numbers[2], numbers[3])
            };
        }
    }

    public bool GoBack()
    {
        if (_view is null || !_view.CanGoBack)
        {
            return false;
        }

        _view.GoBack();
        return true;
    }

    public bool GoForward()
    {
        if (_view is null || !_view.CanGoForward)
        {
            return false;
        }

        _view.GoForward();
        return true;
    }

    [Obsolete(NoEffect)]
    public void GoHome()
    {
    }

    [Obsolete(NoEffect)]
    public void GoSearch()
    {
    }

    public void Navigate(Uri? url) => Url = url;

    public void Navigate(string urlString) =>
        NavigateCore(ReadyNavigateToUrl(urlString), newWindow: false, targetFrameName: null, postData: null, headers: null);

    public void Navigate(Uri? url, string? targetFrameName) =>
        NavigateCore(ReadyNavigateToUrl(url), newWindow: false, targetFrameName, postData: null, headers: null);

    public void Navigate(string urlString, string? targetFrameName) =>
        NavigateCore(ReadyNavigateToUrl(urlString), newWindow: false, targetFrameName, postData: null, headers: null);

    /// <summary>With <paramref name="newWindow"/>, the address opens in the browser of the system.</summary>
    public void Navigate(Uri? url, bool newWindow) =>
        NavigateCore(ReadyNavigateToUrl(url), newWindow, targetFrameName: null, postData: null, headers: null);

    /// <summary>With <paramref name="newWindow"/>, the address opens in the browser of the system.</summary>
    public void Navigate(string urlString, bool newWindow) =>
        NavigateCore(ReadyNavigateToUrl(urlString), newWindow, targetFrameName: null, postData: null, headers: null);

    public void Navigate(Uri? url, string? targetFrameName, byte[]? postData, string? additionalHeaders) =>
        NavigateCore(ReadyNavigateToUrl(url), newWindow: false, targetFrameName, postData, additionalHeaders);

    public void Navigate(string urlString, string? targetFrameName, byte[]? postData, string? additionalHeaders) =>
        NavigateCore(ReadyNavigateToUrl(urlString), newWindow: false, targetFrameName, postData, additionalHeaders);

    [Obsolete(NoEffect)]
    public void Print()
    {
    }

    public override void Refresh() => _view?.Refresh();

    /// <summary>Loads the document again; the web view decides what it takes from its cache.</summary>
    public void Refresh(WebBrowserRefreshOption opt) => _view?.Refresh();

    [SRDescription(nameof(SR.WebBrowserScrollBarsEnabledDescr))]
    [SRCategory(nameof(SR.CatBehavior))]
    [DefaultValue(true)]
    public bool ScrollBarsEnabled
    {
        get => _scrollBarsEnabled;
        set
        {
            _scrollBarsEnabled = value;
            ApplyPageSettings();
        }
    }

    [Obsolete(NoEffect)]
    public void ShowPageSetupDialog()
    {
    }

    [Obsolete(NoEffect)]
    public void ShowPrintDialog()
    {
    }

    [Obsolete(NoEffect)]
    public void ShowPrintPreviewDialog()
    {
    }

    [Obsolete(NoEffect)]
    public void ShowPropertiesDialog()
    {
    }

    [Obsolete(NoEffect)]
    public void ShowSaveAsDialog()
    {
    }

    public void Stop()
    {
        _view?.Stop();
        _isBusy = false;
    }

    [Browsable(false)]
    [SRCategory(nameof(SR.CatPropertyChanged))]
    [SRDescription(nameof(SR.WebBrowserCanGoBackChangedDescr))]
    public event EventHandler? CanGoBackChanged;

    [Browsable(false)]
    [SRCategory(nameof(SR.CatPropertyChanged))]
    [SRDescription(nameof(SR.WebBrowserCanGoForwardChangedDescr))]
    public event EventHandler? CanGoForwardChanged;

    [SRCategory(nameof(SR.CatBehavior))]
    [SRDescription(nameof(SR.WebBrowserDocumentCompletedDescr))]
    public event WebBrowserDocumentCompletedEventHandler? DocumentCompleted;

    [Browsable(false)]
    [SRCategory(nameof(SR.CatPropertyChanged))]
    [SRDescription(nameof(SR.WebBrowserDocumentTitleChangedDescr))]
    public event EventHandler? DocumentTitleChanged;

    [Browsable(false)]
    [SRCategory(nameof(SR.CatPropertyChanged))]
    [SRDescription(nameof(SR.WebBrowserEncryptionLevelChangedDescr))]
    public event EventHandler? EncryptionLevelChanged;

    /// <summary>Never raised.</summary>
    [SRCategory(nameof(SR.CatBehavior))]
    [SRDescription(nameof(SR.WebBrowserFileDownloadDescr))]
    [Obsolete(NoEffect)]
    public event EventHandler? FileDownload;

    [SRCategory(nameof(SR.CatAction))]
    [SRDescription(nameof(SR.WebBrowserNavigatedDescr))]
    public event WebBrowserNavigatedEventHandler? Navigated;

    [SRCategory(nameof(SR.CatAction))]
    [SRDescription(nameof(SR.WebBrowserNavigatingDescr))]
    public event WebBrowserNavigatingEventHandler? Navigating;

    /// <summary>The page asks for another window. Unless cancelled, the address opens in the browser of the system.</summary>
    [SRCategory(nameof(SR.CatAction))]
    [SRDescription(nameof(SR.WebBrowserNewWindowDescr))]
    public event CancelEventHandler? NewWindow;

    /// <summary>Raised when a navigation starts and when it ends: the web view tells nothing in between.</summary>
    [SRCategory(nameof(SR.CatAction))]
    [SRDescription(nameof(SR.WebBrowserProgressChangedDescr))]
    public event WebBrowserProgressChangedEventHandler? ProgressChanged;

    /// <summary>Never raised.</summary>
    [Browsable(false)]
    [SRCategory(nameof(SR.CatPropertyChanged))]
    [SRDescription(nameof(SR.WebBrowserStatusTextChangedDescr))]
    [Obsolete(NoEffect)]
    public event EventHandler? StatusTextChanged;

    protected override Size DefaultSize => new(250, 250);

    [Obsolete(NoActiveX)]
    protected override void AttachInterfaces(object nativeActiveXObject)
    {
    }

    [Obsolete(NoActiveX)]
    protected override void DetachInterfaces()
    {
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new WebBrowserAccessibleObject(this);

    [Obsolete(NoActiveX)]
    protected override void CreateSink()
    {
    }

    [Obsolete(NoActiveX)]
    protected override void DetachSink()
    {
    }

    [Obsolete(NoActiveX)]
    protected override WebBrowserSiteBase CreateWebBrowserSiteBase() => new WebBrowserSite(this);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Watch(null);
            _scriptHandlers.Clear();
            _hasDocument = false;
            _document = null;
            _view?.Dispose();
            _view = null;
        }

        base.Dispose(disposing);
    }

    protected virtual void OnCanGoBackChanged(EventArgs e) => CanGoBackChanged?.Invoke(this, e);

    protected virtual void OnCanGoForwardChanged(EventArgs e) => CanGoForwardChanged?.Invoke(this, e);

    protected virtual void OnDocumentCompleted(WebBrowserDocumentCompletedEventArgs e) => DocumentCompleted?.Invoke(this, e);

    protected virtual void OnDocumentTitleChanged(EventArgs e) => DocumentTitleChanged?.Invoke(this, e);

    protected virtual void OnEncryptionLevelChanged(EventArgs e) => EncryptionLevelChanged?.Invoke(this, e);

    protected virtual void OnFileDownload(EventArgs e)
    {
#pragma warning disable CS0618 // The event is never raised; a derived class may still call this.
        FileDownload?.Invoke(this, e);
#pragma warning restore CS0618
    }

    protected virtual void OnNavigated(WebBrowserNavigatedEventArgs e) => Navigated?.Invoke(this, e);

    protected virtual void OnNavigating(WebBrowserNavigatingEventArgs e) => Navigating?.Invoke(this, e);

    protected virtual void OnNewWindow(CancelEventArgs e) => NewWindow?.Invoke(this, e);

    protected virtual void OnProgressChanged(WebBrowserProgressChangedEventArgs e) => ProgressChanged?.Invoke(this, e);

    protected virtual void OnStatusTextChanged(EventArgs e)
    {
#pragma warning disable CS0618 // The event is never raised; a derived class may still call this.
        StatusTextChanged?.Invoke(this, e);
#pragma warning restore CS0618
    }

    protected override void WndProc(ref Message m) => base.WndProc(ref m);

    // The web view takes the focus with the control, and from where: Tab, Shift+Tab, or anything else. As a child
    // window of Windows, a control that its containers have scrolled out of sight can take it too.
    internal override bool CanSelectCore() => _view is not null && _isPlaced && base.CanSelectCore();

    protected override void Select(bool directed, bool forward)
    {
        _focusReason = !directed ? LibreWebBrowserFocus.Programmatic : forward ? LibreWebBrowserFocus.Next : LibreWebBrowserFocus.Previous;
        try
        {
            base.Select(directed, forward);
        }
        finally
        {
            _focusReason = LibreWebBrowserFocus.Programmatic;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (_view is not { HasFocus: false } view)
        {
            return;
        }

        if (_isShown)
        {
            view.Focus(_focusReason);
        }
        else
        {
            _pendingFocus = _focusReason; // for when it shows, for example scrolled into view by its container
        }
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _pendingFocus = null;
        _view?.ReleaseFocus();
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        Watch(this);
        Place();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Watch(this);
        Place();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        base.OnHandleDestroyed(e);
        Place();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        Place();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Place();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        Place();
    }

    // Scripts. A value belongs to the document it was read from: with another generation there is nothing to read.

    internal int Generation => _generation;

    /// <summary>The text that a script returns, or null when it cannot run now.</summary>
    internal string? Evaluate(int generation, string script) => generation == _generation && _hasDocument ? _view?.Evaluate(script) : null;

    /// <summary>The value of an expression; null when it cannot be read or fails.</summary>
    internal JsonElement? Script(int generation, string expression)
    {
        string? answer = Evaluate(generation, $$"""(() => { try { return JSON.stringify([({{expression}})]); } catch (error) { return ""; } })()""");
        if (string.IsNullOrEmpty(answer))
        {
            return null;
        }

        try
        {
            // A page can change what JSON.stringify gives: anything but the array of one value reads as nothing.
            using JsonDocument document = JsonDocument.Parse(answer);
            JsonElement root = document.RootElement;
            return root.ValueKind == JsonValueKind.Array && root.GetArrayLength() == 1 ? root[0].Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal string ScriptText(int generation, string expression)
    {
        if (Script(generation, expression) is not { ValueKind: JsonValueKind.String } value)
        {
            return string.Empty;
        }

        try
        {
            return value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return string.Empty; // half of a surrogate pair, which no string of the application can hold
        }
    }

    internal int ScriptNumber(int generation, string expression) =>
        Script(generation, expression) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out double number)
            ? (int)Math.Clamp(Math.Round(number), int.MinValue, int.MaxValue)
            : 0;

    internal bool ScriptFlag(int generation, string expression) => Script(generation, expression) is { ValueKind: JsonValueKind.True };

    internal void Run(int generation, string statements) =>
        Evaluate(generation, $$"""(() => { try { {{statements}} } catch (error) { } return ""; })()""");

    internal HtmlElement? Element(int generation, string expression) =>
        ScriptNumber(generation, $"__lwf.id({expression})") is > 0 and int id ? new HtmlElement(this, generation, id) : null;

    internal HtmlElementCollection Elements(int generation, string expression)
    {
        List<HtmlElement> elements = [];
        if (Script(generation, $"__lwf.ids({expression})") is { ValueKind: JsonValueKind.Array } ids)
        {
            foreach (JsonElement id in ids.EnumerateArray())
            {
                if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out int number) && number > 0)
                {
                    elements.Add(new HtmlElement(this, generation, number));
                }
            }
        }

        return new HtmlElementCollection(this, generation, elements);
    }

    /// <summary>Listens to an event of an element, of the document (-1) or of the window (-2). Handlers run after the page has gone on.</summary>
    internal void AddScriptHandler(int generation, int target, string type, Delegate? handler)
    {
        if (handler is null || generation != _generation || !_hasDocument)
        {
            return;
        }

        if (!_scriptHandlers.TryGetValue((target, type), out List<Delegate>? handlers))
        {
            _scriptHandlers[(target, type)] = handlers = [];
        }

        // Asked for with every handler: the page listens once, and an earlier call may not have reached it, as no
        // script runs while one of the page waits for the application.
        Run(generation, WebScript.Js($"__lwf.on({target}, {WebScript.Quote(type)});"));
        handlers.Add(handler);
    }

    internal void RemoveScriptHandler(int generation, int target, string type, Delegate? handler)
    {
        if (handler is null || generation != _generation || !_scriptHandlers.TryGetValue((target, type), out List<Delegate>? handlers))
        {
            return;
        }

        handlers.Remove(handler);
        if (handlers.Count == 0)
        {
            _scriptHandlers.Remove((target, type));
            Run(generation, WebScript.Js($"__lwf.off({target}, {WebScript.Quote(type)});"));
        }
    }

    internal void ShowAlert(string message) =>
        MessageBox.Show(FindForm(), message, DocumentTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    internal bool ShowConfirm(string message) =>
        MessageBox.Show(FindForm(), message, DocumentTitle, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

    internal string? ShowPrompt(string message, string defaultText)
    {
        using Form dialog = new()
        {
            Text = DocumentTitle,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(360, 124)
        };
        Label label = new() { Text = message, Bounds = new Rectangle(12, 12, 336, 40) };
        TextBox input = new() { Text = defaultText, Bounds = new Rectangle(12, 56, 336, 23) };
        Button ok = new() { Text = SR.OKCaption, DialogResult = DialogResult.OK, Bounds = new Rectangle(192, 90, 75, 24) };
        Button cancel = new() { Text = SR.CancelCaption, DialogResult = DialogResult.Cancel, Bounds = new Rectangle(273, 90, 75, 24) };
        dialog.Controls.AddRange(label, input, ok, cancel);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        return dialog.ShowDialog(FindForm()) == DialogResult.OK ? input.Text : null;
    }

    private static string ReadyNavigateToUrl(string? urlString)
    {
        if (string.IsNullOrWhiteSpace(urlString))
        {
            return "about:blank";
        }

        // The Windows control hands the text to Internet Explorer, which opens a path as a file and takes an address
        // without a scheme for a host: "www.example.com", "localhost:8080/a". The web view wants a complete address.
        string address = urlString.Trim();
        if (address.Length > 2 && char.IsAsciiLetter(address[0]) && address[1] == ':' && address[2] is '\\' or '/')
        {
            return new Uri("file:///" + address.Replace('\\', '/')).AbsoluteUri; // a path of Windows, on any system
        }

        if (Path.IsPathFullyQualified(address) && Uri.TryCreate(address, UriKind.Absolute, out Uri? file) && file.IsFile)
        {
            return file.AbsoluteUri;
        }

        // A scheme is a name at the very start. "localhost:8080" looks like one too, so only "//" after it or a
        // scheme that has no "//" counts.
        int colon = address.IndexOf(':');
        bool hasScheme = colon > 0 && char.IsAsciiLetter(address[0]);
        for (int i = 1; hasScheme && i < colon; i++)
        {
            hasScheme = char.IsAsciiLetterOrDigit(address[i]) || address[i] is '+' or '-' or '.';
        }

        if (hasScheme && !address.AsSpan(colon + 1).StartsWith("//"))
        {
            hasScheme = address[..colon].ToLowerInvariant() is "about" or "data" or "javascript" or "mailto" or "file" or "blob";
        }

        return hasScheme ? address : "http://" + address;
    }

    private static string ReadyNavigateToUrl(Uri? url)
    {
        if (url is null)
        {
            return "about:blank";
        }

        return url.IsAbsoluteUri ? url.AbsoluteUri : throw new ArgumentException(SR.WebBrowserNavigateAbsoluteUri, nameof(url));
    }

    private void NavigateCore(string url, bool newWindow, string? targetFrameName, byte[]? postData, string? headers)
    {
        if (newWindow || string.Equals(targetFrameName, "_blank", StringComparison.OrdinalIgnoreCase))
        {
            OpenOutside(url);
        }
        else if (!string.IsNullOrEmpty(targetFrameName) && targetFrameName is not ("_self" or "_top" or "_parent"))
        {
            // A frame of the page takes the address; data and headers cannot be sent along.
            Run(_generation, $"window.open({WebScript.Quote(url)}, {WebScript.Quote(targetFrameName)});");
        }
        else
        {
            _view?.Navigate(url, postData, headers);
        }
    }

    private static void OpenOutside(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            using Process? process = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception e) when (!e.IsCriticalException())
        {
            Debug.WriteLine($"WebBrowser: {address} could not be opened in the browser of the system. {e.Message}");
        }
    }

    private void ApplyPageSettings() => Run(
        _generation,
        $"__lwf.menu = {(_contextMenuEnabled ? "true" : "false")}; __lwf.scroll({(_scrollBarsEnabled ? "true" : "false")});");

    private static Uri ToUri(string url) => Uri.TryCreate(url, UriKind.Absolute, out Uri? address) ? address : new Uri("about:blank");

    // The view lies in the window of the form, so every ancestor that moves, resizes or hides moves it.
    private void Watch(Control? from)
    {
        foreach (Control ancestor in _ancestors)
        {
            ancestor.LocationChanged -= OnAncestorChanged;
            ancestor.SizeChanged -= OnAncestorChanged;
            ancestor.VisibleChanged -= OnAncestorChanged;
            ancestor.ParentChanged -= OnAncestorParentChanged;
        }

        _ancestors.Clear();
        for (Control? ancestor = from?.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            _ancestors.Add(ancestor);
            ancestor.LocationChanged += OnAncestorChanged;
            ancestor.SizeChanged += OnAncestorChanged;
            ancestor.VisibleChanged += OnAncestorChanged;
            ancestor.ParentChanged += OnAncestorParentChanged;
        }
    }

    private void OnAncestorChanged(object? sender, EventArgs e) => Place();

    private void OnAncestorParentChanged(object? sender, EventArgs e)
    {
        Watch(this);
        Place();
    }

    private void Place()
    {
        if (_view is null || IsDisposed || Disposing)
        {
            return;
        }

        bool isPlaced = Visible && IsHandleCreated && Width > 0 && Height > 0
            && TopLevelControl is Form { Visible: true, IsHandleCreated: true, ClientSize: { Width: > 0, Height: > 0 } };
        for (Control? ancestor = Parent; isPlaced && ancestor is not null; ancestor = ancestor.Parent)
        {
            isPlaced = ancestor.Visible;
        }

        // As a window of Windows is clipped by the windows it lies in, the view is clipped by the containers.
        Rectangle bounds = Rectangle.Empty, clip = Rectangle.Empty;
        if (isPlaced && TopLevelControl is Form top)
        {
            bounds = top.RectangleToClient(RectangleToScreen(ClientRectangle));
            clip = new Rectangle(Point.Empty, top.ClientSize);
            for (Control? ancestor = Parent; ancestor is not null && ancestor != top; ancestor = ancestor.Parent)
            {
                clip.Intersect(top.RectangleToClient(ancestor.RectangleToScreen(ancestor.ClientRectangle)));
            }

            clip.Intersect(bounds);
        }

        _isPlaced = isPlaced;
        if (isPlaced && clip.Width > 0 && clip.Height > 0 && TopLevelControl is Form form)
        {
            _isShown = true;
            _view.Show(form.Handle, bounds, clip, form.ClientSize);
            if (_pendingFocus is { } reason && Focused && !_view.HasFocus)
            {
                _pendingFocus = null;
                _view.Focus(reason);
            }
        }
        else if (_isShown)
        {
            _isShown = false;
            _view.Hide();
        }
    }

    private void Dispatch(string json)
    {
        int target, line;
        string type, text, file;
        HtmlElementEventArgs elementArgs;
        int generation = _generation;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("lwf", out JsonElement kind) || kind.GetString() != "event")
            {
                return;
            }

            target = message.GetProperty("target").GetInt32();
            type = message.GetProperty("type").GetString() ?? string.Empty;
            text = message.GetProperty("message").GetString() ?? string.Empty;
            file = message.GetProperty("file").GetString() ?? string.Empty;
            line = message.GetProperty("line").GetInt32();
            elementArgs = new HtmlElementEventArgs(this, generation, message);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Debug.WriteLine($"WebBrowser: a message of the page was not understood. {e.Message}");
            return;
        }

        if (!_scriptHandlers.TryGetValue((target, type), out List<Delegate>? handlers))
        {
            return;
        }

        HtmlDocument? page = Document;
        object? sender = target == -1 ? page : target == -2 ? page?.Window : new HtmlElement(this, generation, target);
        foreach (Delegate handler in handlers.ToArray())
        {
            if (generation != _generation)
            {
                return; // a handler has navigated
            }

            switch (handler)
            {
                case HtmlElementEventHandler elementHandler:
                    elementHandler(sender, elementArgs);
                    break;
                case HtmlElementErrorEventHandler errorHandler:
                    errorHandler(sender, new HtmlElementErrorEventArgs(text, file.Length == 0 ? "about:blank" : file, line));
                    break;
                case EventHandler plainHandler:
                    plainHandler(sender, EventArgs.Empty);
                    break;
            }
        }
    }

    [Obsolete(NoActiveX)]
    protected class WebBrowserSite : WebBrowserSiteBase
    {
        public WebBrowserSite(WebBrowser host) : base(host)
        {
        }
    }

    private sealed class Client(WebBrowser owner) : ILibreWebBrowserClient
    {
        public bool Navigating(string url)
        {
            if (!owner._allowNavigation && owner._hasDocument)
            {
                return false;
            }

            WebBrowserNavigatingEventArgs e = new(ToUri(url), string.Empty);
            owner.OnNavigating(e);
            if (e.Cancel)
            {
                return false;
            }

            owner._isBusy = true;
            owner.OnProgressChanged(new WebBrowserProgressChangedEventArgs(0, ProgressMaximum));
            return true;
        }

        public void GotFocus()
        {
            if (!owner.Focused && owner.CanFocus)
            {
                owner.Focus();
            }
        }

        public bool MoveFocus(bool forward)
        {
            // On to the control after or before this one in the tab order of the form, as Tab does there.
            if (owner.TopLevelControl is not { } top || !owner.Focused)
            {
                return false;
            }

            top.SelectNextControl(owner, forward, tabStopOnly: true, nested: true, wrap: true);
            return !owner.Focused;
        }

        public void Navigated(string url)
        {
            owner._generation++;
            owner._scriptHandlers.Clear();
            owner._document = null;
            owner._hasDocument = true;
            owner._readyState = WebBrowserReadyState.Interactive;
            Uri address = ToUri(url);
            WebBrowserEncryptionLevel level = address.Scheme == Uri.UriSchemeHttps ? WebBrowserEncryptionLevel.Bit128 : WebBrowserEncryptionLevel.Insecure;
            if (level != owner._encryptionLevel)
            {
                owner._encryptionLevel = level;
                owner.OnEncryptionLevelChanged(EventArgs.Empty);
            }

            owner.OnNavigated(new WebBrowserNavigatedEventArgs(address));
        }

        public void Completed(string url)
        {
            owner._isBusy = false;
            owner._readyState = WebBrowserReadyState.Complete;
            owner.ApplyPageSettings();
            owner.OnProgressChanged(new WebBrowserProgressChangedEventArgs(ProgressMaximum, ProgressMaximum));
            owner.OnDocumentCompleted(new WebBrowserDocumentCompletedEventArgs(ToUri(url)));
        }

        public void TitleChanged() => owner.OnDocumentTitleChanged(EventArgs.Empty);

        public void HistoryChanged()
        {
            bool canGoBack = owner._view?.CanGoBack == true, canGoForward = owner._view?.CanGoForward == true;
            if (canGoBack != owner._canGoBack)
            {
                owner._canGoBack = canGoBack;
                owner.OnCanGoBackChanged(EventArgs.Empty);
            }

            if (canGoForward != owner._canGoForward)
            {
                owner._canGoForward = canGoForward;
                owner.OnCanGoForwardChanged(EventArgs.Empty);
            }
        }

        public bool NewWindow(string url)
        {
            CancelEventArgs e = new();
            owner.OnNewWindow(e);
            if (!e.Cancel)
            {
                OpenOutside(url);
            }

            return false; // the control has no second window
        }

        public void Message(string json) => owner.Dispatch(json);

        public void Alert(string message) => owner.ShowAlert(message);

        public bool Confirm(string message) => owner.ShowConfirm(message);

        public string? Prompt(string message, string defaultText) => message == WebScript.CallMarker
            ? WebScript.Call(owner._objectForScripting, defaultText)
            : owner.ShowPrompt(message, defaultText);
    }
}
