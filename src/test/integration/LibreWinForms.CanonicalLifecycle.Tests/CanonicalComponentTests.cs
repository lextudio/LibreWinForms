// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    /// <summary>
    ///  Every component that is no control, so also each one for the tray of the designer, can be created and disposed.
    /// </summary>
    [Fact]
    public void ComponentsAreCreatedWithoutNativeCalls()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        List<string> failures = [];
        int created = 0;

        // The obsolete ones are what .NET removed; they do not run in Microsoft's library either.
        foreach (Type type in typeof(Control).Assembly.GetExportedTypes()
            .Where(t => typeof(IComponent).IsAssignableFrom(t) && !typeof(Control).IsAssignableFrom(t)
                && !t.IsAbstract && !t.ContainsGenericParameters && t.GetCustomAttribute<ObsoleteAttribute>() is null
                && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            try
            {
                ((IComponent)Activator.CreateInstance(type)!).Dispose();
                created++;
            }
            catch (Exception exception)
            {
                Exception cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
                failures.Add($"{type.Name}: {cause.GetBaseException().GetType().Name}: {cause.GetBaseException().Message}");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(created > 10);
    }

    [Fact]
    public void NotifyIconKeepsItsPropertiesWithoutATray()
    {
        UseHeadlessPlatform(autoCloseWindows: false);
        Icon icon = SystemIcons.Application;
        using ContextMenuStrip menu = new();
        using NotifyIcon notifyIcon = new() { Icon = icon, Text = "Text", ContextMenuStrip = menu, Visible = true };
        notifyIcon.ShowBalloonTip(1000, "Title", "Text", ToolTipIcon.Info);
        notifyIcon.Text = "Other";

        Assert.True(notifyIcon.Visible);
        Assert.Same(icon, notifyIcon.Icon);
        Assert.Equal("Other", notifyIcon.Text);
        notifyIcon.Visible = false;
    }
}
