// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using FluentAssertions;
using OpenAvalon.Desktop;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public sealed class DesktopCharacterSequenceTests
{
    [Theory]
    [InlineData(0x61u, "a", (int)DesktopModifiers.None)]
    [InlineData(0x41u, "A", (int)DesktopModifiers.Shift)]
    [InlineData(0xe9u, "é", (int)DesktopModifiers.Alt)]
    [InlineData(0x20acu, "€", (int)(DesktopModifiers.Control | DesktopModifiers.Alt))]
    [InlineData(0x1f642u, "🙂", (int)DesktopModifiers.None)]
    public void ActualPlainCallbackPreservesCompleteScalarModifiersAndTimestamp(uint scalar, string text, int held)
    {
        DesktopModifiers modifiers = (DesktopModifiers)held;
        DesktopCharacterSequence sequence = new();
        Target target = new();
        sequence.Modified(target, scalar, modifiers, 123);
        target.Events.Should().BeEmpty();
        sequence.Plain(target, scalar);
        sequence.Flush();
        target.Events.Should().ContainSingle().Which.Should().Be(new DesktopCharacter(text, false, modifiers, 123));
    }

    [Theory]
    [InlineData((int)DesktopModifiers.Alt, true)]
    [InlineData((int)(DesktopModifiers.Alt | DesktopModifiers.Shift), true)]
    [InlineData((int)(DesktopModifiers.Control | DesktopModifiers.Alt), false)]
    [InlineData((int)(DesktopModifiers.Super | DesktopModifiers.Alt), false)]
    [InlineData((int)DesktopModifiers.Super, false)]
    [InlineData((int)DesktopModifiers.None, false)]
    public void OnlyUnpairedAltCharactersBecomeSystemText(int held, bool system)
    {
        DesktopModifiers modifiers = (DesktopModifiers)held;
        DesktopCharacterSequence sequence = new();
        Target target = new();
        sequence.Modified(target, 'f', modifiers, 456);
        sequence.Flush();
        sequence.Flush();
        target.Events.Count.Should().Be(system ? 1 : 0);
        if (system)
            target.Events[0].Should().Be(new DesktopCharacter("f", true, modifiers, 456));
    }

    [Fact]
    public void NextCharacterFlushesThePriorOwnerBeforeItsOwnPlainText()
    {
        DesktopCharacterSequence sequence = new();
        List<string> order = [];
        Target first = new(input => order.Add("first:" + input.Text));
        Target second = new(input => order.Add("second:" + input.Text));
        sequence.Modified(first, 'f', DesktopModifiers.Alt, 1);
        sequence.Modified(second, 'x', DesktopModifiers.None, 2);
        sequence.Plain(second, 'x');
        order.Should().Equal("first:f", "second:x");
        first.Events[0].IsAccessKey.Should().BeTrue();
        second.Events[0].IsAccessKey.Should().BeFalse();
    }

    [Fact]
    public void ReentrantDeliveryCannotOverwriteTheNewPendingGeneration()
    {
        DesktopCharacterSequence sequence = new();
        Target nested = new();
        Target first = new(_ => sequence.Modified(nested, 'n', DesktopModifiers.Alt, 3));
        Target second = new();
        sequence.Modified(first, 'f', DesktopModifiers.Alt, 1);
        sequence.Modified(second, 's', DesktopModifiers.Alt, 2);
        sequence.Flush();
        // The nested unpaired callback is completed at the next native event
        // boundary; it must not overwrite or be overwritten by the ready queue.
        sequence.Flush();
        first.Events.Should().ContainSingle();
        second.Events.Should().ContainSingle();
        nested.Events.Should().ContainSingle().Which.Text.Should().Be("n");
    }

    [Fact]
    public void ReentrantPlainPairCannotConsumeTheOuterPlainCharacter()
    {
        DesktopCharacterSequence sequence = new();
        List<string> order = [];
        Target nested = new(input => order.Add("nested:" + input.Text));
        Target first = new(input =>
        {
            order.Add("first:" + input.Text);
            sequence.Modified(nested, 'n', DesktopModifiers.None, 3);
            sequence.Plain(nested, 'n');
        });
        Target second = new(input => order.Add("second:" + input.Text));
        sequence.Modified(first, 'f', DesktopModifiers.Alt, 1);
        sequence.Modified(second, 'x', DesktopModifiers.None, 2);
        order.Should().BeEmpty();
        sequence.Plain(second, 'x');
        sequence.Flush();
        order.Should().Equal("first:f", "second:x", "nested:n");
        second.Events.Should().ContainSingle().Which.IsAccessKey.Should().BeFalse();
        nested.Events.Should().ContainSingle().Which.IsAccessKey.Should().BeFalse();
    }

    [Fact]
    public void ReentrantRetirementCancelsQueuedCharactersOfOnlyThatOwner()
    {
        DesktopCharacterSequence sequence = new();
        Target second = new();
        Target first = new(_ => sequence.Cancel(second));
        sequence.Modified(first, 'f', DesktopModifiers.Alt, 1);
        sequence.Modified(second, 'x', DesktopModifiers.None, 2);
        sequence.Plain(second, 'x');
        sequence.Flush();
        first.Events.Should().ContainSingle();
        second.Events.Should().BeEmpty();
    }

    [Fact]
    public void TargetRetirementAndCancellationDoNotAffectAnotherLiveOwner()
    {
        DesktopCharacterSequence sequence = new();
        Target first = new();
        Target second = new();
        sequence.Modified(first, 'f', DesktopModifiers.Alt, 1);
        first.IsAlive = false;
        sequence.Flush();
        first.Events.Should().BeEmpty();
        sequence.Modified(second, 's', DesktopModifiers.Alt, 2);
        sequence.Cancel(first);
        sequence.Flush();
        second.Events.Should().ContainSingle();
        sequence.Modified(second, 'x', DesktopModifiers.Alt, 3);
        sequence.Cancel(second);
        sequence.Flush();
        second.Events.Should().ContainSingle();
    }

    [Theory]
    [InlineData(0xd800u)]
    [InlineData(0x110000u)]
    public void InvalidScalarIsRejectedBeforeTheValidPendingEventChanges(uint invalid)
    {
        DesktopCharacterSequence sequence = new();
        Target target = new();
        sequence.Modified(target, 'f', DesktopModifiers.Alt, 1);
        Action invalidInput = () => sequence.Modified(target, invalid, DesktopModifiers.None, 2);
        invalidInput.Should().Throw<ArgumentOutOfRangeException>();
        sequence.Flush();
        target.Events.Should().ContainSingle().Which.Text.Should().Be("f");
    }

    [Fact]
    public void MismatchedPlainCallbackCannotConsumeAnotherOwnerOrScalar()
    {
        DesktopCharacterSequence sequence = new();
        Target owner = new();
        Target other = new();
        sequence.Modified(owner, 'f', DesktopModifiers.Alt, 1);
        Action wrongOwner = () => sequence.Plain(other, 'f');
        Action wrongScalar = () => sequence.Plain(owner, 'x');
        wrongOwner.Should().Throw<InvalidOperationException>();
        wrongScalar.Should().Throw<InvalidOperationException>();
        sequence.Plain(owner, 'f');
        owner.Events.Should().ContainSingle().Which.IsAccessKey.Should().BeFalse();
        other.Events.Should().BeEmpty();
    }

    private sealed class Target(Action<DesktopCharacter>? callback = null) : IDesktopCharacterTarget
    {
        public bool IsAlive { get; set; } = true;
        internal List<DesktopCharacter> Events { get; } = [];
        public void Input(in DesktopCharacter input)
        {
            Events.Add(input);
            callback?.Invoke(input);
        }
    }
}
