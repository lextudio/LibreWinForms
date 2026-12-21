// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using ProGPU.Backend;

namespace LibreWinForms.ProGPU;

/// <summary>
///  Connects what a window tells about itself (its events object is also an <see cref="ICocoaAccessibilitySource"/>) to
///  the AppKit accessibility bridge of ProGPU, the one that WPF windows use. Other systems have no bridge yet.
/// </summary>
internal sealed class SilkWindowAccessibility : ICocoaAccessibilitySource, IDisposable
{
    private readonly NativeWindowHandle _window;
    private readonly ICocoaAccessibilitySource _source;
    private readonly Func<double> _pointScale;
    private bool _disposed;

    private SilkWindowAccessibility(NativeWindowHandle window, ICocoaAccessibilitySource source, Func<double> pointScale)
    {
        _window = window;
        _source = source;
        _pointScale = pointScale;
    }

    /// <param name="pointScale">How many units of the client area there are in one point of the native window.</param>
    internal static SilkWindowAccessibility? TryAttach(NativeWindowHandle window, object events, Func<double> pointScale)
    {
        if (!OperatingSystem.IsMacOS() || events is not ICocoaAccessibilitySource source)
        {
            return null;
        }

        SilkWindowAccessibility accessibility = new(window, source, pointScale);
        if (!CocoaAccessibility.TryAttach(window, accessibility))
        {
            return null;
        }

        source.SetNotificationSink(accessibility.Notify);
        return accessibility;
    }

    private void Notify(string id, CocoaAccessibilityNotification notification)
    {
        if (!_disposed)
        {
            CocoaAccessibility.Notify(_window, id, notification);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _source.SetNotificationSink(null);
        }
        finally
        {
            CocoaAccessibility.Detach(_window);
        }
    }

    public long Revision => _source.Revision;

    public IReadOnlyList<CocoaAccessibilityNode> CreateNodes()
        => _disposed ? [] : ToPoints(_source.CreateNodes(), _pointScale());

    internal static IReadOnlyList<CocoaAccessibilityNode> ToPoints(IReadOnlyList<CocoaAccessibilityNode> nodes, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0 || scale == 1)
        {
            return nodes;
        }

        CocoaAccessibilityNode[] result = new CocoaAccessibilityNode[nodes.Count];
        for (int i = 0; i < result.Length; i++)
        {
            CocoaAccessibilityFrame frame = nodes[i].Frame;
            result[i] = nodes[i] with
            {
                Frame = new(frame.X / scale, frame.Y / scale, frame.Width / scale, frame.Height / scale),
            };
        }

        return result;
    }

    public bool PerformPress(string id) => !_disposed && _source.PerformPress(id);

    public bool TrySetValue(string id, string value) => !_disposed && _source.TrySetValue(id, value);

    public bool TryRequestFocus(string id) => !_disposed && _source.TryRequestFocus(id);

    public bool TryIncrement(string id) => !_disposed && _source.TryIncrement(id);

    public bool TryDecrement(string id) => !_disposed && _source.TryDecrement(id);

    public bool TryBringIntoView(string id) => !_disposed && _source.TryBringIntoView(id);

    public bool TrySetSelected(string id, bool selected) => !_disposed && _source.TrySetSelected(id, selected);

    public bool TrySetExpanded(string id, bool expanded) => !_disposed && _source.TrySetExpanded(id, expanded);
}
