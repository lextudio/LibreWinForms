// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace LibreWinForms.Platform;

/// <summary>Stable monitor information used by WinForms screen and DPI logic.</summary>
public readonly record struct LibreMonitor(
    string Id,
    LibreRectangle Bounds,
    LibreRectangle WorkArea,
    double DpiScale,
    bool IsPrimary,
    int BitsPerPixel = 32,
    string? DisplayName = null)
{
    /// <summary>
    ///  Device pixels per native desktop coordinate unit, supplied by the actual
    ///  monitor provider. Null means that coordinate conversion is unavailable.
    ///  This is independent of content DPI and video-mode resolution.
    /// </summary>
    public double? NativeCoordinateScale { get; init; }
}

/// <summary>Converts declared monitor desktop units into the source window coordinate policy.</summary>
public static class LibreMonitorCoordinates
{
    public static LibreMonitor ToManaged(LibreMonitor monitor, LibreWindowCoordinateMode mode)
    {
        double scale = monitor.NativeCoordinateScale
            ?? throw new PlatformNotSupportedException("The monitor provider has not declared its desktop coordinate scale.");
        return monitor with
        {
            Bounds = LibreWindowCoordinates.ToManaged(monitor.Bounds, mode, monitor.DpiScale, scale),
            WorkArea = LibreWindowCoordinates.ToManaged(monitor.WorkArea, mode, monitor.DpiScale, scale)
        };
    }
}

/// <summary>Backend-neutral monitor selection matching the WinForms largest-overlap/nearest behavior.</summary>
public static class LibreMonitorSelection
{
    public static LibreMonitor GetNearest(
        IReadOnlyList<LibreMonitor> monitors,
        LibreRectangle bounds)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        if (monitors.Count == 0)
        {
            throw new InvalidOperationException("The platform monitor inventory is empty.");
        }

        int bestIndex = 0;
        double bestIntersection = IntersectionArea(monitors[0].Bounds, bounds);
        double bestDistance = DistanceSquared(monitors[0].Bounds, bounds);

        for (int index = 1; index < monitors.Count; index++)
        {
            double intersection = IntersectionArea(monitors[index].Bounds, bounds);
            double distance = DistanceSquared(monitors[index].Bounds, bounds);
            if (intersection > bestIntersection
                || (intersection == bestIntersection && intersection == 0 && distance < bestDistance))
            {
                bestIndex = index;
                bestIntersection = intersection;
                bestDistance = distance;
            }
        }

        return monitors[bestIndex];
    }

    private static double IntersectionArea(LibreRectangle left, LibreRectangle right)
    {
        long intersectionWidth = Math.Min((long)left.X + left.Width, (long)right.X + right.Width)
            - Math.Max(left.X, right.X);
        long intersectionHeight = Math.Min((long)left.Y + left.Height, (long)right.Y + right.Height)
            - Math.Max(left.Y, right.Y);
        return intersectionWidth > 0 && intersectionHeight > 0
            ? (double)intersectionWidth * intersectionHeight
            : 0;
    }

    private static double DistanceSquared(LibreRectangle left, LibreRectangle right)
    {
        long horizontal = AxisDistance(left.X, left.Width, right.X, right.Width);
        long vertical = AxisDistance(left.Y, left.Height, right.Y, right.Height);
        return (double)horizontal * horizontal + (double)vertical * vertical;
    }

    private static long AxisDistance(int firstStart, int firstLength, int secondStart, int secondLength)
    {
        long firstEnd = (long)firstStart + Math.Max(0, firstLength);
        long secondEnd = (long)secondStart + Math.Max(0, secondLength);
        if (firstEnd < secondStart)
        {
            return secondStart - firstEnd;
        }

        return secondEnd < firstStart ? firstStart - secondEnd : 0;
    }
}

/// <summary>Finds where a dialog drawn by this platform belongs, in the logical units its window is created with.</summary>
public static class LibreDialogPlacement
{
    /// <summary>
    ///  Returns the rectangle to center the dialog in and the work area it must stay in. The bounds of an
    ///  owner can be device pixels, and those of a monitor are native desktop units: both are converted.
    /// </summary>
    public static (LibreRectangle Anchor, LibreRectangle WorkArea) Resolve(
        ILibreMonitorService monitors,
        ILibreWindow? owner,
        bool centerOnOwner = true)
    {
        ArgumentNullException.ThrowIfNull(monitors);
        LibreMonitor[] logical = [.. monitors.GetMonitors().Select(static monitor => monitor.NativeCoordinateScale is null
            ? monitor
            : LibreMonitorCoordinates.ToManaged(monitor, LibreWindowCoordinateMode.Logical))];
        if (logical.Length == 0)
        {
            throw new InvalidOperationException("The platform monitor inventory is empty.");
        }

        if (owner is null)
        {
            LibreMonitor primary = logical.FirstOrDefault(static item => item.IsPrimary);
            if (string.IsNullOrEmpty(primary.Id)) primary = logical[0];
            return (primary.WorkArea, primary.WorkArea);
        }

        // Device pixels are DpiScale times the logical units, whatever the desktop is measured in.
        LibreRectangle bounds = owner.CoordinateMode == LibreWindowCoordinateMode.DevicePixels
            ? LibreWindowCoordinates.ToNative(owner.Bounds, LibreWindowCoordinateMode.DevicePixels, 1d, owner.DpiScale)
            : owner.Bounds;
        LibreRectangle workArea = LibreMonitorSelection.GetNearest(logical, bounds).WorkArea;
        return (centerOnOwner ? bounds : workArea, workArea);
    }
}

public interface ILibreMonitorService
{
    IReadOnlyList<LibreMonitor> GetMonitors();

    LibreMonitor GetNearest(LibreRectangle bounds);

    /// <summary>
    /// A point inside the screen the platform treats as the current one for a window that opens
    /// without an owner, in the same desktop coordinates as <see cref="GetMonitors"/>. macOS opens
    /// new windows on the screen with focus (<c>NSScreen.main</c>), not where the pointer happens to
    /// be. False leaves the pointer rule in force.
    /// </summary>
    bool TryGetFocusedScreenPosition(out int x, out int y)
    {
        x = y = 0;
        return false;
    }
}
