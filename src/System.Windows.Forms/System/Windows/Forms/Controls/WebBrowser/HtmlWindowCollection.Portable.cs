// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Collections;

namespace System.Windows.Forms;

/// <summary>The frames of a window. Outside Windows the frames of a page cannot be reached, and the collection is empty.</summary>
public class HtmlWindowCollection : ICollection
{
    internal HtmlWindowCollection()
    {
    }

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? this[int index] => throw new ArgumentOutOfRangeException(nameof(index));

    [Obsolete(WebBrowser.NoEffect)]
    public HtmlWindow? this[string windowId] => null;

    public int Count => 0;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    void ICollection.CopyTo(Array dest, int index)
    {
    }

    public IEnumerator GetEnumerator() => Array.Empty<HtmlWindow>().GetEnumerator();
}
#endif
