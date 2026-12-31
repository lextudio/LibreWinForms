// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // As WM_QUERYENDSESSION and WM_ENDSESSION: the question closes nothing, and the end asks no second time.
    [Fact]
    public void AFormIsAskedBeforeTheSessionEndsAndClosesWhenItDoes()
    {
        _ = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ShowIcon = false };
        List<string> calls = [];
        bool cancel = true;
        form.FormClosing += (_, e) =>
        {
            calls.Add($"closing {e.CloseReason}");
            e.Cancel = cancel;
        };
        form.FormClosed += (_, e) => calls.Add($"closed {e.CloseReason}");
        form.Show();
        MethodInfo send = typeof(Form).GetMethod("SendPortableSessionEnd", BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.False((bool)send.Invoke(form, [false])!);
        cancel = false;
        Assert.True((bool)send.Invoke(form, [false])!);
        Assert.True(form.Visible);
        Assert.Equal(["closing WindowsShutDown", "closing WindowsShutDown"], calls);

        calls.Clear();
        send.Invoke(form, [true]);
        Assert.Equal(["closed WindowsShutDown"], calls);
        Assert.True(form.IsDisposed);
    }
}
