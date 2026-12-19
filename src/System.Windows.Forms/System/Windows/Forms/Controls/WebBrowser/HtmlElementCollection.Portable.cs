// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Collections;

namespace System.Windows.Forms;

/// <summary>Elements of a page, outside Windows: as they were when the collection was read.</summary>
public sealed class HtmlElementCollection : ICollection
{
    private readonly WebBrowser _browser;
    private readonly int _generation;
    private readonly List<HtmlElement> _elements;

    internal HtmlElementCollection(WebBrowser browser, int generation, List<HtmlElement> elements)
    {
        _browser = browser;
        _generation = generation;
        _elements = elements;
    }

    public HtmlElement? this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            return _elements[index];
        }
    }

    /// <summary>The first element with the id or, failing that, the name.</summary>
    public HtmlElement? this[string elementId] => Find("id", elementId) ?? Find("name", elementId);

    public HtmlElementCollection GetElementsByName(string name)
    {
        List<HtmlElement> named = [];
        foreach (HtmlElement element in _elements)
        {
            if (element.GetAttribute("name") == name)
            {
                named.Add(element);
            }
        }

        return new HtmlElementCollection(_browser, _generation, named);
    }

    public int Count => _elements.Count;

    bool ICollection.IsSynchronized => false;

    object ICollection.SyncRoot => this;

    void ICollection.CopyTo(Array dest, int index) => ((ICollection)_elements).CopyTo(dest, index);

    public IEnumerator GetEnumerator() => _elements.ToArray().GetEnumerator();

    private HtmlElement? Find(string attribute, string value)
    {
        foreach (HtmlElement element in _elements)
        {
            if (element.GetAttribute(attribute) == value)
            {
                return element;
            }
        }

        return null;
    }
}
#endif
