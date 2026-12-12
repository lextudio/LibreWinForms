#!/usr/bin/env python3
"""Build and start a C#, a Visual Basic and an F# program on an already-produced LibreWinForms.Sdk.

The programs contain no start-up call for LibreWinForms: the SDK has to register the platform backend for each
language. Each one opens a window, prints when it is shown and closes itself. Needs a display, a .NET 11 SDK and
restore feeds that the caller selects; builds no source. Prints one line per check.
"""

import argparse
import os
from pathlib import Path
import signal
import subprocess
import sys
import tempfile
from xml.sax.saxutils import quoteattr

SHOWN = "LANGUAGE-SMOKE-SHOWN"
# The bootstrap reads the command line, on every platform, and refuses this one.
BAD_OPTION = "--libre-native-modal-sessions=bad"
BAD_OPTION_ERROR = "Use --libre-native-modal-sessions exactly once"

CSHARP = """using System;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

class MainForm : Form
{
    public MainForm()
    {
        Text = "C#";
        Controls.Add(new Button { Text = "Button", Dock = DockStyle.Top });
        Shown += (_, _) => { Console.WriteLine("LANGUAGE-SMOKE-SHOWN"); BeginInvoke(Close); };
    }
}
"""

VISUAL_BASIC_FORM = """Imports System
Imports System.Windows.Forms

Public Class MainForm
    Inherits Form

    Public Sub New()
        Text = "Visual Basic"
        Controls.Add(New Button With {.Text = "Button", .Dock = DockStyle.Top})
    End Sub

    Protected Overrides Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        Console.WriteLine("LANGUAGE-SMOKE-SHOWN")
        BeginInvoke(New Action(AddressOf Close))
    End Sub
End Class
"""

VISUAL_BASIC_MAIN = """Imports System
Imports System.Windows.Forms

Module Program
    <STAThread>
    Sub Main(args As String())
        ' The optional early start, which must not collide with the automatic one.
        If Array.IndexOf(args, "ensure") >= 0 Then
            Global.ProGPU.Wpf.Sdk.ProGpuWpfSdkPortableBootstrapVisualBasic.Initialize()
        End If
        Application.Run(New MainForm())
    End Sub
End Module
"""

# What the Visual Basic template's My Project/Application.Designer.vb contains.
VISUAL_BASIC_FRAMEWORK = """Namespace My
    Partial Friend Class MyApplication
        Public Sub New()
            MyBase.New(Global.Microsoft.VisualBasic.ApplicationServices.AuthenticationMode.Windows)
            Me.IsSingleInstance = False
            Me.EnableVisualStyles = True
            Me.SaveMySettingsOnExit = True
            Me.ShutdownStyle = Global.Microsoft.VisualBasic.ApplicationServices.ShutdownMode.AfterMainFormCloses
        End Sub

        Protected Overrides Sub OnCreateMainForm()
            Me.MainForm = Global.Smoke.MainForm
        End Sub
    End Class
End Namespace
"""

FSHARP = """module Smoke.Program

open System
open System.Windows.Forms

type MainForm() as this =
    inherit Form()

    do
        this.Text <- "F#"
        this.Controls.Add(new Button(Text = "Button", Dock = DockStyle.Top))

    override this.OnShown(e) =
        base.OnShown(e)
        Console.WriteLine("LANGUAGE-SMOKE-SHOWN")
        this.BeginInvoke(Action(this.Close)) |> ignore

[<EntryPoint; STAThread>]
let main args =
    // The optional early start, which must not collide with the automatic one.
    if Array.contains "ensure" args then
        ProGpu.Wpf.Sdk.PortableBootstrap.ensure ()
        ProGpu.Wpf.Sdk.PortableBootstrap.ensure ()
    Application.Run(new MainForm())
    0
"""

LIBRARY_VISUAL_BASIC = """Public Class LibraryControl
    Inherits Global.System.Windows.Forms.UserControl
End Class
"""
LIBRARY_FSHARP = """namespace Smoke

type LibraryControl() =
    inherit System.Windows.Forms.UserControl()
"""

# name: (extension, extra properties, sources in compile order, argument lists to start with; empty: a library)
CASES = {
    "csharp": (".csproj", {}, {"Program.cs": CSHARP}, [[]]),
    "visual-basic": (".vbproj", {}, {"MainForm.vb": VISUAL_BASIC_FORM, "Program.vb": VISUAL_BASIC_MAIN},
                     [[], ["ensure"]]),
    "visual-basic-application-framework": (
        ".vbproj", {"MyType": "WindowsForms", "StartupObject": "Sub Main"},
        {"MainForm.vb": VISUAL_BASIC_FORM, "Application.Designer.vb": VISUAL_BASIC_FRAMEWORK}, [[]]),
    "fsharp": (".fsproj", {}, {"Program.fs": FSHARP}, [[], ["ensure"]]),
    "visual-basic-library": (".vbproj", {"OutputType": "Library"}, {"Library.vb": LIBRARY_VISUAL_BASIC}, []),
    "fsharp-library": (".fsproj", {"OutputType": "Library"}, {"Library.fs": LIBRARY_FSHARP}, []),
}


def run(command, cwd, environment, seconds):
    """Returns the exit code (None: the time is up, and the process tree was ended) and the output."""
    process = subprocess.Popen(command, cwd=cwd, env=environment, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                               text=True, encoding="utf-8", errors="replace", start_new_session=os.name == "posix")
    try:
        output, _ = process.communicate(timeout=seconds)
        return process.returncode, output
    except subprocess.TimeoutExpired:
        if os.name == "posix":
            os.killpg(process.pid, signal.SIGKILL)
        else:
            subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], check=False, capture_output=True)
        output, _ = process.communicate()
        return None, f"{output}\nEnded after {seconds} seconds."


def write_project(directory, sdk_version, extension, properties, sources):
    directory.mkdir()
    group = {"OutputType": "WinExe", "TargetFramework": "net11.0", "RootNamespace": "Smoke",
             "UseWindowsForms": "true", **properties}
    compile_items = "".join(f'    <Compile Include="{name}" />\n' for name in sources) if extension == ".fsproj" else ""
    project = directory / ("Smoke" + extension)
    project.write_text(f"<Project Sdk={quoteattr('LibreWinForms.Sdk/' + sdk_version)}>\n  <PropertyGroup>\n"
                       + "".join(f"    <{key}>{value}</{key}>\n" for key, value in group.items())
                       + f"  </PropertyGroup>\n  <ItemGroup>\n{compile_items}  </ItemGroup>\n</Project>\n",
                       encoding="utf-8")
    for name, text in sources.items():
        (directory / name).write_text(text, encoding="utf-8")
    return project


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sdk-version", required=True)
    parser.add_argument("--source", action="append", required=True, help="NuGet feed; repeatable, in this order")
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--packages", type=Path, help="Package folder to use instead of a temporary one")
    parser.add_argument("--case", action="append", choices=CASES, help="Only this case; repeatable")
    parser.add_argument("--start-seconds", type=int, default=60)
    args = parser.parse_args()

    failures = []

    def report(name, passed, output):
        print(f"{'PASS' if passed else 'FAIL'} {name}", flush=True)
        if not passed:
            print(output, flush=True)
            failures.append(name)

    with tempfile.TemporaryDirectory(prefix="librewinforms-sdk-language.") as temporary:
        scratch = Path(temporary)
        feeds = "".join(f'    <add key="Smoke{index}" value={quoteattr(feed)} />\n' for index, feed in enumerate(args.source))
        # LibreWinForms.ProGPU depends on TextCore, which only the synced lextudio feed has.
        lextudio = Path(__file__).resolve().parents[1] / "eng" / "lextudio-feed"
        if lextudio.is_dir():
            feeds += f'    <add key="lextudio-local" value={quoteattr(str(lextudio))} />\n'
        (scratch / "NuGet.config").write_text(
            f"<configuration>\n  <packageSources>\n    <clear />\n{feeds}  </packageSources>\n</configuration>\n",
            encoding="utf-8")
        environment = {**os.environ, "NUGET_PACKAGES": str((args.packages or scratch / "packages").resolve()),
                       "DOTNET_CLI_UI_LANGUAGE": "en-US", "MSBUILDDISABLENODEREUSE": "1"}
        for name in args.case or CASES:
            extension, properties, sources, starts = CASES[name]
            project = write_project(scratch / name, args.sdk_version, extension, properties, sources)
            code, output = run([args.dotnet, "build", str(project), "--nologo", "--disable-build-servers"],
                               project.parent, environment, 600)
            report(f"{name}: build", code == 0, output)
            if code != 0:
                continue
            program = [args.dotnet, str(project.parent / "bin/Debug/net11.0/Smoke.dll")]
            for arguments in starts:
                code, output = run(program + arguments, project.parent, environment, args.start_seconds)
                report(" ".join([f"{name}: start", *arguments]), code == 0 and SHOWN in output, output)
            if starts:
                code, output = run(program + [BAD_OPTION], project.parent, environment, args.start_seconds)
                report(f"{name}: refuses a wrong start-up option",
                       code not in (0, None) and BAD_OPTION_ERROR in output and SHOWN not in output, output)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
