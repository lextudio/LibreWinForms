// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using FluentAssertions;
using LibreWinForms.Platform;
#if LIBREWINFORMS_TEST_NATIVE_EDIT_RUNTIME
using ProGPU.Scene;
#endif
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

public partial class CanonicalLifecycleTests
{
    // Editors lay their text out, and so place their caret, only with the retained text layout.
    [Fact]
    public void PortableInputMethodComposesInTextBox()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        ComposeInEditor("TextBox");
    }

    [Fact]
    public void PortableInputMethodComposesInMaskedTextBox()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        ComposeInEditor("MaskedTextBox");
    }

#if LIBREWINFORMS_TEST_NATIVE_EDIT_RUNTIME
    // The rich text document needs the native runtime; record the editor's paint as its own tests do.
    [Fact]
    public void PortableInputMethodComposesInRichTextBox() => RunRichTextEditor((platform, owner, editor) =>
    {
        editor.Text = "ab";
        editor.Select(2, 0);
        int plain = editor.Record().Commands.Count(static c => c.Type == RenderCommandType.DrawRect);
        plain.Should().Be(1, "only the caret is filled");

        var textInput = (ILibreTextInputEvents)platform.GetWindowEvents(owner);
        textInput.TryGetTextInput(out LibreTextInput input).Should().BeTrue();
        input.Target.Should().BeSameAs(editor);
        input.IsPassword.Should().BeFalse();
        Point origin = owner.PointToClient(editor.PointToScreen(Point.Empty));
        Point end = editor.GetPositionFromCharIndex(2);
        input.CaretX.Should().BeApproximately(origin.X + end.X, 1);

        textInput.SetComposition("ni hao", 6);
        HasComposition(editor).Should().BeTrue();
        List<RenderCommand> commands = [.. editor.Record().Commands];
        commands.FindAll(static c => c.Type == RenderCommandType.DrawGlyphRun).Sum(static c => c.GlyphIndices!.Length)
            .Should().Be(2 + 6, "the composition is drawn after the text");
        // Its background, underline and caret; the editor's own caret is hidden.
        commands.Count(static c => c.Type == RenderCommandType.DrawRect).Should().Be(3);

        textInput.SetComposition(string.Empty, -1);
        HasComposition(editor).Should().BeFalse();
        platform.SendInput(LibreInputEventKind.TextInput, text: "你好");
        editor.Text.Should().Be("ab你好");
    });
#endif

    [Fact]
    public void PortableInputMethodComposesInEditableComboBox()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        ComposeInEditor("ComboBox");
    }

    private void ComposeInEditor(string kind)
    {
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using Control editor = kind switch
        {
            "TextBox" => new TextBox(),
            "MaskedTextBox" => new MaskedTextBox(),
            _ => new ComboBox { DropDownStyle = ComboBoxStyle.DropDown },
        };
        editor.Bounds = new Rectangle(20, 40, 200, 24);
        form.Controls.Add(editor);
        form.ActiveControl = editor;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        PaintPortableFrames(platform, form);

        var textInput = platform.GetWindowEvents(form).Should().BeAssignableTo<ILibreTextInputEvents>().Subject;
        textInput.TryGetTextInput(out LibreTextInput input).Should().BeTrue();
        // The editable ComboBox composes in its edit child.
        var target = input.Target.Should().BeAssignableTo<TextBoxBase>().Subject;
        (ReferenceEquals(target, editor) || target.Parent == editor).Should().BeTrue();
        input.IsPassword.Should().BeFalse();
        // The caret is in window (form client) coordinates, inside the editor that composes.
        Point origin = form.PointToClient(target.PointToScreen(Point.Empty));
        input.CaretX.Should().BeInRange(origin.X, origin.X + target.Width);
        input.CaretY.Should().BeInRange(origin.Y, origin.Y + target.Height);
        input.CaretHeight.Should().BePositive();

        // The retained text layout draws through the real renderer, so read the state rather than the drawn text.
        textInput.SetComposition("ni hao", 6);
        HasComposition(target).Should().BeTrue();
        PaintPortableFrames(platform, form);

        textInput.SetComposition(string.Empty, -1);
        HasComposition(target).Should().BeFalse();
        PaintPortableFrames(platform, form);

        platform.SendInput(LibreInputEventKind.TextInput, text: "你好");
        editor.Text.Should().Be("你好");

        // The final text takes the place of what is selected, and stays to be seen.
        target.Text = "type here";
        target.SelectAll();
        PaintPortableFrames(platform, form);
        textInput.SetComposition("ni", 2);
        PaintPortableFrames(platform, form);
        textInput.SetComposition(string.Empty, -1);
        platform.SendInput(LibreInputEventKind.TextInput, text: "你");
        PaintPortableFrames(platform, form);
        editor.Text.Should().Be("你");
        textInput.TryGetTextInput(out input).Should().BeTrue();
        input.CaretX.Should().BeInRange(origin.X + 2, origin.X + 30);
    }

    [Fact]
    public void PortableInputMethodSeesMaskedPasswordAsPassword()
    {
        if (RunDpiCaseInNewProcess(retainedTextLayout: true)) return;
        HeadlessPlatform platform = UseHeadlessPlatform(autoCloseWindows: false);
        using Form form = new() { ClientSize = new Size(300, 200), ShowIcon = false };
        using MaskedTextBox box = new() { Bounds = new Rectangle(20, 40, 200, 24), PasswordChar = '*' };
        form.Controls.Add(box);
        form.ActiveControl = box;
        form.Show();
        platform.SendInput(LibreInputEventKind.FocusGained);
        PaintPortableFrames(platform, form);

        var textInput = (ILibreTextInputEvents)platform.GetWindowEvents(form);
        textInput.TryGetTextInput(out LibreTextInput input).Should().BeTrue();
        input.IsPassword.Should().BeTrue();
    }

    private static bool HasComposition(TextBoxBase editor)
        => (bool)typeof(TextBoxBase).GetProperty("HasPortableComposition",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(editor)!;

    // The headless window posts its paint; run it so the editors lay out and record their caret.
    private static void PaintPortableFrames(HeadlessPlatform platform, Form form)
    {
        form.Invalidate(invalidateChildren: true);
        for (int i = 0; i < 32; i++)
            platform.PumpOnce();
    }
}
