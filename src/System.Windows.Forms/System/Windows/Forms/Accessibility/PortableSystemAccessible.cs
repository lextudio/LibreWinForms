// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.Drawing;
using System.Globalization;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;

namespace System.Windows.Forms;

/// <summary>
///  What OLEACC answers about a window on Windows (<c>CreateStdAccessibleObject</c>), answered from the control. The
///  accessible objects of the controls ask it for everything that they do not define themselves.
/// </summary>
internal sealed class PortableSystemAccessible
{
    private readonly WeakReference<Control> _control;
    private readonly int _objectId;

    internal PortableSystemAccessible(Control control, int objectId)
    {
        _control = new(control);
        _objectId = objectId;
    }

    internal Control? Control => _control.TryGetTarget(out Control? control) ? control : null;

    private bool IsWindow => _objectId == (int)OBJECT_IDENTIFIER.OBJID_WINDOW;

    internal Rectangle GetLocation(int child)
    {
        if (Control is not { IsHandleCreated: true } control)
        {
            return Rectangle.Empty;
        }

        if (child == 0)
        {
            return IsWindow
                ? control.ParentInternal is { } parent ? parent.RectangleToScreen(control.Bounds) : control.Bounds
                : control.RectangleToScreen(control.ClientRectangle);
        }

        return control switch
        {
            TabControl tabs when child <= tabs.TabCount => tabs.RectangleToScreen(tabs.GetTabRect(child - 1)),
            TrackBar bar when child is >= 1 and <= 3 => bar.RectangleToScreen(bar.GetPortablePartBounds(child)),
            _ => Rectangle.Empty,
        };
    }

    internal AccessibleRole GetRole(int child)
    {
        if (child == 0)
        {
            return IsWindow ? AccessibleRole.Window : Control switch
            {
                CheckBox => AccessibleRole.CheckButton,
                RadioButton => AccessibleRole.RadioButton,
                ButtonBase => AccessibleRole.PushButton,
                TextBoxBase => AccessibleRole.Text,
                ListBox or ListView => AccessibleRole.List,
                TreeView => AccessibleRole.Outline,
                ComboBox => AccessibleRole.ComboBox,
                TabControl => AccessibleRole.PageTabList,
                ProgressBar => AccessibleRole.ProgressBar,
                TrackBar => AccessibleRole.Slider,
                ScrollBar => AccessibleRole.ScrollBar,
                Label => AccessibleRole.StaticText,
                DateTimePicker => AccessibleRole.DropList,
                null => AccessibleRole.None,
                _ => AccessibleRole.Client,
            };
        }

        return Control switch
        {
            ListBox or ListView or ComboBox { DropDownStyle: ComboBoxStyle.Simple } => AccessibleRole.ListItem,
            // 1 is the editor and 2 the button of a combo box.
            ComboBox => child == 2 ? AccessibleRole.PushButton : AccessibleRole.ListItem,
            TabControl => AccessibleRole.PageTab,
            TrackBar => child == 2 ? AccessibleRole.Indicator : AccessibleRole.PushButton,
            ScrollBar => child == 3 ? AccessibleRole.Indicator : AccessibleRole.PushButton,
            _ => AccessibleRole.None,
        };
    }

    internal AccessibleStates GetState(int child)
    {
        if (Control is not { } control)
        {
            return AccessibleStates.None;
        }

        AccessibleStates state = AccessibleStates.None;
        if (!control.Enabled)
        {
            state |= AccessibleStates.Unavailable;
        }

        if (!control.Visible)
        {
            state |= AccessibleStates.Invisible;
        }

        if (child != 0)
        {
            return control is TabControl tabs
                ? state | GetTabState(tabs, child - 1)
                : state;
        }

        if (IsWindow || (control.Enabled && control.CanSelect))
        {
            state |= AccessibleStates.Focusable;
        }

        if (!IsWindow && control.Focused)
        {
            state |= AccessibleStates.Focused;
        }

        return control switch
        {
            TextBoxBase { IsPortablePassword: true } => state | AccessibleStates.Protected,
            TextBoxBase { ReadOnly: true } or Label or ProgressBar => state | AccessibleStates.ReadOnly,
            Button { IsDefault: true } => state | AccessibleStates.Default,
            _ => state,
        };
    }

    private static AccessibleStates GetTabState(TabControl tabs, int index)
    {
        AccessibleStates state = AccessibleStates.Selectable | AccessibleStates.Focusable;
        if (index == tabs.SelectedIndex)
        {
            state |= AccessibleStates.Selected | (tabs.Focused ? AccessibleStates.Focused : AccessibleStates.None);
        }

        return state;
    }

    internal string? GetName(int child) => child != 0 ? null : WindowsFormsUtils.TextWithoutMnemonics(Control?.Text);

    internal string? GetValue(int child) => child != 0 || IsWindow ? null : Control switch
    {
        TextBoxBase { IsPortablePassword: true } => null,
        TextBoxBase or ComboBox or DateTimePicker => Control.Text,
        ProgressBar bar => ToPercent(bar.Value, bar.Minimum, bar.Maximum),
        TrackBar bar => ToPercent(bar.Value, bar.Minimum, bar.Maximum),
        ScrollBar bar => ToPercent(bar.Value, bar.Minimum, Math.Max(bar.Minimum, bar.Maximum - bar.LargeChange + 1)),
        _ => null,
    };

    private static string ToPercent(int value, int minimum, int maximum)
        => (maximum <= minimum ? 0 : (int)Math.Clamp(((long)value - minimum) * 100 / ((long)maximum - minimum), 0, 100))
            .ToString(CultureInfo.InvariantCulture);

    internal void SetValue(int child, string? value)
    {
        if (child == 0 && !IsWindow && Control is { Enabled: true } control
            && control is TextBoxBase { ReadOnly: false } or ComboBox { DropDownStyle: not ComboBoxStyle.DropDownList })
        {
            control.Text = value ?? string.Empty;
        }
    }

    internal string? GetDefaultAction(int child) => Control switch
    {
        ButtonBase when child == 0 => SR.AccessibleActionPress,
        ListBox or ListView when child != 0 => SR.AccessibleActionDoubleClick,
        _ => null,
    };

    internal int ChildCount => Control is not { } control ? 0 : IsWindow ? 1 : control.Controls.Count;

    /// <summary>The window is the parent of its client area, and the client area of the parent that of the window.</summary>
    internal AccessibleObject? Parent => Control is not { } control
        ? null
        : IsWindow ? control.ParentInternal?.AccessibilityObject : control.PortableNcAccessibilityObject;

    /// <summary>The child control with the focus, or <paramref name="self"/>.</summary>
    internal AccessibleObject? GetFocused(AccessibleObject self)
    {
        if (Control is not { } control)
        {
            return null;
        }

        if (control.Focused)
        {
            return IsWindow ? control.AccessibilityObject : self;
        }

        foreach (Control child in control.Controls)
        {
            if (child.ContainsFocus)
            {
                return child.AccessibilityObject.GetFocused() ?? child.AccessibilityObject;
            }
        }

        return null;
    }

    /// <summary>The child control at a point of the screen, <paramref name="self"/>, or null when it is outside.</summary>
    internal AccessibleObject? HitTest(AccessibleObject self, int x, int y)
    {
        if (Control is not { IsHandleCreated: true } control || !GetLocation(child: 0).Contains(x, y))
        {
            return null;
        }

        Control? child = IsWindow
            ? null
            : control.GetChildAtPoint(control.PointToClient(new Point(x, y)), GetChildAtPointSkip.Invisible);
        return child is null ? self : child.AccessibilityObject;
    }

    internal AccessibleObject? Navigate(AccessibleNavigation direction)
        => IsWindow && direction is AccessibleNavigation.FirstChild or AccessibleNavigation.LastChild
            ? Control?.AccessibilityObject
            : null;

    internal void Select(AccessibleSelection flags, int child)
    {
        if (Control is not { Enabled: true } control)
        {
            return;
        }

        if ((flags & AccessibleSelection.TakeFocus) != 0)
        {
            control.Focus();
        }

        int index = child - 1;
        switch (control)
        {
            case ListBox list when index >= 0 && index < list.Items.Count && list.SelectionMode != SelectionMode.None:
                if ((flags & AccessibleSelection.TakeSelection) != 0)
                {
                    if (list.SelectionMode != SelectionMode.One)
                    {
                        list.ClearSelected();
                    }

                    list.SelectedIndex = index;
                }
                else if ((flags & (AccessibleSelection.AddSelection | AccessibleSelection.RemoveSelection)) != 0)
                {
                    list.SetSelected(index, (flags & AccessibleSelection.AddSelection) != 0);
                }

                break;
            case ListView list when index >= 0 && index < list.Items.Count:
                ListViewItem item = list.Items[index];
                if ((flags & AccessibleSelection.TakeSelection) != 0)
                {
                    list.SelectedIndices.Clear();
                    item.Selected = true;
                }
                else if ((flags & (AccessibleSelection.AddSelection | AccessibleSelection.RemoveSelection)) != 0)
                {
                    item.Selected = (flags & AccessibleSelection.AddSelection) != 0;
                }

                if ((flags & AccessibleSelection.TakeFocus) != 0)
                {
                    item.Focused = true;
                }

                break;
            case TabControl tabs when index >= 0 && index < tabs.TabCount
                && (flags & AccessibleSelection.TakeSelection) != 0:
                tabs.SelectedIndex = index;
                break;
        }
    }

    internal bool DoDefaultAction(int child)
    {
        switch (Control)
        {
            case { Enabled: false } or null:
                return false;
            case TabControl tabs when child > 0 && child <= tabs.TabCount:
                tabs.SelectedIndex = child - 1;
                return true;
            case TrackBar bar when child is 1 or 3:
                bar.PagePortable(first: child == 1);
                return true;
            case ScrollBar bar when child is 1 or 2 or 4 or 5:
                int change = child is 1 or 5 ? bar.SmallChange : bar.LargeChange;
                bar.Value = Step(bar.Value, child < 3 ? -change : change, bar.Minimum,
                    Math.Max(bar.Minimum, bar.Maximum - bar.LargeChange + 1));
                return true;
            default:
                return false;
        }

        static int Step(int value, int change, int minimum, int maximum)
            => (int)Math.Clamp((long)value + change, minimum, maximum);
    }
}

/// <summary>
///  The members of <c>AccessibleObjectExtensions</c> for <see cref="PortableSystemAccessible"/>, so that the accessible
///  objects are written once for both.
/// </summary>
internal static unsafe class PortableSystemAccessibleExtensions
{
    /// <summary>There is no COM object behind it, and the callers have a default for that.</summary>
    public static ComScope<IAccessible> TryGetIAccessible(this PortableSystemAccessible? system, out HRESULT result)
    {
        result = HRESULT.E_NOINTERFACE;
        return default;
    }

    private static BSTR ToBstr(string? text) => text is null ? default : new(text);

    private static int ToId(VARIANT child) => child.vt is VARENUM.VT_I4 or VARENUM.VT_INT ? child.data.intVal : 0;

    public static Rectangle TryGetLocation(this PortableSystemAccessible? system, int child)
        => system?.GetLocation(child) ?? Rectangle.Empty;

    public static Rectangle TryGetLocation(this PortableSystemAccessible? system, VARIANT child)
        => system.TryGetLocation(ToId(child));

    public static BSTR TryGetDefaultAction(this PortableSystemAccessible? system, int child)
        => ToBstr(system?.GetDefaultAction(child));

    public static BSTR TryGetDefaultAction(this PortableSystemAccessible? system, VARIANT child)
        => system.TryGetDefaultAction(ToId(child));

    public static void TryDoDefaultAction(this PortableSystemAccessible? system, int child)
        => system?.DoDefaultAction(child);

    public static BSTR TryGetDescription(this PortableSystemAccessible? system, int child) => default;

    public static BSTR TryGetDescription(this PortableSystemAccessible? system, VARIANT child) => default;

    public static BSTR TryGetHelp(this PortableSystemAccessible? system, int child) => default;

    public static BSTR TryGetHelp(this PortableSystemAccessible? system, VARIANT child) => default;

    public static BSTR TryGetKeyboardShortcut(this PortableSystemAccessible? system, int child) => default;

    public static BSTR TryGetKeyboardShortcut(this PortableSystemAccessible? system, VARIANT child) => default;

    public static BSTR TryGetName(this PortableSystemAccessible? system, int child) => ToBstr(system?.GetName(child));

    public static BSTR TryGetName(this PortableSystemAccessible? system, VARIANT child) => system.TryGetName(ToId(child));

    // The name of a window cannot be set on Windows either.
    public static void TrySetName(this PortableSystemAccessible? system, VARIANT child, BSTR name)
    {
    }

    public static AccessibleRole TryGetRole(this PortableSystemAccessible? system, int child)
        => system?.GetRole(child) ?? AccessibleRole.None;

    public static AccessibleRole TryGetRole(this PortableSystemAccessible? system, VARIANT child)
        => system.TryGetRole(ToId(child));

    public static AccessibleStates TryGetState(this PortableSystemAccessible? system, int child)
        => system?.GetState(child) ?? AccessibleStates.None;

    public static AccessibleStates TryGetState(this PortableSystemAccessible? system, VARIANT child)
        => system.TryGetState(ToId(child));

    public static BSTR TryGetValue(this PortableSystemAccessible? system, VARIANT child)
        => ToBstr(system?.GetValue(ToId(child)));

    public static void TrySetValue(this PortableSystemAccessible? system, VARIANT child, BSTR value)
        => system?.SetValue(ToId(child), value.ToString());

    public static (int topic, BSTR helpFile) TryGetHelpTopic(this PortableSystemAccessible? system, VARIANT child)
        => (0, default);

    public static void TrySelect(this PortableSystemAccessible? system, AccessibleSelection flags, int child)
        => system?.Select(flags, child);

    public static int TryGetChildCount(this PortableSystemAccessible? system) => system?.ChildCount ?? 0;
}
#endif
