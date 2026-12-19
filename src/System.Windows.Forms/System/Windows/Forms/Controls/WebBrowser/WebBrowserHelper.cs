// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;

namespace System.Windows.Forms;

/// <summary>What <see cref="AxHost"/> shares with the control that once hosted the browser of Windows.</summary>
internal static class WebBrowserHelper
{
    internal static RECT GetClipRect() => new Rectangle(0, 0, 32000, 32000);
}
