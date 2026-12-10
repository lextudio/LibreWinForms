# Portable RichTextBox

Outside Windows there is no MsftEdit library, so the portable `RichTextBox` edits a ProGPU rich text document.

## Structure

- The properties and methods in `RichTextBox.cs` are shared by both builds. They send rich edit messages through
  `SendEditMessage`.
- In the portable build `RichTextBox.PortableMessages.cs` answers those messages. The other `RichTextBox.Portable*.cs`
  files hold editing, layout, painting, scrolling and pointer input.
- `System.Windows.Forms` sees the document only as `ILibreRichTextDocument` (`LibreWinForms.Platform`). The platform's
  text renderer creates it when it also implements `ILibreRichTextService`; without that service the control throws
  `PlatformNotSupportedException` when its handle is created.
- `LibreWinForms.ProGPU` implements the service with `ProGPU.RichText` (document, undo, RTF) and
  `ProGPU.RichText.Native` (layout and hit testing in the native paragraph engine).

## Not supported

- OLE objects. Pictures in RTF survive loading and saving but are not drawn.
- IME composition, `DetectUrls` and `LinkClicked`, dragging text, and accessibility text ranges.
- Table layout. The text of a table is shown as paragraphs.
- `Protected` is raised for user edits only, not for changes made by the program.

## Tests

`CanonicalRichTextBoxTests` needs the native runtime, so it is compiled only with
`LibreWinFormsTestNativeEditRuntime=true` (see [word selection](portable-text-word-selection.md)). The ordinary source
lane does not run it. Put the directory of the staged ProGPU native library on the loader path, then run:

```bash
dotnet run --project src/test/integration/LibreWinForms.CanonicalLifecycle.Tests/LibreWinForms.CanonicalLifecycle.Tests.csproj \
  -c Release -p:NetCurrent=net10.0 -p:LibreWinFormsUseProGpuSystemDrawing=true \
  -p:LibreWinFormsReferenceMode=Project -p:LibreWinFormsTestNativeEditRuntime=true \
  -- --filter-method '*RichTextBox*'
```
