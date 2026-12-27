// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if LIBREWINFORMS_PORTABLE
using System.ComponentModel.Design;
using System.Drawing;

namespace System.Windows.Forms.Design.Behavior;

public sealed partial class BehaviorService
{
    // The part of the mouse hook, WM_NCHITTEST, WM_PAINT and WM_CAPTURECHANGED, which portable windows do not have.
    private partial class AdornerWindow : IPortableMouseOverlay
    {
        private bool _filteringMouse;

        bool IPortableMouseOverlay.IsTransparentAt(Point clientPoint)
            => DesignerFrameValid && _behaviorService.PropagateHitTest(clientPoint) && !ProcessingDrag;

        bool IPortableMouseOverlay.FilterMouse(object target, uint message, Point screenPoint)
        {
            if (_filteringMouse || !DesignerFrameValid || target is not Control control
                || (!ProcessingDrag && !DesignerFrame.Contains(control)))
            {
                return false;
            }

            _filteringMouse = true;
            try
            {
                Point location = PointToClient(screenPoint);
                Message m = Message.Create((HWND)control.Handle, message, 0u, PARAM.FromLowHigh(location.X, location.Y));
                return !WndProcProxy(ref m, location.X, location.Y);
            }
            catch (Exception ex) when (!ex.IsCriticalException())
            {
                Capture = false;
                if (ex != CheckoutException.Canceled)
                {
                    _behaviorService.ShowError(ex);
                }

                return false;
            }
            finally
            {
                _filteringMouse = false;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            _behaviorService.PropagatePaint(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            _behaviorService.OnLoseCapture();
        }
    }
}
#endif
