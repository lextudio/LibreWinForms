// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    [Fact]
    public void PortableWebBrowserWithoutABrowserStaysEmpty()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        LibreWebBrowsers.Current.Should().BeNull();
        using WebBrowser browser = new();

        browser.Navigate("http://localhost/");
        browser.DocumentText = "<p>text</p>";
        browser.Refresh();
        browser.Stop();

        browser.Url.Should().BeNull();
        browser.Document.Should().BeNull();
        browser.DocumentText.Should().BeEmpty();
        browser.DocumentTitle.Should().BeEmpty();
        browser.DocumentStream.Should().BeNull();
        browser.GoBack().Should().BeFalse();
        browser.ReadyState.Should().Be(WebBrowserReadyState.Uninitialized);
        browser.EncryptionLevel.Should().Be(WebBrowserEncryptionLevel.Unknown);
        browser.Version.Should().Be(new Version(0, 0));
    }

    [Fact]
    public void PortableWebBrowserFollowsTheNavigationsOfItsWebView()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        FakeWebBrowserService service = new();
        using IDisposable registration = LibreWebBrowsers.Register(service);
        using WebBrowser browser = new();
        FakeWebView view = service.Views.Should().ContainSingle().Subject;
        List<string> events = [];
        browser.Navigating += (_, e) =>
        {
            events.Add("navigating " + e.Url.AbsolutePath);
            e.Cancel = e.Url.AbsolutePath == "/refused";
        };
        browser.Navigated += (_, e) => events.Add("navigated " + e.Url.AbsolutePath);
        browser.DocumentCompleted += (_, e) => events.Add("completed " + e.Url.AbsolutePath);
        browser.ProgressChanged += (_, e) => events.Add($"progress {e.CurrentProgress}/{e.MaximumProgress}");
        browser.CanGoBackChanged += (_, _) => events.Add("back " + browser.CanGoBack);
        browser.EncryptionLevelChanged += (_, _) => events.Add("encryption " + browser.EncryptionLevel);
        browser.DocumentTitleChanged += (_, _) => events.Add("title " + browser.DocumentTitle);

        browser.Navigate("https://example.test/a", null, [1, 2], "X: y");
        view.Navigations.Should().ContainSingle().Which.Should().Be(("https://example.test/a", 2, "X: y"));
        browser.Url.Should().Be(new Uri("https://example.test/a"));
        browser.Document.Should().BeNull();

        // An address without a scheme is a host, as Internet Explorer read it.
        browser.Navigate("www.example.test/b");
        browser.Navigate(" localhost:8080/c ");
        browser.Navigate("about:blank");
        browser.Navigate(string.Empty);
        browser.Navigate("www.example.test/login?return=https://other.test/");
        browser.Navigate("HTTPS://example.test/d");
        browser.Navigate("mailto:someone@example.test");
        browser.Navigate(@"C:\docs\a b.html");
        view.Navigations.ConvertAll(static navigation => navigation.Url).Should().Equal(
            "https://example.test/a", "http://www.example.test/b", "http://localhost:8080/c", "about:blank", "about:blank",
            "http://www.example.test/login?return=https://other.test/", "HTTPS://example.test/d", "mailto:someone@example.test",
            "file:///C:/docs/a%20b.html");
        if (!OperatingSystem.IsWindows())
        {
            browser.Navigate("/tmp/help page.html");
            view.Navigations[^1].Url.Should().Be("file:///tmp/help%20page.html");
            view.Navigations.RemoveAt(view.Navigations.Count - 1);
        }

        Action relative = () => browser.Navigate(new Uri("page.html", UriKind.Relative));
        relative.Should().Throw<ArgumentException>();
        view.Navigations.RemoveRange(1, 8);

        view.Client.Navigating("https://example.test/a").Should().BeTrue();
        browser.IsBusy.Should().BeTrue();
        view.Client.Navigated("https://example.test/a");
        browser.ReadyState.Should().Be(WebBrowserReadyState.Interactive);
        HtmlDocument? document = browser.Document;
        document.Should().NotBeNull();
        view.Title = "A";
        view.Client.TitleChanged();
        view.Scripts.Clear();
        view.Client.Completed("https://example.test/a");
        // The settings of the control reach each document; by default nothing of the page's own style is touched.
        view.Scripts.Should().ContainSingle().Which.Should().Contain("__lwf.menu = true; __lwf.scroll(true);").And.NotContain("overflow");
        browser.ScrollBarsEnabled = false;
        view.Scripts.Should().HaveCount(2).And.Contain(script => script.Contains("__lwf.menu = true; __lwf.scroll(false);"));
        browser.ScrollBarsEnabled = true;
        browser.ReadyState.Should().Be(WebBrowserReadyState.Complete);
        browser.IsBusy.Should().BeFalse();
        view.CanGoBack = true;
        view.Client.HistoryChanged();
        view.Client.HistoryChanged();
        events.Should().Equal(
            "navigating /a", "progress 0/10000", "encryption Bit128", "navigated /a", "title A", "progress 10000/10000", "completed /a", "back True");

        // A handler refuses a navigation; with AllowNavigation off, nothing after the first document is asked at all.
        events.Clear();
        view.Client.Navigating("https://example.test/refused").Should().BeFalse();
        browser.AllowNavigation = false;
        view.Client.Navigating("https://example.test/b").Should().BeFalse();
        events.Should().Equal("navigating /refused");
        browser.IsBusy.Should().BeFalse();

        // The next document is another one.
        browser.AllowNavigation = true;
        view.Client.Navigated("http://example.test/b");
        browser.Document.Should().NotBe(document);
        browser.EncryptionLevel.Should().Be(WebBrowserEncryptionLevel.Insecure);

        browser.GoBack().Should().BeTrue();
        browser.GoForward().Should().BeFalse();
        view.Calls.Should().Equal("back");
        view.EngineVersion = "WebKit 21623.1.14.11.9";
        browser.Version.Should().Be(new Version(21623, 1, 14, 11));
        view.EngineVersion = "Engine 7";
        browser.Version.Should().Be(new Version(7, 0));

        browser.DocumentText = "<p>typed</p>";
        view.Html.Should().Be("<p>typed</p>");
        browser.Dispose();
        view.Calls.Should().Equal("back", "dispose");
        browser.Document.Should().BeNull();
    }

    [Fact]
    public void PortableWebBrowserReadsItsDocumentThroughScripts()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        FakeWebBrowserService service = new();
        using IDisposable registration = LibreWebBrowsers.Register(service);
        using WebBrowser browser = new();
        FakeWebView view = service.Views[0];
        view.Client.Navigated("http://example.test/a");
        // What the page would answer: a script gives the JSON of a one-item array.
        view.Answer = script =>
            script.Contains("[(document.title)]") ? "[\"A \\\"title\\\"\"]"
            : script.Contains("[(__lwf.id(document.body))]") ? "[7]"
            : script.Contains("[(__lwf.id(document.getElementById(\"none\")))]") ? "[0]"
            : script.Contains("[(__lwf.el(7).tagName)]") ? "[\"BODY\"]"
            : script.Contains("[(__lwf.el(7).scrollTop)]") ? "[12.6]"
            : script.Contains("[(__lwf.ids(__lwf.el(7).children))]") ? "[[8,9,0]]"
            : script.Contains("[(document.bgColor)]") ? "[\"#102030\"]"
            : script.Contains("[(document.hasFocus())]") ? "[true]"
            : script.Contains("target[name]") && script.Contains("\"add\"") ? "[\"n\",\"5\"]"
            : script.Contains("target[name]") && script.Contains("\"missing\"") ? "[\"m\"]"
            : string.Empty;

        HtmlDocument document = browser.Document!;
        document.Title.Should().Be("A \"title\"");
        HtmlElement body = document.Body!;
        body.TagName.Should().Be("BODY");
        body.ScrollTop.Should().Be(13);
        body.Children.Count.Should().Be(2);
        body.Children[0].Should().NotBe(body.Children[1]);
        body.Should().Be(document.Body);
        document.GetElementById("none").Should().BeNull();
        document.BackColor.ToArgb().Should().Be(Color.FromArgb(0x10, 0x20, 0x30).ToArgb());
        document.Focused.Should().BeTrue();
        document.Domain.Should().BeEmpty("a script that fails gives an empty value");
        document.InvokeScript("add", [2, 3]).Should().Be(5);
        document.InvokeScript("missing").Should().BeNull();

        // A page can change JSON.stringify: an answer of another shape reads as nothing.
        Func<string, string?> answers = view.Answer;
        view.Answer = static script => script.Contains("target[name]") ? "\"[\\\"n\\\",\\\"5\\\"]\""
            : script.Contains("__lwf.ids(") ? "[[\"8\",9.5,{}]]"
            : script.Contains("document.title") ? "\"[\\\"A\\\"]\""
            : "no JSON";
        document.Title.Should().BeEmpty();
        document.Domain.Should().BeEmpty();
        document.All.Count.Should().Be(0);
        document.InvokeScript("add", [2, 3]).Should().BeNull();
        view.Answer = answers;

        // Text goes into a script as a script writes it.
        view.Scripts.Clear();
        body.SetAttribute("title", "a \"b\" </script>\n");
        view.Scripts.Should().ContainSingle().Which.Should()
            .Contain("__lwf.el(7).setAttribute(\"title\", \"a \\u0022b\\u0022 \\u003C/script\\u003E\\n\");");

        // What belongs to an earlier document reads as empty and asks the page nothing.
        view.Client.Navigated("http://example.test/b");
        view.Scripts.Clear();
        document.Title.Should().BeEmpty();
        body.TagName.Should().BeEmpty();
        body.InnerHtml = "x";
        view.Scripts.Should().BeEmpty();
        browser.Document!.Title.Should().Be("A \"title\"");
    }

    [Fact]
    public void PortableWebBrowserCarriesScriptCallsAndEvents()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        FakeWebBrowserService service = new();
        using IDisposable registration = LibreWebBrowsers.Register(service);
        using WebBrowser browser = new();
        FakeWebView view = service.Views[0];
        service.DocumentScript.Should().Contain("window, \"external\"").And.Contain("\"__lwf\"");
        const string marker = "LibreWinForms.window.external";

        // window.external reaches the object for scripting through prompt().
        WebBrowserScriptingTarget target = new();
        browser.ObjectForScripting = target;
        view.Client.Prompt(marker, """["get","twice"]""").Should().Be("""["f"]""");
        view.Client.Prompt(marker, """["call","Twice",["n","21"]]""").Should().Be("""["n","42"]""");
        view.Client.Prompt(marker, """["get","Name"]""").Should().Be("""["s","host"]""");
        view.Client.Prompt(marker, """["set","Name",["s","page"]]""").Should().Be("""["u"]""");
        target.Name.Should().Be("page");
        view.Client.Prompt(marker, """["call","Missing"]""").Should().StartWith("""["e",""");
        browser.ObjectForScripting = null;
        view.Client.Prompt(marker, """["has","Twice"]""").Should().Be("""["b",false]""");

        // An event of the page comes as a message, after the page has gone on.
        view.Client.Navigated("http://example.test/a");
        view.Answer = script => script.Contains("[(__lwf.id(document.getElementById(\"b\")))]") ? "[4]" : string.Empty;
        HtmlElement button = browser.Document!.GetElementById("b")!;
        List<string> seen = [];
        HtmlElementEventHandler handler = (sender, e) =>
            seen.Add($"{e.EventType} {Equals(sender, button)} {e.MouseButtonsPressed} {e.ClientMousePosition} {e.ShiftKeyPressed} {e.KeyPressedCode}");
        view.Scripts.Clear();
        button.Click += handler;
        button.AttachEventHandler("onclick", (_, _) => seen.Add("plain"));
        view.Scripts.Should().HaveCount(2).And.OnlyContain(script => script.Contains("__lwf.on(4, \"click\");"));
        const string message =
            """{"lwf":"event","target":4,"type":"click","alt":false,"ctrl":false,"shift":true,"key":0,"buttons":1,"cx":5,"cy":6,"ox":1,"oy":2,"sx":50,"sy":60,"from":0,"to":0,"message":"","file":"","line":0}""";
        view.Client.Message(message);
        seen.Should().Equal("click True Left {X=5,Y=6} True 0", "plain");

        view.Client.Message("""{"n":1}""");
        view.Client.Message("not JSON");
        view.Client.Message(message.Replace("\"target\":4", "\"target\":5"));
        seen.Should().HaveCount(2);

        // The listeners end with the document.
        view.Client.Navigated("http://example.test/b");
        view.Client.Message(message);
        seen.Should().HaveCount(2);
    }

    [Fact]
    public void PortableWebBrowserWritesScriptsThatEveryCultureAndPageStateCanRun()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        FakeWebBrowserService service = new();
        using IDisposable registration = LibreWebBrowsers.Register(service);
        using WebBrowser browser = new();
        FakeWebView view = service.Views[0];
        view.Client.Navigated("http://example.test/a");
        HtmlDocument document = browser.Document!;
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // A culture that writes the minus sign as U+2212, which no script understands.
            System.Globalization.CultureInfo culture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            culture.NumberFormat.NegativeSign = "\u2212";
            System.Globalization.CultureInfo.CurrentCulture = culture;

            // The page waits for the application when the first handler is added: the listener is asked for again.
            view.Answer = static _ => null;
            document.Click += (_, _) => { };
            view.Answer = static _ => string.Empty;
            document.Click += (_, _) => { };
            document.Window!.History!.Back(2);
            document.Window.ScrollTo(-3, 4);
            document.GetElementFromPoint(new Point(-1, -2));
            view.Scripts.Should().HaveCount(5);
            view.Scripts[0].Should().Contain("__lwf.on(-1, \"click\");");
            view.Scripts[1].Should().Contain("__lwf.on(-1, \"click\");");
            view.Scripts[2].Should().Contain("history.go(-2);");
            view.Scripts[3].Should().Contain("window.scrollTo(-3, 4);");
            view.Scripts[4].Should().Contain("document.elementFromPoint(-1, -2)");
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }

        // Half of a surrogate pair cannot be written into a script: it becomes the replacement character.
        view.Scripts.Clear();
        document.Title = "a\uD800b";
        view.Scripts.Should().ContainSingle().Which.Should().Contain("document.title = \"a\\uFFFDb\";");

        // A relative address is the page's to resolve.
        view.Scripts.Clear();
        document.Window!.Navigate("next.html");
        view.Scripts.Should().ContainSingle().Which.Should().Contain("location.href = \"next.html\";");
        view.Navigations.Should().BeEmpty();

        // A disposed control asks its web view nothing more.
        browser.Dispose();
        view.Scripts.Clear();
        browser.Navigate("http://example.test/later");
        browser.GoBack().Should().BeFalse();
        browser.Url.Should().BeNull();
        document.Title.Should().BeEmpty();
        view.Navigations.Should().BeEmpty();
        view.Scripts.Should().BeEmpty();
        view.Calls.Should().Equal("dispose");
    }

    [Fact]
    public void PortableWebBrowserShowsItsWebViewWhereTheControlIs()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        FakeWebBrowserService service = new();
        using IDisposable registration = LibreWebBrowsers.Register(service);
        using Form form = new() { ClientSize = new Size(400, 300), ShowIcon = false };
        using Panel panel = new() { Bounds = new Rectangle(20, 30, 300, 200) };
        using WebBrowser browser = new() { Bounds = new Rectangle(5, 10, 200, 100) };
        FakeWebView view = service.Views[0];
        panel.Controls.Add(browser);
        form.Controls.Add(panel);
        view.Place.Should().BeNull();

        form.Show();
        view.Place.Should().Be((form.Handle, new Rectangle(25, 40, 200, 100), new Rectangle(25, 40, 200, 100), form.ClientSize));
        panel.Left = 40;
        view.Place.Should().Be((form.Handle, new Rectangle(45, 40, 200, 100), new Rectangle(45, 40, 200, 100), form.ClientSize));
        browser.Size = new Size(120, 80);
        view.Place.Should().Be((form.Handle, new Rectangle(45, 40, 120, 80), new Rectangle(45, 40, 120, 80), form.ClientSize));

        // The containers clip the view, as the windows of Windows clip a child window.
        browser.Bounds = new Rectangle(250, 150, 200, 100);
        view.Place.Should().Be((form.Handle, new Rectangle(290, 180, 200, 100), new Rectangle(290, 180, 50, 50), form.ClientSize));
        browser.Bounds = new Rectangle(-50, -20, 120, 80);
        view.Place.Should().Be((form.Handle, new Rectangle(-10, 10, 120, 80), new Rectangle(40, 30, 70, 60), form.ClientSize));
        browser.Location = new Point(400, 10);
        view.Place.Should().BeNull("nothing of it is inside its container");
        browser.CanSelect.Should().BeTrue("a child window that its container hides can still take the focus");
        browser.Bounds = new Rectangle(5, 10, 120, 80);
        view.Place.Should().NotBeNull();

        panel.Visible = false;
        view.Place.Should().BeNull();
        panel.Visible = true;
        view.Place.Should().NotBeNull();
        panel.Controls.Remove(browser);
        view.Place.Should().BeNull();
    }

    [Fact]
    public void PortableWebBrowserTakesPartInTheFocusOfItsForm()
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        FakeWebBrowserService service = new();
        using IDisposable registration = LibreWebBrowsers.Register(service);
        using Form form = new() { ClientSize = new Size(400, 300), ShowIcon = false };
        using TextBox before = new() { Bounds = new Rectangle(5, 5, 100, 20), TabIndex = 0 };
        using WebBrowser browser = new() { Bounds = new Rectangle(5, 30, 200, 100), TabIndex = 1 };
        using Button after = new() { Bounds = new Rectangle(5, 140, 100, 25), TabIndex = 2 };
        FakeWebView view = service.Views[0];
        browser.CanSelect.Should().BeFalse("its web view is not shown yet");
        form.Controls.AddRange(before, browser, after);
        form.ActiveControl = before;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        browser.CanSelect.Should().BeTrue();
        before.Focused.Should().BeTrue();

        // Tab and Shift+Tab bring the focus to the first and the last element of the page.
        platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Tab);
        browser.Focused.Should().BeTrue();
        view.Focuses.Should().Equal(LibreWebBrowserFocus.Next);

        // Out of the page, forward: the next control takes the focus, and the keyboard goes back to the window.
        view.Client.MoveFocus(forward: true).Should().BeTrue();
        after.Focused.Should().BeTrue();
        view.Releases.Should().Be(1);
        platform.SendInput(LibreInputEventKind.KeyDown, modifiers: LibreInputModifiers.Shift, key: LibreKey.Tab);
        browser.Focused.Should().BeTrue();
        view.Focuses.Should().Equal(LibreWebBrowserFocus.Next, LibreWebBrowserFocus.Previous);
        view.Client.MoveFocus(forward: false).Should().BeTrue();
        before.Focused.Should().BeTrue();

        // A click into the page: the control takes the focus, and the page keeps what was clicked.
        view.HasFocus = true;
        view.Client.GotFocus();
        browser.Focused.Should().BeTrue();
        view.Focuses.Should().HaveCount(2);

        // Code gives the focus back: the page gets its element again.
        after.Focus();
        view.HasFocus.Should().BeFalse();
        browser.Focus().Should().BeTrue();
        view.Focuses[^1].Should().Be(LibreWebBrowserFocus.Programmatic);

        // Scrolled out of sight: Tab still comes to the control, and the page gets the keyboard once it shows.
        after.Focus();
        before.Focus();
        browser.Top = 400;
        view.Place.Should().BeNull();
        int focuses = view.Focuses.Count;
        platform.SendInput(LibreInputEventKind.KeyDown, key: LibreKey.Tab);
        browser.Focused.Should().BeTrue();
        view.Focuses.Should().HaveCount(focuses, "nothing of the view shows yet");
        browser.Top = 30;
        view.Focuses.Should().HaveCount(focuses + 1).And.EndWith(LibreWebBrowserFocus.Next);

        // The only control that takes the focus: the page goes round itself.
        before.Enabled = after.Enabled = false;
        view.Client.MoveFocus(forward: true).Should().BeFalse();
        browser.Focused.Should().BeTrue();
    }

    public sealed class WebBrowserScriptingTarget
    {
        public string Name { get; set; } = "host";

        public int Twice(int value) => value * 2;
    }

    private sealed class FakeWebBrowserService : ILibreWebBrowserService
    {
        public List<FakeWebView> Views { get; } = [];

        public string DocumentScript { get; private set; } = string.Empty;

        public ILibreWebBrowser? Create(ILibreWebBrowserClient client, string documentScript)
        {
            DocumentScript = documentScript;
            FakeWebView view = new(client);
            Views.Add(view);
            return view;
        }
    }

    private sealed class FakeWebView(ILibreWebBrowserClient client) : ILibreWebBrowser
    {
        public ILibreWebBrowserClient Client { get; } = client;

        public List<(string Url, int PostLength, string? Headers)> Navigations { get; } = [];

        public List<string> Calls { get; } = [];

        public List<string> Scripts { get; } = [];

        public Func<string, string?> Answer { get; set; } = static _ => null;

        public (nint Window, Rectangle Bounds, Rectangle Clip, Size Client)? Place { get; private set; }

        public bool HasFocus { get; set; }

        public List<LibreWebBrowserFocus> Focuses { get; } = [];

        public int Releases { get; private set; }

        public string? Html { get; private set; }

        public string? Url { get; private set; }

        public string Title { get; set; } = string.Empty;

        public bool CanGoBack { get; set; }

        public bool CanGoForward { get; set; }

        public string EngineVersion { get; set; } = string.Empty;

        public void Navigate(string url, byte[]? postData, string? headers)
        {
            Url = url;
            Navigations.Add((url, postData?.Length ?? 0, headers));
        }

        public void NavigateToHtml(string html) => Html = html;

        public void Stop() => Calls.Add("stop");

        public void GoBack() => Calls.Add("back");

        public void GoForward() => Calls.Add("forward");

        public void Refresh() => Calls.Add("refresh");

        public string? Evaluate(string script)
        {
            Scripts.Add(script);
            return Answer(script);
        }

        public void Show(nint windowHandle, Rectangle bounds, Rectangle clip, Size client) => Place = (windowHandle, bounds, clip, client);

        public void Hide() => Place = null;

        public void Focus(LibreWebBrowserFocus reason)
        {
            Focuses.Add(reason);
            HasFocus = true;
        }

        public void ReleaseFocus()
        {
            Releases++;
            HasFocus = false;
        }

        public void Dispose() => Calls.Add("dispose");
    }
}
