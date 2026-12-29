// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using OpenAvalon.Desktop;
using ProGPU.Backend;
using Xunit;

namespace LibreWinForms.ProGPU.Tests;

public sealed class SessionEndQueryTests
{
    [Fact]
    public async Task LogoutIsHeldOnlyWhileAQuestionIsOpenOrAfterARefusal()
    {
        List<string> calls = [];
        Action<ApplicationQuitAnswer>? answer = null;
        ApplicationQuitAnswer? atOnce = ApplicationQuitAnswer.Accepted;
        SessionEndQuery query = new(
            answered =>
            {
                answer = answered;
                if (atOnce is { } known)
                {
                    answered(known);
                }

                return true;
            },
            () => { calls.Add("inhibit"); return Task.FromResult("handle"); },
            handle => { calls.Add("release"); return Task.CompletedTask; },
            () => { calls.Add("respond"); return Task.CompletedTask; });

        // Nothing unsaved: the desktop never sees a held logout.
        await query.AskAsync();
        Assert.Equal(["inhibit", "release", "respond"], calls);

        // An open question: held when the desktop looks, given back when the program ends.
        calls.Clear();
        atOnce = null;
        Task asking = query.AskAsync();
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        Assert.Equal(["inhibit", "respond"], calls);
        answer!(ApplicationQuitAnswer.Accepted);
        await asking.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(["inhibit", "respond", "release"], calls);

        // A refusal: held until the desktop says that the session goes on.
        calls.Clear();
        atOnce = ApplicationQuitAnswer.Refused;
        asking = query.AskAsync();
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        Assert.Equal(["inhibit", "respond"], calls);
        query.OnStateChanged(SessionEndQuery.Running);
        await asking.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(["inhibit", "respond", "release"], calls);
    }

    [Fact]
    public async Task AProgramThatAnswersItselfClosesOnlyWhenTheSessionEnds()
    {
        List<string> calls = [];
        bool? mayEnd = true;
        SessionEndQuery query = new(
            answered =>
            {
                calls.Add("close");
                answered(ApplicationQuitAnswer.Accepted);
                return true;
            },
            () => { calls.Add("inhibit"); return Task.FromResult("handle"); },
            handle => { calls.Add("release"); return Task.CompletedTask; },
            () => { calls.Add("respond"); return Task.CompletedTask; },
            answered => { answered(mayEnd); return true; });

        // The user calls the logout off, and the next one goes on.
        await query.AskAsync();
        query.OnStateChanged(SessionEndQuery.Running);
        Assert.Equal(["inhibit", "release", "respond"], calls);
        calls.Clear();
        await query.AskAsync();
        query.OnStateChanged(SessionEndQuery.Ending);
        Assert.Equal(["inhibit", "release", "respond", "close"], calls);

        // Something is unsaved: held until the session goes on, and nothing is closed.
        calls.Clear();
        mayEnd = false;
        Task asking = query.AskAsync();
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        Assert.Equal(["inhibit", "respond"], calls);
        query.OnStateChanged(SessionEndQuery.Running);
        await asking.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        Assert.Equal(["inhibit", "respond", "release"], calls);

        // No opinion: the windows are asked at once, and not again at the end.
        calls.Clear();
        mayEnd = null;
        await query.AskAsync();
        query.OnStateChanged(SessionEndQuery.Ending);
        Assert.Equal(["inhibit", "close", "release", "respond"], calls);
    }

    [Fact]
    public void TheDesktopFileOfTheProgramIsFoundInLowerCaseToo()
    {
        string folder = Directory.CreateTempSubdirectory("openavalon-desktop-file-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "applications"));
            Assert.Null(DesktopSessionEnd.FindDesktopFileId("sample", [folder]));

            File.WriteAllText(Path.Combine(folder, "applications", "sample.desktop"), "[Desktop Entry]");
            Assert.Equal("sample", DesktopSessionEnd.FindDesktopFileId("Sample", ["/nowhere", folder]), ignoreCase: true);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
