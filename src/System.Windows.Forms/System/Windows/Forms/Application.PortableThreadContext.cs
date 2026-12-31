// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.ComponentModel;
using LibreWinForms.Platform;
using Microsoft.Office;

namespace System.Windows.Forms;

public sealed partial class Application
{
    /// <summary>Routes canonical WinForms loop semantics through the registered portable dispatcher.</summary>
    internal sealed class PortableThreadContext : ThreadContext
    {
        private bool _idleScheduled;

        public override void EnsureReadyForIdle()
        {
            if (_idleScheduled)
            {
                return;
            }

            _idleScheduled = true;
            Dispatcher.Post(DispatchIdle);
        }

        private void DispatchIdle()
        {
            _idleScheduled = false;
            _idleHandler?.Invoke(Thread.CurrentThread, EventArgs.Empty);
        }

        private static bool TryExit()
        {
            CancelEventArgs e = new();
            Exit(e);
            return !e.Cancel;
        }

        // As WM_QUERYENDSESSION and WM_ENDSESSION: every window is asked first, and closes only when the session ends.
        private static bool OnSessionEnd(bool ending)
        {
            foreach (Form form in OpenForms.Cast<Form>().ToArray())
            {
                if (form is { IsHandleCreated: true, IsDisposed: false, TopLevel: true, Owner: null }
                    && !(form.InvokeRequired ? form.Invoke(() => form.SendPortableSessionEnd(ending)) : form.SendPortableSessionEnd(ending))
                    && !ending)
                {
                    return false;
                }
            }

            if (ending)
            {
                ExitThread();
            }

            return true;
        }

        protected override bool? GetMessageLoopInternal(bool mustBeActive, int loopCount)
            => loopCount > 0 ? true : null;

        protected override bool RunMessageLoop(msoloop reason, bool fullModal)
        {
            _ = fullModal;
            ILibreDispatcher dispatcher = Dispatcher;
            switch (reason)
            {
                case msoloop.Main:
                    if (dispatcher is ILibreExitRequestSource exitSource)
                    {
                        exitSource.ExitRequested = TryExit;
                    }

                    if (dispatcher is ILibreSessionEndSource sessionEndSource)
                    {
                        sessionEndSource.SessionEndRequested = OnSessionEnd;
                    }

                    dispatcher.Run(CancellationToken.None);
                    break;
                case msoloop.ModalAlert:
                case msoloop.ModalForm:
                    Form? dialog = CurrentForm;
                    if (dialog is not null && !dialog.CheckCloseDialog(closingOnly: false))
                    {
                        dialog.BeginPortableNativeDialog();
                        dispatcher.RunNested(
                            () => !dialog.CheckCloseDialog(closingOnly: false),
                            CancellationToken.None);
                    }

                    break;
                case msoloop.DoEvents:
                case msoloop.DoEventsModal:
                    dispatcher.PumpOnce();
                    break;
                default:
                    throw new PlatformNotSupportedException($"Portable WinForms does not support message-loop reason {reason} yet.");
            }

            return true;
        }
    }
}
#endif
