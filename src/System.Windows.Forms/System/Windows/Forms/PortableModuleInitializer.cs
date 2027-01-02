// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Reflection;
using System.Runtime.CompilerServices;

namespace System.Windows.Forms;

internal static class PortableModuleInitializer
{
    /// <summary>
    ///  Registers the platform backend for a program whose language has no module initializer. LibreWPF.Sdk (Visual
    ///  Basic) and LibreWinForms.Sdk (Visual Basic and F#) compile their start-up code into the program as this type,
    ///  and it is called from here, before the program's first Windows Forms object. Others have no such type.
    /// </summary>
#pragma warning disable CA2255 // The program cannot call it.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
    {
        LibreWinForms.Platform.LibreHostWindows.SetFormsDisabler(Application.DisableFormsForHostDialog);

        // The delegate, unlike MethodInfo.Invoke, lets the original exception out.
        Assembly.GetEntryAssembly()?
            .GetType("ProGPU.Wpf.Sdk.ProGpuWpfSdkPortableBootstrapVisualBasic", throwOnError: false)?
            .GetMethod("Initialize", BindingFlags.Public | BindingFlags.Static)?
            .CreateDelegate<Action>()();
    }
}
#endif
