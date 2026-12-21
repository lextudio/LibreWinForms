# Accessibility off Windows

`AccessibleObject` and everything built on it works on macOS and Linux without OLEACC, UI Automation, OLE32 or USER32.

## The objects

- `PortableSystemAccessible` is the managed stand-in for the standard object that OLEACC makes for a window. It answers
  from the control: location, role, state, name, value, children, navigation, selection and the default action.
- The UI Automation calls that only matter with a client on Windows do nothing (`UiaClientsAreListening` is false).
- `VARIANT.Clear` releases its content without OLE32 when the process does not run on Windows.

## The macOS bridge

WinForms windows use the native bridge that WPF windows use, `ProGPU.Backend.CocoaAccessibility`; there is no second one.

```text
NativeWindow.PortableWindowEvents : ICocoaAccessibilitySource   one per native window (a form or a popup)
  -> PortableAccessibilitySource                                accessible objects -> nodes, and the actions back
SilkLibreWindow -> SilkWindowAccessibility                      attach on load, detach on release, pixels -> points
  -> CocoaAccessibility                                         NSAccessibility elements
```

- The tree is read when a client asks. Nothing is created without one.
- Lists, trees and grids publish the rows that are visible.
- Panels without a name are left out, their controls are published in their place.
- A press runs after the call of the client returns, because the handler of a click can open a dialog.
- The text of a password box is never published.
- Notifications come from the events that the controls already raise for Windows clients, and from focus changes.

## Not there yet

- Linux: the objects work, but nothing publishes them to AT-SPI (the same is true of WPF windows).
- Windows: portable windows do not publish to UI Automation.
- `TrackBar`, `DateTimePicker`, `MonthCalendar` and `CheckedListBox` cannot be used off Windows at all, and
  `RichTextBox` needs a renderer with rich text documents.

## Tests

`CanonicalAccessibilityTests` asks every object of every control. `CanonicalAccessibilityBridgeTests` reads and drives the
nodes as the bridge does. A client outside the process, like `tools/CocoaAccessibilityAudit` in LibreWPF, gets no window
contents while the screen is locked.
