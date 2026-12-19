// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Windows.Forms;

/// <summary>
///  Once the site of the ActiveX control of a <see cref="WebBrowserBase"/>. LibreWinForms hosts no ActiveX
///  control, so nothing asks for a site: the class stays for derived classes to compile against.
/// </summary>
[Obsolete(WebBrowserBase.NoActiveX)]
public class WebBrowserSiteBase : IDisposable
{
    internal WebBrowserSiteBase(WebBrowserBase host)
    {
        Host = host.OrThrowIfNull();
    }

    internal WebBrowserBase Host { get; }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
    }
}
