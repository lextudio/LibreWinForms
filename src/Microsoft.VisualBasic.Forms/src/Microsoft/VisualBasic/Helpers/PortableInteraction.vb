' Licensed to the .NET Foundation under one or more agreements.
' The .NET Foundation licenses this file to you under the MIT license.

Imports System.ComponentModel
Imports System.Windows.Forms
Imports Microsoft.VisualBasic.CompilerServices

Imports VbUtils = Microsoft.VisualBasic.CompilerServices.ExceptionUtils

Namespace Microsoft.VisualBasic

    ''' <summary>
    '''  Shell and AppActivate where there is no Win32.
    ''' </summary>
    Friend Module PortableInteraction

        ' The same number on Linux and on Apple's systems.
        Private Const EACCES As Integer = 13

        ''' <summary>
        '''  Activates a window of this application. No other program's windows can be reached without Win32.
        ''' </summary>
        Friend Sub AppActivateByProcessId(processId As Integer)
            If processId = Environment.ProcessId Then
                If Activate(Function(text As String) True) Then
                    Return
                End If
            ElseIf ProcessExists(processId) Then
                Throw New PlatformNotSupportedException("AppActivate can activate only windows of the calling application on this platform.")
            End If

            Throw New ArgumentException(VbUtils.GetResourceString(SR.ProcessNotFound, CStr(processId)))
        End Sub

        ''' <summary>
        '''  Prefers the whole title, then its beginning, then its end, as on Windows.
        ''' </summary>
        Friend Sub AppActivateByTitle(title As String)
            If Not (Activate(Function(text As String) String.Equals(text, title, StringComparison.OrdinalIgnoreCase)) OrElse
                    Activate(Function(text As String) text.StartsWith(title, StringComparison.OrdinalIgnoreCase)) OrElse
                    Activate(Function(text As String) text.EndsWith(title, StringComparison.OrdinalIgnoreCase))) Then

                Throw New ArgumentException(VbUtils.GetResourceString(SR.ProcessNotFound, title))
            End If
        End Sub

        Private Function Activate(matches As Func(Of String, Boolean)) As Boolean
            For Each form As Form In Application.OpenForms.Cast(Of Form).ToArray()
                If form.TopLevel AndAlso form.IsHandleCreated AndAlso form.Visible AndAlso matches(form.Text) Then
                    If form.InvokeRequired Then
                        form.Invoke(New Action(AddressOf form.Activate))
                    Else
                        form.Activate()
                    End If

                    Return True
                End If
            Next

            Return False
        End Function

        Private Function ProcessExists(processId As Integer) As Boolean
            Try
                Using Process.GetProcessById(processId)
                    Return True
                End Using
            Catch ex As ArgumentException
                Return False
            End Try
        End Function

        ''' <summary>
        '''  Starts a program from a command line. There is no window style to pass on, and no way to wait
        '''  until the program is ready for input.
        ''' </summary>
        ''' <returns>
        '''  0 if <paramref name="wait"/> is set and the program ended within <paramref name="timeout"/>, else its process ID.
        ''' </returns>
        Friend Function Shell(commandLine As String, wait As Boolean, timeout As Integer) As Integer
            Using process As Process = Start(commandLine)
                Return If(wait AndAlso process.WaitForExit(timeout), 0, process.Id)
            End Using
        End Function

        ''' <summary>
        '''  As CreateProcess does: the program is what the quotation marks enclose or, without them, the shortest
        '''  part up to a space that names a program.
        ''' </summary>
        Private Function Start(commandLine As String) As Process
            commandLine = commandLine.Trim()
            Dim quoted As Boolean = commandLine.StartsWith(""""c)
            Dim first As Integer = If(quoted, 1, 0)
            Dim position As Integer = first
            While position < commandLine.Length
                Dim last As Integer = commandLine.IndexOf(If(quoted, """"c, " "c), position)
                If last < 0 Then
                    last = commandLine.Length
                End If

                Dim program As String = commandLine.Substring(first, last - first)
                Dim arguments As String = commandLine.Substring(Math.Min(last + 1, commandLine.Length))
                Try
                    Return Process.Start(New ProcessStartInfo(program, arguments))
                Catch ex As Win32Exception When ex.NativeErrorCode = EACCES
                    Throw VbUtils.VbMakeException(VbErrors.PermissionDenied)
                Catch ex As Exception When TypeOf ex Is Win32Exception OrElse TypeOf ex Is InvalidOperationException
                    ' No such program.
                End Try

                If quoted Then
                    Exit While
                End If

                position = last + 1
            End While

            Throw VbUtils.VbMakeException(VbErrors.FileNotFound)
        End Function

    End Module
End Namespace
