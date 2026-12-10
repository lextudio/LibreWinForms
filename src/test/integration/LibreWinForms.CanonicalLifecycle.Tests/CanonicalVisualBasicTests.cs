// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Drawing;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows.Forms;
using FluentAssertions;
using Microsoft.VisualBasic;
using Microsoft.VisualBasic.ApplicationServices;
using Microsoft.VisualBasic.Devices;
using Xunit;

namespace LibreWinForms.CanonicalLifecycle.Tests;

// What Visual Basic programs and Microsoft.VisualBasic.Forms use outside Windows.
[UnsupportedOSPlatform("windows")]
public partial class CanonicalLifecycleTests
{
    private static readonly Assembly s_visualBasicForms = typeof(WindowsFormsApplicationBase).Assembly;

    [Fact]
    public void PortableLegacyAutoScaleSizeMeasuresForTheScreen()
    {
        if (RunDpiCaseInNewProcess()) return;
        HeadlessPlatform platform = PrepareFontAutoScalePlatform(2, HighDpiMode.SystemAware);
        using Font font = new(FontFamily.GenericSansSerif, 8.25f);
#pragma warning disable CS0618 // Forms with AutoScaleBaseSize, such as the InputBox of Visual Basic, use it.
        SizeF size = Form.GetAutoScaleSize(font);
#pragma warning restore CS0618
        size.Height.Should().Be((float)Math.Ceiling(font.GetHeight(192f)));
        platform.LastMeasuredDpi.Should().Be(192f);
    }

    [Fact]
    public void PortableExecutablePathIsTheRunningProgram()
        => Application.ExecutablePath.Should().Be(Environment.ProcessPath);

    [Fact]
    public void PortableKeyLocksReadTheKeyboardLights()
    {
        MethodInfo isLedOn = typeof(Control).GetMethod("IsLedOn", BindingFlags.NonPublic | BindingFlags.Static)!;
        string directory = Directory.CreateTempSubdirectory("leds").FullName;
        try
        {
            void Light(string name, string brightness)
            {
                Directory.CreateDirectory(Path.Join(directory, name));
                File.WriteAllText(Path.Join(directory, name, "brightness"), brightness + "\n");
            }

            Light("input3::capslock", "0");
            Light("input7::capslock", "1");
            Light("input3::numlock", "0");
            Directory.CreateDirectory(Path.Join(directory, "input9::scrolllock"));
            bool IsOn(Keys key) => (bool)isLedOn.Invoke(null, [directory, key])!;
            IsOn(Keys.CapsLock).Should().BeTrue("one of the two keyboards shows it");
            IsOn(Keys.NumLock).Should().BeFalse();
            IsOn(Keys.Scroll).Should().BeFalse("a keyboard that went away has no state");
            IsOn(Keys.Insert).Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        Action unlockable = () => Control.IsKeyLocked(Keys.A);
        unlockable.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void PortableVisualBasicMemoryStatus()
    {
        ComputerInfo info = new();
        info.TotalPhysicalMemory.Should().BeGreaterThan(0);
        info.AvailablePhysicalMemory.Should().BeInRange(1, info.TotalPhysicalMemory);
        info.AvailableVirtualMemory.Should().BeInRange(1, info.TotalVirtualMemory);

        MethodInfo parse = s_visualBasicForms.GetType("Microsoft.VisualBasic.CompilerServices.PortableMemoryStatus", throwOnError: true)!
            .GetMethod("ParseMemInfo", BindingFlags.NonPublic | BindingFlags.Static)!;
        string[] lines = ["MemTotal:       16318412 kB", "MemFree:          812340 kB", "MemAvailable:    9876543 kB"];
        parse.Invoke(null, [lines]).Should().Be(9876543UL * 1024);
        parse.Invoke(null, [lines[..2]]).Should().Be(0UL);
    }

    [Fact]
    public void PortableVisualBasicShell()
    {
        string directory = Directory.CreateTempSubdirectory("vb shell ").FullName;
        try
        {
            string program = Path.Join(directory, "a program");
            string output = Path.Join(directory, "out");
            File.WriteAllText(program, "#!/bin/sh\nprintf '%s|' \"$@\" > \"$(dirname \"$0\")/out\"\n");
            Action denied = () => Interaction.Shell($"\"{program}\"", AppWinStyle.Hide, true);
            denied.Should().Throw<IOException>("the file cannot be executed");

            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            Interaction.Shell($"\"{program}\" one \"two  words\"", AppWinStyle.Hide, true).Should().Be(0);
            File.ReadAllText(output).Should().Be("one|two  words|");

            // Without quotation marks the program is the shortest part that names one.
            Interaction.Shell($"{program} three", AppWinStyle.Hide, true).Should().Be(0);
            File.ReadAllText(output).Should().Be("three|");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        int running = Interaction.Shell("/bin/sleep 20", AppWinStyle.Hide, true, 50);
        running.Should().BeGreaterThan(0, "the program outlived the wait");
        using (var process = System.Diagnostics.Process.GetProcessById(running))
        {
            process.Kill();
        }

        foreach (string missing in new[] { "/no/such/program x", "\"/no/such/program\" x" })
        {
            Action start = () => Interaction.Shell(missing);
            start.Should().Throw<FileNotFoundException>();
        }
    }

    [Fact]
    public void PortableVisualBasicSingleInstanceLock()
    {
        MethodInfo tryLock = s_visualBasicForms.GetType("Microsoft.VisualBasic.ApplicationServices.SingleInstanceHelpers", throwOnError: true)!
            .GetMethod("TryLockInstance", BindingFlags.NonPublic | BindingFlags.Static)!;
        string name = Guid.NewGuid().ToString();
        bool TryLock(string instance) => (bool)tryLock.Invoke(null, [instance])!;
        TryLock(name).Should().BeTrue();
        TryLock(name).Should().BeFalse("the first instance still runs");
        File.Delete(Path.Join(Path.GetTempPath(), $"{Environment.UserName}-{name}.lock"));
    }

    [Fact]
    public void PortableVisualBasicApplicationRunsOnOneThread()
    {
        if (RunDpiCaseInNewProcess()) return;
        UseHeadlessPlatform(autoCloseWindows: false);
        VisualBasicApplication application = new();
        application.Run([]);
        application.Events.Should().Equal("splash", "startup", "splash disposed", "main", "activated", "shutdown");
        application.Threads.Should().Equal(Environment.CurrentManagedThreadId);
        application.SplashTime.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(290));
        new User().Name.Should().Be(Environment.UserName);
        new User().IsAuthenticated.Should().BeTrue();
    }

    private sealed class VisualBasicApplication : WindowsFormsApplicationBase
    {
        private readonly System.Diagnostics.Stopwatch _splashTime = new();

        internal List<string> Events { get; } = [];

        internal HashSet<int> Threads { get; } = [];

        internal TimeSpan SplashTime { get; private set; }

        internal VisualBasicApplication()
        {
            MinimumSplashScreenDisplayTime = 300;
            Startup += (_, _) => Add("startup");
            Shutdown += (_, _) => Add("shutdown");
        }

        private void Add(string name)
        {
            Events.Add(name);
            Threads.Add(Environment.CurrentManagedThreadId);
        }

        protected override void OnCreateSplashScreen()
        {
            SplashScreen = new Form { Text = "Splash" };
            SplashScreen.Shown += (_, _) =>
            {
                _splashTime.Start();
                Add("splash");
            };
            SplashScreen.Disposed += (_, _) =>
            {
                SplashTime = _splashTime.Elapsed;
                Add("splash disposed");
            };
        }

        protected override void OnCreateMainForm()
        {
            MainForm = new Form { Text = "Main window" };
            MainForm.Shown += (_, _) =>
            {
                Add("main");
                Interaction.AppActivate("main win");
                Add("activated");
                Action none = () => Interaction.AppActivate("no such window");
                none.Should().Throw<ArgumentException>();
                MainForm.Close();
            };
        }
    }
}
