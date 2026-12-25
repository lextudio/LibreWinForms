// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>The CLIPBOARD selection of X11.</summary>
/// <remarks>
///  <para>
///   X11 keeps no data: whoever pastes asks the program that copied. That happens here on a connection and a thread of its
///   own, so that a busy window keeps nobody waiting. XCB reports errors, such as a window that has gone, as events;
///   Xlib would end the process.
///  </para>
/// </remarks>
internal sealed unsafe class X11Clipboard(string? display = null) : ISystemClipboard
{
    private const byte PropertyNotify = 28;
    private const byte SelectionClear = 29;
    private const byte SelectionRequest = 30;
    private const byte SelectionNotify = 31;
    private const uint PropertyChangeMask = 1 << 22;
    private const uint AtomAtom = 4;
    private const uint AtomInteger = 19;
    private const uint AtomString = 31;
    private const int LargestPart = 256 * 1024;

    // The other names under which programs ask for the same thing.
    private static readonly (string Type, string Mime)[] s_aliases =
    [
        ("UTF8_STRING", ClipboardFormats.Text), ("text/plain", ClipboardFormats.Text), ("TEXT", ClipboardFormats.Text),
        ("STRING", ClipboardFormats.Text), ("application/rtf", ClipboardFormats.Rtf), ("text/richtext", ClipboardFormats.Rtf),
        ("audio/x-wav", ClipboardFormats.Wave), ("x-special/gnome-copied-files", ClipboardFormats.Files),
    ];

    private static readonly TimeSpan s_patience = TimeSpan.FromSeconds(2);

    private readonly Lock _startLock = new();
    private readonly Queue<Action> _work = new();
    private readonly Dictionary<string, uint> _atoms = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, string> _names = [];
    private readonly Dictionary<(uint Window, uint Property), Transfer> _transfers = [];
    private bool _started;
    private bool _failed;
    private int _wakeRead;
    private int _wakeWrite;
    private nint _connection;
    private uint _window;
    private byte _selectionChanged;
    private uint _time;

    private ClipboardCopy? _copy;
    private uint _copyTime;
    private Contents? _contents;
    private bool _contentsAreKnown;

    internal static X11Clipboard Instance { get; } = new();

    public bool TrySet(ClipboardCopy copy) => Invoke(() =>
    {
        _copyTime = GetTime();
        _copy = copy;
        _contentsAreKnown = false;
        // Without data it is still owned: what another program had copied is gone then.
        xcb_set_selection_owner(_connection, _window, Atom("CLIPBOARD"), _copyTime);
        xcb_flush(_connection);
        if (GetOwner() == _window)
        {
            return true;
        }

        _copy = null;
        return false;
    });

    public bool TryGet(out IClipboardContents? contents)
    {
        IClipboardContents? result = null;
        bool known = Invoke(() =>
        {
            Dispatch();
            result = _copy;
            if (result is null)
            {
                if (!_contentsAreKnown)
                {
                    _contents = ReadTypes();
                    // Without word of a change everything has to be asked again the next time, and so has a program that
                    // was too busy to answer.
                    _contentsAreKnown = _selectionChanged != 0 && (_contents is not null || GetOwner() == 0);
                }

                result = _contents;
            }

            return true;
        });
        contents = result;
        return known;
    }

    /// <summary>Hands the copy to the clipboard manager; without one, the text to a tool that stays behind.</summary>
    public void Flush()
    {
        lock (_startLock)
        {
            if (!_started || _failed)
            {
                return;
            }
        }

        string? text = null;
        Invoke(() =>
        {
            if (_copy is not { Data.Count: > 0 } copy)
            {
                return true;
            }

            uint manager = Atom("CLIPBOARD_MANAGER");
            if (GetOwner(manager) != 0)
            {
                uint[] targets = [.. Offered(copy).Select(Atom)];
                fixed (uint* list = targets)
                {
                    xcb_change_property(_connection, 0, _window, Atom("OPENAVALON_SAVE"), AtomAtom, 32, (uint)targets.Length, list);
                }

                if (Convert(manager, "SAVE_TARGETS", "OPENAVALON_SAVE", out _))
                {
                    return true;
                }
            }

            text = ClipboardFormats.DecodeText(copy.Read(ClipboardFormats.Text));
            return true;
        });
        if (!string.IsNullOrEmpty(text) && !Keep("xclip", "-selection clipboard", text))
        {
            Keep("xsel", "--clipboard --input", text);
        }
    }

    /// <summary>Gives the text to a program that serves it after this process has ended.</summary>
    internal static bool Keep(string tool, string arguments, string text)
    {
        try
        {
            // The tool stays behind. With the output of this process it would keep a pipe open that someone reads.
            using Process? process = Process.Start(new ProcessStartInfo(tool, arguments)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            if (process is null)
            {
                return false;
            }

            process.StandardInput.Write(text);
            process.StandardInput.Close();
            return process.WaitForExit(s_patience) && process.ExitCode == 0;
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    // ---- The thread ----

    private bool Invoke(Func<bool> action)
    {
        if (!EnsureStarted())
        {
            return false;
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_work)
        {
            _work.Enqueue(() =>
            {
                try
                {
                    completion.SetResult(xcb_connection_has_error(_connection) == 0 && action());
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
            });
        }

        byte wake = 1;
        write(_wakeWrite, &wake, 1);
        return completion.Task.GetAwaiter().GetResult();
    }

    private bool EnsureStarted()
    {
        lock (_startLock)
        {
            if (_started)
            {
                return !_failed;
            }

            _started = true;
            try
            {
                _failed = !Connect();
            }
            catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
            {
                _failed = true;
            }

            if (!_failed)
            {
                new Thread(Run) { IsBackground = true, Name = "X11 clipboard" }.Start();
            }

            return !_failed;
        }
    }

    private bool Connect()
    {
        int* ends = stackalloc int[2];
        const int NonBlockingCloseOnExec = 0x80800;
        if (pipe2(ends, NonBlockingCloseOnExec) != 0)
        {
            return false;
        }

        (_wakeRead, _wakeWrite) = (ends[0], ends[1]);
        _connection = xcb_connect(display, null);
        if (xcb_connection_has_error(_connection) != 0)
        {
            xcb_disconnect(_connection);
            return false;
        }

        ScreenIterator screens = xcb_setup_roots_iterator(xcb_get_setup(_connection));
        uint root = *(uint*)screens.Data;
        _window = xcb_generate_id(_connection);
        uint mask = PropertyChangeMask;
        const uint EventMaskValue = 1 << 11;
        const ushort InputOnly = 2;
        xcb_create_window(_connection, 0, _window, root, -10, -10, 1, 1, 0, InputOnly, 0, EventMaskValue, &mask);
        try
        {
            byte* extension = xcb_get_extension_data(_connection, NativeLibrary.GetExport(NativeLibrary.Load("libxcb-xfixes.so.0"), "xcb_xfixes_id"));
            // The reply: type, padding, sequence and length in 8 bytes, then present, major opcode, first event.
            if (extension is not null && extension[8] != 0)
            {
                free(xcb_xfixes_query_version_reply(_connection, xcb_xfixes_query_version(_connection, 5, 0), null));
                xcb_xfixes_select_selection_input(_connection, _window, Atom("CLIPBOARD"), 7);
                _selectionChanged = extension[10];
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // Then every paste asks again what is there.
        }

        xcb_flush(_connection);
        return true;
    }

    private void Run()
    {
        while (xcb_connection_has_error(_connection) == 0)
        {
            Dispatch();
            Action? next;
            lock (_work)
            {
                _work.TryDequeue(out next);
            }

            if (next is not null)
            {
                next();
                continue;
            }

            Wait(-1);
        }

        // The display has gone. Nobody may wait for an answer any more.
        lock (_startLock)
        {
            _failed = true;
        }

        while (true)
        {
            Action? next;
            lock (_work)
            {
                if (!_work.TryDequeue(out next))
                {
                    return;
                }
            }

            next();
        }
    }

    private void Wait(int milliseconds)
    {
        PollFd* descriptors = stackalloc PollFd[2];
        const short PollIn = 1;
        descriptors[0] = new PollFd { Fd = xcb_get_file_descriptor(_connection), Events = PollIn };
        descriptors[1] = new PollFd { Fd = _wakeRead, Events = PollIn };
        poll(descriptors, 2, milliseconds);
        byte* rest = stackalloc byte[64];
        while (read(_wakeRead, rest, 64) > 0)
        {
        }
    }

    private bool Dispatch()
    {
        bool any = false;
        while (xcb_poll_for_event(_connection) is var e && e is not null)
        {
            any = true;
            try
            {
                Handle(e);
            }
            finally
            {
                free(e);
            }
        }

        return any;
    }

    /// <summary>Handles what comes in until <paramref name="done"/>; false when the other side fell silent.</summary>
    private bool WaitUntil(Func<bool> done)
    {
        long end = Environment.TickCount64 + (long)s_patience.TotalMilliseconds;
        while (true)
        {
            if (Dispatch())
            {
                // Something moves: a large transfer may take longer than one answer.
                end = Environment.TickCount64 + (long)s_patience.TotalMilliseconds;
            }

            if (done())
            {
                return true;
            }

            long left = end - Environment.TickCount64;
            if (left <= 0 || xcb_connection_has_error(_connection) != 0)
            {
                return false;
            }

            Wait((int)left);
        }
    }

    // What the thread waits for; the events fill these in.
    private uint? _notified;
    private bool _propertyArrived;

    private void Handle(byte* e)
    {
        byte type = (byte)(e[0] & 0x7F);
        uint* fields = (uint*)e;
        if (_selectionChanged != 0 && type == _selectionChanged)
        {
            _contentsAreKnown = false;
            // window, owner, selection, time, time of the selection
            if (fields[2] != _window && IsNewerThanCopy(fields[5]))
            {
                _copy = null;
            }

            return;
        }

        switch (type)
        {
            case PropertyNotify:
                // window, atom, time, state
                _time = fields[3];
                bool isDeleted = e[16] != 0;
                if (fields[1] == _window)
                {
                    _propertyArrived |= !isDeleted && fields[2] == Atom("OPENAVALON_DATA");
                }
                else if (isDeleted && _transfers.TryGetValue((fields[1], fields[2]), out Transfer? transfer))
                {
                    Continue(transfer);
                }

                break;
            case SelectionClear:
                // time, owner, selection
                if (fields[3] == Atom("CLIPBOARD") && IsNewerThanCopy(fields[1]))
                {
                    _copy = null;
                    _contentsAreKnown = false;
                }

                break;
            case SelectionRequest:
                // time, owner, requestor, selection, target, property
                Answer(fields[1], fields[3], fields[4], fields[5], fields[6]);
                break;
            case SelectionNotify:
                // time, requestor, selection, target, property
                _notified = fields[5];
                break;
        }
    }

    // Word of an earlier change may still be on its way when this process copies.
    private bool IsNewerThanCopy(uint time) => (int)(time - _copyTime) >= 0;

    // ---- What others ask ----

    private static IEnumerable<string> Offered(ClipboardCopy copy) =>
        copy.Types.Concat(s_aliases.Where(alias => copy.Data.ContainsKey(alias.Mime)).Select(static alias => alias.Type));

    private void Answer(uint time, uint requestor, uint selection, uint target, uint property)
    {
        property = property == 0 ? target : property;
        bool given = selection == Atom("CLIPBOARD") && _copy is { } copy && Give(copy, requestor, target, property);
        uint* reply = stackalloc uint[8];
        new Span<uint>(reply, 8).Clear();
        *(byte*)reply = SelectionNotify;
        (reply[1], reply[2], reply[3], reply[4], reply[5]) = (time, requestor, selection, target, given ? property : 0);
        xcb_send_event(_connection, 0, requestor, 0, reply);
        xcb_flush(_connection);
    }

    private bool Give(ClipboardCopy copy, uint requestor, uint target, uint property)
    {
        string name = Name(target);
        switch (name)
        {
            case "TARGETS":
                uint[] targets = [Atom("TARGETS"), Atom("TIMESTAMP"), Atom("MULTIPLE"), .. Offered(copy).Select(Atom)];
                fixed (uint* list = targets)
                {
                    xcb_change_property(_connection, 0, requestor, property, AtomAtom, 32, (uint)targets.Length, list);
                }

                return true;
            case "TIMESTAMP":
                uint time = _copyTime;
                xcb_change_property(_connection, 0, requestor, property, AtomInteger, 32, 1, &time);
                return true;
            case "MULTIPLE":
                return GiveMultiple(copy, requestor, property);
        }

        string mime = s_aliases.FirstOrDefault(alias => alias.Type == name).Mime ?? name;
        if (copy.Read(mime) is not { } data)
        {
            return false;
        }

        uint type = target;
        if (name is "STRING")
        {
            // By its definition in Latin-1.
            data = Encoding.Latin1.GetBytes(Encoding.UTF8.GetString(data));
        }
        else if (name is "TEXT")
        {
            type = Atom("UTF8_STRING");
        }
        else if (name == "x-special/gnome-copied-files")
        {
            data = Encoding.UTF8.GetBytes("copy\n" + Encoding.UTF8.GetString(data).Replace("\r", string.Empty, StringComparison.Ordinal).TrimEnd('\n'));
        }

        if (data.Length <= LargestPart)
        {
            fixed (byte* bytes = data)
            {
                xcb_change_property(_connection, 0, requestor, property, type, 8, (uint)data.Length, bytes);
            }

            return true;
        }

        // In parts: the other side deletes the property when it has read one.
        uint size = (uint)data.Length;
        uint mask = PropertyChangeMask;
        const uint EventMaskValue = 1 << 11;
        xcb_change_window_attributes(_connection, requestor, EventMaskValue, &mask);
        xcb_change_property(_connection, 0, requestor, property, Atom("INCR"), 32, 1, &size);
        _transfers[(requestor, property)] = new Transfer(requestor, property, type, data);
        return true;
    }

    private bool GiveMultiple(ClipboardCopy copy, uint requestor, uint property)
    {
        if (ReadProperty(requestor, property, delete: false, out _) is not { } data)
        {
            return false;
        }

        uint[] pairs = MemoryMarshal.Cast<byte, uint>(data).ToArray();
        for (int index = 0; index + 1 < pairs.Length; index += 2)
        {
            if (Name(pairs[index]) == "MULTIPLE" || !Give(copy, requestor, pairs[index], pairs[index + 1]))
            {
                pairs[index + 1] = 0;
            }
        }

        fixed (uint* list = pairs)
        {
            xcb_change_property(_connection, 0, requestor, property, Atom("ATOM_PAIR"), 32, (uint)pairs.Length, list);
        }

        return true;
    }

    private void Continue(Transfer transfer)
    {
        int count = Math.Min(LargestPart, transfer.Data.Length - transfer.Sent);
        fixed (byte* bytes = transfer.Data)
        {
            // An empty part ends it.
            xcb_change_property(_connection, 0, transfer.Window, transfer.Property, transfer.Type, 8, (uint)count, bytes + transfer.Sent);
        }

        transfer.Sent += count;
        if (count == 0)
        {
            _transfers.Remove((transfer.Window, transfer.Property));
        }

        xcb_flush(_connection);
    }

    private sealed class Transfer(uint window, uint property, uint type, byte[] data)
    {
        internal uint Window => window;
        internal uint Property => property;
        internal uint Type => type;
        internal byte[] Data => data;
        internal int Sent { get; set; }
    }

    // ---- What another program copied ----

    private Contents? ReadTypes()
    {
        if (GetOwner() == 0 || !Convert(Atom("CLIPBOARD"), "TARGETS", "OPENAVALON_DATA", out byte[]? data) || data is null)
        {
            return null;
        }

        // The name each program uses, for what is asked of it later.
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (uint atom in MemoryMarshal.Cast<byte, uint>(data))
        {
            string name = Name(atom);
            string mime = s_aliases.FirstOrDefault(alias => alias.Type == name).Mime ?? name;
            if (mime == name || !types.ContainsKey(mime))
            {
                types[mime] = name;
            }
        }

        // The old names say nothing of the encoding, or cannot hold every letter.
        if (types.TryGetValue(ClipboardFormats.Text, out string? text) && text is "STRING" or "TEXT" or "text/plain" &&
            MemoryMarshal.Cast<byte, uint>(data).Contains(Atom("UTF8_STRING")))
        {
            types[ClipboardFormats.Text] = "UTF8_STRING";
        }

        return new Contents(this, types);
    }

    private byte[]? Read(Contents contents, string target)
    {
        byte[]? result = null;
        Invoke(() =>
        {
            Dispatch();
            // Something else was copied since; it is not what was asked about.
            if (_copy is null && (ReferenceEquals(contents, _contents) && _contentsAreKnown || _selectionChanged == 0))
            {
                Convert(Atom("CLIPBOARD"), target, "OPENAVALON_DATA", out result);
            }

            return true;
        });
        if (result is null)
        {
            return null;
        }

        if (target == "STRING")
        {
            return Encoding.UTF8.GetBytes(Encoding.Latin1.GetString(result));
        }

        return target == "x-special/gnome-copied-files"
            // The first line says whether the files were copied or cut.
            ? Encoding.UTF8.GetBytes(string.Join("\n", Encoding.UTF8.GetString(result).Split('\n').Skip(1)))
            : result;
    }

    private bool Convert(uint selection, string target, string property, out byte[]? data)
    {
        data = null;
        uint place = Atom(property);
        _notified = null;
        _propertyArrived = false;
        xcb_convert_selection(_connection, _window, selection, Atom(target), place, GetTime());
        xcb_flush(_connection);
        if (!WaitUntil(() => _notified is not null) || _notified == 0)
        {
            return false;
        }

        _propertyArrived = false;
        data = ReadProperty(_window, place, delete: true, out uint type);
        if (type != Atom("INCR"))
        {
            return true;
        }

        using var parts = new MemoryStream();
        while (true)
        {
            // The deletion above asks for the next part.
            if (!WaitUntil(() => _propertyArrived))
            {
                data = null;
                return false;
            }

            _propertyArrived = false;
            byte[]? part = ReadProperty(_window, place, delete: true, out _);
            if (part is not { Length: > 0 })
            {
                data = parts.ToArray();
                return true;
            }

            parts.Write(part);
        }
    }

    private sealed class Contents(X11Clipboard owner, Dictionary<string, string> types) : IClipboardContents
    {
        public IReadOnlyCollection<string> Types => types.Keys;

        public byte[]? Read(string type) => types.TryGetValue(type, out string? target) ? owner.Read(this, target) : null;
    }

    // ---- X11 ----

    private uint GetOwner() => GetOwner(Atom("CLIPBOARD"));

    private uint GetOwner(uint selection)
    {
        uint* reply = xcb_get_selection_owner_reply(_connection, xcb_get_selection_owner(_connection, selection), null);
        uint owner = reply is null ? 0 : reply[2];
        free(reply);
        return owner;
    }

    /// <summary>The time of the server, which only its events tell.</summary>
    private uint GetTime()
    {
        _time = 0;
        xcb_change_property(_connection, 2, _window, Atom("OPENAVALON_TIME"), AtomInteger, 32, 0, null);
        xcb_flush(_connection);
        WaitUntil(() => _time != 0);
        return _time;
    }

    private byte[]? ReadProperty(uint window, uint property, bool delete, out uint type)
    {
        type = 0;
        uint* reply = xcb_get_property_reply(
            _connection, xcb_get_property(_connection, delete ? (byte)1 : (byte)0, window, property, 0, 0, int.MaxValue / 4), null);
        xcb_flush(_connection);
        if (reply is null)
        {
            return null;
        }

        type = reply[2];
        byte[] data = new Span<byte>(xcb_get_property_value(reply), xcb_get_property_value_length(reply)).ToArray();
        free(reply);
        return type == 0 ? null : data;
    }

    private uint Atom(string name)
    {
        if (_atoms.TryGetValue(name, out uint atom))
        {
            return atom;
        }

        uint* reply = xcb_intern_atom_reply(
            _connection, xcb_intern_atom(_connection, 0, (ushort)Encoding.UTF8.GetByteCount(name), name), null);
        atom = reply is null ? 0 : reply[2];
        free(reply);
        if (atom != 0)
        {
            _atoms[name] = atom;
            _names[atom] = name;
        }

        return atom;
    }

    private string Name(uint atom)
    {
        if (_names.TryGetValue(atom, out string? name))
        {
            return name;
        }

        if (atom == AtomString)
        {
            return "STRING";
        }

        void* reply = xcb_get_atom_name_reply(_connection, xcb_get_atom_name(_connection, atom), null);
        name = reply is null ? string.Empty
            : Encoding.UTF8.GetString((byte*)xcb_get_atom_name_name(reply), xcb_get_atom_name_name_length(reply));
        free(reply);
        return _names[atom] = name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenIterator
    {
        public nint Data;
        public int Rest;
        public int Index;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Returned;
    }

#pragma warning disable IDE1006 // The names of the C functions.
    private const string Xcb = "libxcb.so.1";
    private const string Fixes = "libxcb-xfixes.so.0";

    [DllImport(Xcb)] private static extern nint xcb_connect([MarshalAs(UnmanagedType.LPUTF8Str)] string? display, int* screen);
    [DllImport(Xcb)] private static extern int xcb_connection_has_error(nint c);
    [DllImport(Xcb)] private static extern void xcb_disconnect(nint c);
    [DllImport(Xcb)] private static extern int xcb_flush(nint c);
    [DllImport(Xcb)] private static extern int xcb_get_file_descriptor(nint c);
    [DllImport(Xcb)] private static extern nint xcb_get_setup(nint c);
    [DllImport(Xcb)] private static extern ScreenIterator xcb_setup_roots_iterator(nint setup);
    [DllImport(Xcb)] private static extern uint xcb_generate_id(nint c);
    [DllImport(Xcb)] private static extern byte* xcb_poll_for_event(nint c);
    [DllImport(Xcb)] private static extern byte* xcb_get_extension_data(nint c, nint extension);

    [DllImport(Xcb)]
    private static extern uint xcb_create_window(
        nint c, byte depth, uint window, uint parent, short x, short y, ushort width, ushort height, ushort border, ushort windowClass,
        uint visual, uint mask, uint* values);

    [DllImport(Xcb)] private static extern uint xcb_change_window_attributes(nint c, uint window, uint mask, uint* values);

    [DllImport(Xcb)]
    private static extern uint xcb_change_property(
        nint c, byte mode, uint window, uint property, uint type, byte format, uint count, void* data);

    [DllImport(Xcb)]
    private static extern uint xcb_get_property(nint c, byte delete, uint window, uint property, uint type, uint offset, uint length);

    [DllImport(Xcb)] private static extern uint* xcb_get_property_reply(nint c, uint cookie, void** error);
    [DllImport(Xcb)] private static extern void* xcb_get_property_value(void* reply);
    [DllImport(Xcb)] private static extern int xcb_get_property_value_length(void* reply);
    [DllImport(Xcb)] private static extern uint xcb_set_selection_owner(nint c, uint owner, uint selection, uint time);
    [DllImport(Xcb)] private static extern uint xcb_get_selection_owner(nint c, uint selection);
    [DllImport(Xcb)] private static extern uint* xcb_get_selection_owner_reply(nint c, uint cookie, void** error);

    [DllImport(Xcb)]
    private static extern uint xcb_convert_selection(nint c, uint requestor, uint selection, uint target, uint property, uint time);

    [DllImport(Xcb)] private static extern uint xcb_send_event(nint c, byte propagate, uint destination, uint mask, void* e);

    [DllImport(Xcb)]
    private static extern uint xcb_intern_atom(nint c, byte onlyIfExists, ushort length, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(Xcb)] private static extern uint* xcb_intern_atom_reply(nint c, uint cookie, void** error);
    [DllImport(Xcb)] private static extern uint xcb_get_atom_name(nint c, uint atom);
    [DllImport(Xcb)] private static extern void* xcb_get_atom_name_reply(nint c, uint cookie, void** error);
    [DllImport(Xcb)] private static extern void* xcb_get_atom_name_name(void* reply);
    [DllImport(Xcb)] private static extern int xcb_get_atom_name_name_length(void* reply);
    [DllImport(Fixes)] private static extern uint xcb_xfixes_query_version(nint c, uint major, uint minor);
    [DllImport(Fixes)] private static extern void* xcb_xfixes_query_version_reply(nint c, uint cookie, void** error);
    [DllImport(Fixes)] private static extern uint xcb_xfixes_select_selection_input(nint c, uint window, uint selection, uint mask);

    [DllImport("libc")] private static extern void free(void* memory);
    [DllImport("libc")] private static extern int pipe2(int* ends, int flags);
    [DllImport("libc")] private static extern int poll(PollFd* descriptors, nuint count, int timeout);
    [DllImport("libc")] private static extern nint read(int fd, void* buffer, nuint count);
    [DllImport("libc")] private static extern nint write(int fd, void* buffer, nuint count);
#pragma warning restore IDE1006
}
