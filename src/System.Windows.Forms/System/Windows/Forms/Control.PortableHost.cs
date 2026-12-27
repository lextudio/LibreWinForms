// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using LibreWinForms.Platform;

namespace System.Windows.Forms;

public partial class Control
{
    // Only at the root of a tree that another UI framework hosts; see LibreControlHosting.
    private ILibreControlHost? _portableHost;

    internal ILibreControlHost? PortableHost => _portableHost;

    internal event EventHandler? PortableHostDeactivated;

    internal void SetPortableHost(ILibreControlHost? host)
    {
        if (host is null)
        {
            NotifyPortableHostDeactivated();
        }

        _portableHost = host;
    }

    internal void NotifyPortableHostDeactivated() => PortableHostDeactivated?.Invoke(this, EventArgs.Empty);

    /// <summary>Whether menus of this window can have the keyboard: the active form, or a hosted tree with the focus.</summary>
    internal virtual bool IsPortableActivationOwner => _portableHost is not null && _portableWindowFocused;

    /// <summary>Whether this control is in a hosted tree or in a menu of one, and so in no window of the platform.</summary>
    internal bool IsInPortableHost
        => GetPortableTopLevelControl() is { PortableHost: not null } or { PortablePopupHost: not null };

    /// <summary>What a menu of <paramref name="source"/> belongs to: the root of a hosted tree, else its form.</summary>
    internal static Control? GetPortableMenuOwner(Control? source)
        => source?.GetPortableTopLevelControl() is { _portableHost: not null } root ? root : source?.FindForm();

    /// <summary>The hosted tree that had the last input, for a menu shown without a source.</summary>
    internal static Control? PortableInputHostRoot
        => s_portablePointerRoot is { _portableHost: not null, IsDisposed: false, Visible: true } root ? root : null;

    internal static Rectangle ConstrainToPortableHost(ILibreControlHost host, Rectangle bounds)
    {
        LibreRectangle area = host.GetWorkArea(new LibreRectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        return area.Width <= 0 || area.Height <= 0
            ? bounds
            : WindowsFormsUtils.ConstrainToBounds(new Rectangle(area.X, area.Y, area.Width, area.Height), bounds);
    }
}
#endif
