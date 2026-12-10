' Licensed to the .NET Foundation under one or more agreements.
' The .NET Foundation licenses this file to you under the MIT license.

Imports System.Globalization
Imports System.IO
Imports System.Runtime.InteropServices

Namespace Microsoft.VisualBasic.CompilerServices

    ''' <summary>
    '''  The amounts of memory, in bytes, where there is no GlobalMemoryStatusEx.
    ''' </summary>
    Friend Module PortableMemoryStatus

        ' What a 64-bit process can address on the supported systems, at least.
        Private Const UserAddressSpace As ULong = &H7FFFFFFFF000UL

        Private Const HOST_VM_INFO64 As Integer = 4

        ' Each call of mach_host_self adds a reference to the port, so ask once.
        Private ReadOnly s_host As New Lazy(Of UInteger)(Function() mach_host_self())

        Friend ReadOnly Property TotalPhysical As ULong
            Get
                Return CULng(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes)
            End Get
        End Property

        ''' <summary>
        '''  What programs can get without paging, which includes memory that only caches files.
        ''' </summary>
        Friend ReadOnly Property AvailablePhysical As ULong
            Get
                Dim available As ULong = 0
                If OperatingSystem.IsMacOS() Then
                    available = GetMacAvailable()
                ElseIf OperatingSystem.IsLinux() Then
                    available = ParseMemInfo(File.ReadLines("/proc/meminfo"))
                End If

                ' A container can have less memory than the computer.
                Return Math.Min(available, TotalPhysical)
            End Get
        End Property

        Friend ReadOnly Property TotalVirtual As ULong
            Get
                Return If(Environment.Is64BitProcess, UserAddressSpace, CULng(Integer.MaxValue))
            End Get
        End Property

        Friend ReadOnly Property AvailableVirtual As ULong
            Get
                Using current As Process = Process.GetCurrentProcess()
                    Return TotalVirtual - Math.Min(TotalVirtual, CULng(Math.Max(0, current.VirtualMemorySize64)))
                End Using
            End Get
        End Property

        Friend Function ParseMemInfo(lines As IEnumerable(Of String)) As ULong
            Const Name As String = "MemAvailable:"
            For Each line As String In lines
                If line.StartsWith(Name, StringComparison.Ordinal) Then
                    Dim number As String = line.Substring(Name.Length).Replace("kB", "", StringComparison.Ordinal).Trim()
                    Return ULong.Parse(number, CultureInfo.InvariantCulture) * 1024UL
                End If
            Next

            Return 0
        End Function

        Private Function GetMacAvailable() As ULong
            ' vm_statistics64 starts with the numbers of free, active and inactive pages.
            Dim statistics(63) As UInteger
            Dim count As UInteger = CUInt(statistics.Length)
            If host_statistics64(s_host.Value, HOST_VM_INFO64, statistics, count) <> 0 Then
                Return 0
            End If

            Return (CULng(statistics(0)) + statistics(2)) * CULng(Environment.SystemPageSize)
        End Function

        <DllImport("/usr/lib/libSystem.dylib", ExactSpelling:=True)>
        Private Function mach_host_self() As UInteger
        End Function

        <DllImport("/usr/lib/libSystem.dylib", ExactSpelling:=True)>
        Private Function host_statistics64(host As UInteger, flavor As Integer, <Out()> statistics() As UInteger, ByRef count As UInteger) As Integer
        End Function

    End Module
End Namespace
