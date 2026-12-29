// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable IDE0005 // This file is also compiled by projects without implicit usings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ProGPU.Backend;
using Tmds.DBus.Protocol;
#pragma warning restore IDE0005

namespace OpenAvalon.Desktop;

/// <summary>
/// Lets a Linux desktop ask the program before the user is logged out, through the Inhibit portal, which GNOME
/// and KDE answer. The windows close with their questions about unsaved work, as at Quit, and the logout is
/// held while a question is open. Without the portal nothing happens, and the program ends with the session.
/// </summary>
internal static class DesktopSessionEnd
{
    private const string Destination = "org.freedesktop.portal.Desktop";
    private const string DesktopPath = "/org/freedesktop/portal/desktop";
    private const string InhibitInterface = "org.freedesktop.portal.Inhibit";
    private const uint LogoutFlag = 1;

    // It lives as long as the program, and with it the monitor.
    private static DBusConnection? s_connection;
    private static int s_started;

    /// <summary>Starts to listen, once. The questions go to the handler of <see cref="NativeApplicationQuit"/>.</summary>
    internal static void Start()
    {
        if (OperatingSystem.IsLinux() && Interlocked.Exchange(ref s_started, 1) == 0)
        {
            _ = Task.Run(StartAsync);
        }
    }

    private static async Task StartAsync()
    {
        DBusConnection? connection = null;
        try
        {
            if (DBusAddress.Session is not { } address)
            {
                return;
            }

            connection = new DBusConnection(address);
            await connection.ConnectAsync().ConfigureAwait(false);
            await RegisterAsync(connection).ConfigureAwait(false);
            // The state of the session came with the third version.
            if (await connection.CallMethodAsync(
                CreateGetVersion(connection), static (message, _) => message.GetBodyReader().ReadVariantValue().GetUInt32(), null)
                .ConfigureAwait(false) < 3)
            {
                connection.Dispose();
                return;
            }

            string sender = DesktopFilePortal.GetSenderPathElement(connection.UniqueName);
            string token = $"openavalon_{Guid.NewGuid():N}";
            string session = $"{DesktopPath}/session/{sender}/{token}";
            SessionEndQuery query = new(
                NativeApplicationQuit.TryRequest,
                () => InhibitAsync(connection, sender),
                handle => connection.CallMethodAsync(CreateClose(connection, handle)),
                () => connection.CallMethodAsync(CreateQueryEndResponse(connection, session)));
            await connection.WatchSignalAsync<uint?>(
                Destination, DesktopPath, InhibitInterface, "StateChanged",
                (message, _) =>
                {
                    Reader reader = message.GetBodyReader();
                    return reader.ReadObjectPathAsString() == session
                        && reader.ReadDictionaryOfStringToVariantValue().TryGetValue("session-state", out VariantValue state)
                            ? state.GetUInt32()
                            : null;
                },
                notification =>
                {
                    if (notification.HasValue && notification.Value is { } state)
                    {
                        query.OnStateChanged(state);
                    }
                },
                ObserverFlags.None, false, null).ConfigureAwait(false);
            await connection.CallMethodAsync(CreateMonitor(connection, token)).ConfigureAwait(false);
            s_connection = connection;
        }
        catch (Exception exception) when (exception is DBusConnectFailedException or DBusConnectionException
            or DBusErrorReplyException or InvalidOperationException)
        {
            // No session bus or no such portal: this desktop does not ask.
            connection?.Dispose();
        }
    }

    /// <summary>
    /// Names the program to the portal, before anything else is asked of it. GNOME lists only programs with an installed
    /// .desktop file among those that hold a logout, and the portal knows the file only of a program started from its icon.
    /// </summary>
    private static async Task RegisterAsync(DBusConnection connection)
    {
        string? name = Environment.GetEnvironmentVariable("PROGPU_WPF_APP_ID");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = Assembly.GetEntryAssembly()?.GetName().Name;
        }

        // Without a file the name would only replace what the portal found out itself.
        if (string.IsNullOrEmpty(name) || FindDesktopFileId(name, GetDataFolders()) is not { } id)
        {
            return;
        }

        try
        {
            await connection.CallMethodAsync(CreateRegister(connection, id)).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException)
        {
            // An older portal, or one that knows the program already.
        }
    }

    /// <summary>The name of the installed .desktop file of the program, without the ending. Packages write it in lower case.</summary>
    internal static string? FindDesktopFileId(string name, IEnumerable<string> dataFolders)
    {
        foreach (string folder in dataFolders)
        {
            foreach (string id in new[] { name, name.ToLowerInvariant() })
            {
                if (File.Exists(Path.Combine(folder, "applications", id + ".desktop")))
                {
                    return id;
                }
            }
        }

        return null;
    }

    private static List<string> GetDataFolders()
    {
        string? own = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string? shared = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        List<string> folders =
        [
            string.IsNullOrEmpty(own)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
                : own,
        ];
        folders.AddRange((string.IsNullOrEmpty(shared) ? "/usr/local/share:/usr/share" : shared)
            .Split(':', StringSplitOptions.RemoveEmptyEntries));
        return folders;
    }

    private static async Task<string> InhibitAsync(DBusConnection connection, string sender)
    {
        string token = $"openavalon_{Guid.NewGuid():N}";
        await connection.CallMethodAsync(CreateInhibit(connection, token)).ConfigureAwait(false);
        return $"{DesktopPath}/request/{sender}/{token}";
    }

    private static MessageBuffer CreateRegister(DBusConnection connection, string id)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Destination, DesktopPath, "org.freedesktop.host.portal.Registry", "Register", "sa{sv}");
        writer.WriteString(id);
        writer.WriteDictionary(new Dictionary<string, VariantValue>());
        return writer.CreateMessage();
    }

    private static MessageBuffer CreateGetVersion(DBusConnection connection)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Destination, DesktopPath, "org.freedesktop.DBus.Properties", "Get", "ss");
        writer.WriteString(InhibitInterface);
        writer.WriteString("version");
        return writer.CreateMessage();
    }

    private static MessageBuffer CreateMonitor(DBusConnection connection, string token)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Destination, DesktopPath, InhibitInterface, "CreateMonitor", "sa{sv}");
        writer.WriteString(string.Empty);
        writer.WriteDictionary(new Dictionary<string, VariantValue>
        {
            ["handle_token"] = token,
            ["session_handle_token"] = token,
        });
        return writer.CreateMessage();
    }

    private static MessageBuffer CreateInhibit(DBusConnection connection, string token)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Destination, DesktopPath, InhibitInterface, "Inhibit", "sua{sv}");
        writer.WriteString(string.Empty);
        writer.WriteUInt32(LogoutFlag);
        writer.WriteDictionary(new Dictionary<string, VariantValue>
        {
            ["handle_token"] = token,
            ["reason"] = DesktopTexts.Current.UnsavedChanges,
        });
        return writer.CreateMessage();
    }

    private static MessageBuffer CreateQueryEndResponse(DBusConnection connection, string session)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Destination, DesktopPath, InhibitInterface, "QueryEndResponse", "o");
        writer.WriteObjectPath(session);
        return writer.CreateMessage();
    }

    private static MessageBuffer CreateClose(DBusConnection connection, string request)
    {
        using MessageWriter writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Destination, request, "org.freedesktop.portal.Request", "Close");
        return writer.CreateMessage();
    }
}

/// <summary>What the program does when the desktop asks whether the session may end, apart from the transport.</summary>
/// <param name="tryRequest">Asks the application; see <see cref="NativeApplicationQuit.TryRequest"/>.</param>
/// <param name="inhibit">Holds the logout and returns a handle.</param>
/// <param name="release">Gives a handle back.</param>
/// <param name="respond">Tells the desktop, which waits one second for it, that the program has the question.</param>
internal sealed class SessionEndQuery(
    Func<Action<ApplicationQuitAnswer>, bool> tryRequest,
    Func<Task<string>> inhibit,
    Func<string, Task> release,
    Func<Task> respond)
{
    internal const uint Running = 1;
    internal const uint QueryEnd = 2;

    // Within the second that the desktop waits. KDE refuses the logout if it is held then.
    private static readonly TimeSpan s_quickAnswer = TimeSpan.FromMilliseconds(600);

    // GNOME says when its logout is off; KDE does not.
    private static readonly TimeSpan s_refusalLimit = TimeSpan.FromMinutes(2);

    private TaskCompletionSource _isRunningAgain = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal void OnStateChanged(uint state)
    {
        if (state == Running)
        {
            Interlocked.Exchange(ref _isRunningAgain, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        }
        else if (state == QueryEnd)
        {
            _ = AskAsync();
        }
    }

    internal async Task AskAsync()
    {
        try
        {
            Task isRunningAgain = Volatile.Read(ref _isRunningAgain).Task;
            string handle = await inhibit().ConfigureAwait(false);
            try
            {
                TaskCompletionSource<ApplicationQuitAnswer> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<ApplicationQuitAnswer> answer = tryRequest(source.SetResult)
                    ? source.Task
                    : Task.FromResult(ApplicationQuitAnswer.Accepted);
                await Task.WhenAny(answer, Task.Delay(s_quickAnswer)).ConfigureAwait(false);
                if (!answer.IsCompleted || answer.Result == ApplicationQuitAnswer.Refused)
                {
                    await respond().ConfigureAwait(false);
                    if (await answer.ConfigureAwait(false) == ApplicationQuitAnswer.Refused)
                    {
                        await Task.WhenAny(isRunningAgain, Task.Delay(s_refusalLimit)).ConfigureAwait(false);
                    }

                    return;
                }
            }
            finally
            {
                await release(handle).ConfigureAwait(false);
            }

            await respond().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DBusConnectionException or DBusErrorReplyException
            or ObjectDisposedException)
        {
            // The desktop is gone already, or does not let this program hold a logout.
        }
    }
}
