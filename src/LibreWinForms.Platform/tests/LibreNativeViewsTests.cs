// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions;
using Xunit;

namespace LibreWinForms.Platform.Tests;

public class LibreNativeViewsTests
{
    private sealed class Window(nint host) : ILibreNativeViewWindow
    {
        public nint NativeViewHost { get; set; } = host;
    }

    [Fact]
    public void TryGetHost_FindsTheHostOfATopLevelWindowOnly()
    {
        ManagedLibreHandleRegistry handles = new();
        Window window = new(42);
        LibreHandle handle = handles.Allocate(window, LibreHandleKind.Window);
        LibreHandle control = handles.Allocate(new Window(7), LibreHandleKind.LogicalControl);
        LibreHandle plain = handles.Allocate(new object(), LibreHandleKind.Window);

        LibreNativeViews.TryGetHost(handles, handle.Value, out nint host).Should().BeTrue();
        host.Should().Be(42);
        LibreNativeViews.TryGetHost(handles, control.Value, out _).Should().BeFalse();
        LibreNativeViews.TryGetHost(handles, plain.Value, out _).Should().BeFalse();
        LibreNativeViews.TryGetHost(handles, 0, out _).Should().BeFalse();

        // A window that is gone has no host any more.
        window.NativeViewHost = 0;
        LibreNativeViews.TryGetHost(handles, handle.Value, out host).Should().BeFalse();
        host.Should().Be(0);
    }
}
