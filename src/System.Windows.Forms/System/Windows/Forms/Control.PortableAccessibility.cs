// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
namespace System.Windows.Forms;

public partial class Control
{
    internal AccessibleObject PortableNcAccessibilityObject => NcAccessibilityObject;
}

public abstract partial class TextBoxBase
{
    internal bool IsPortablePassword => PasswordProtect;
}
#endif
