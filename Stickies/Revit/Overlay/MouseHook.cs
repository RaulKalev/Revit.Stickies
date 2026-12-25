using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Stickies.Infrastructure;

namespace Stickies.Revit.Overlay
{
    /// <summary>
    /// Notices left clicks on markers and cards. Revit has no click event for views, so a mouse hook watches Revit's UI
    /// thread only (WH_MOUSE, not a system-wide hook). The hook also sees clicks in dialogs and palettes of that thread,
    /// so the window under the mouse is passed on and must be the view itself. A press that lands on a marker or card
    /// belongs to Stickies: the press and its release are kept from Revit (so it does not also select or edit the element
    /// underneath) and reported as a click. Every other mouse message passes through untouched. A release more than a few
    /// pixels from the press is a drag, not a click.
    /// </summary>
    internal sealed class MouseHook : IDisposable
    {
        private const int WH_MOUSE = 7;
        private const int HC_ACTION = 0;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_LBUTTONDBLCLK = 0x0203;
        private const int ClickTolerance = 4;

        private readonly HookProc _proc; // kept referenced: the hook calls it from native code
        private readonly Func<int, int, IntPtr, string> _hitTest;
        private readonly Action<string> _clicked;
        private readonly Action _moved;
        private IntPtr _hook;
        private int _downX, _downY;
        private string _pressed;

        /// <param name="hitTest">The issue whose marker or card is at a screen point in the given window, or null
        /// (decided when the button goes down).</param>
        /// <param name="clicked">Called with that issue after a click.</param>
        /// <param name="moved">Called whenever the mouse moves over any of Revit's windows.</param>
        public MouseHook(Func<int, int, IntPtr, string> hitTest, Action<string> clicked, Action moved)
        {
            _hitTest = hitTest;
            _clicked = clicked;
            _moved = moved;
            _proc = OnMouse;
            _hook = SetWindowsHookEx(WH_MOUSE, _proc, IntPtr.Zero, GetCurrentThreadId());
            if (_hook == IntPtr.Zero)
                AppLog.Warn("Marker clicks are not available: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        private IntPtr OnMouse(int code, IntPtr message, IntPtr data)
        {
            try
            {
                if (code == HC_ACTION)
                {
                    var msg = message.ToInt32();
                    if (msg == WM_MOUSEMOVE)
                    {
                        _moved();
                    }
                    else if (msg == WM_LBUTTONDOWN || msg == WM_LBUTTONDBLCLK || msg == WM_LBUTTONUP)
                    {
                        var info = (MOUSEHOOKSTRUCT)Marshal.PtrToStructure(data, typeof(MOUSEHOOKSTRUCT));
                        if (msg != WM_LBUTTONUP)
                        {
                            // A double click arrives as WM_LBUTTONDBLCLK in place of the second press.
                            _pressed = _hitTest(info.pt.X, info.pt.Y, info.hwnd);
                            _downX = info.pt.X;
                            _downY = info.pt.Y;
                            if (_pressed != null) return (IntPtr)1; // ours: Revit does not see it
                        }
                        else if (_pressed != null)
                        {
                            var pressed = _pressed;
                            _pressed = null;
                            if (Math.Abs(info.pt.X - _downX) <= ClickTolerance && Math.Abs(info.pt.Y - _downY) <= ClickTolerance)
                                _clicked(pressed);
                            return (IntPtr)1;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _pressed = null;
                AppLog.Error("Mouse hook", ex);
            }
            return CallNextHookEx(_hook, code, message, data);
        }

        public void Dispose()
        {
            if (_hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEHOOKSTRUCT
        {
            public POINT pt;
            public IntPtr hwnd;
            public uint wHitTestCode;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();
    }
}
