using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AdaptiveTranslator
{
    public sealed class GlobalHooks : IDisposable
    {
        private const int HotkeyToggleId = 1001;
        private const int HotkeyTranslateId = 1002;
        private const int MinDragDistance = 6;
        private const uint MinDragDurationMs = 40;
        private const uint MaxDragDurationMs = 10000;

        private readonly Control _uiMarshal;
        private readonly HotkeyWindow _hotkeyWindow;

        private readonly NativeMethods.LowLevelHookProc _mouseProc;
        private readonly NativeMethods.LowLevelHookProc _keyboardProc;

        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _keyboardHook = IntPtr.Zero;

        private bool _isLeftDown;
        private Point _downPoint;
        private uint _downTime;
        private uint _lastClickUpTime;
        private Point _lastClickUpPoint;
        private int _clickCount;

        private volatile bool _isPopupVisible;
        private volatile bool _isPopupPinned;
        private Rectangle _popupBounds;
        private readonly object _boundsLock = new object();

        public event Action<Point, int> SelectionGesture;
        public event Action OutsideClick;
        public event Action ScrollOccurred;
        public event Action EscapePressed;
        public event Action ToggleHotkeyPressed;
        public event Action TranslateHotkeyPressed;

        public GlobalHooks(Control uiMarshal)
        {
            _uiMarshal = uiMarshal;
            _mouseProc = MouseHookCallback;
            _keyboardProc = KeyboardHookCallback;
            _hotkeyWindow = new HotkeyWindow(this);
        }

        public void InstallMouseHook()
        {
            if (_mouseHook != IntPtr.Zero) return;
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr mod = NativeMethods.GetModuleHandle(curModule.ModuleName);
                _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, mod, 0);
            }
        }

        public void UpdatePopupState(bool visible, Rectangle bounds, bool pinned)
        {
            _isPopupVisible = visible;
            _isPopupPinned = pinned;
            lock (_boundsLock)
            {
                _popupBounds = bounds;
            }

            if (visible)
                InstallKeyboardHook();
            else
                UninstallKeyboardHook();
        }

        public void RegisterHotkeys(string toggleHotkey, string translateHotkey)
        {
            UnregisterHotkeys();

            uint mod, vk;
            if (AppConfig.TryParseHotkey(toggleHotkey, out mod, out vk))
            {
                NativeMethods.RegisterHotKey(_hotkeyWindow.Handle, HotkeyToggleId, mod, vk);
            }

            if (AppConfig.TryParseHotkey(translateHotkey, out mod, out vk))
            {
                NativeMethods.RegisterHotKey(_hotkeyWindow.Handle, HotkeyTranslateId, mod, vk);
            }
        }

        public void UnregisterHotkeys()
        {
            if (_hotkeyWindow.Handle != IntPtr.Zero)
            {
                NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyToggleId);
                NativeMethods.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyTranslateId);
            }
        }

        private void InstallKeyboardHook()
        {
            if (_keyboardHook != IntPtr.Zero) return;
            using (Process curProcess = Process.GetCurrentProcess())
            using (ProcessModule curModule = curProcess.MainModule)
            {
                IntPtr mod = NativeMethods.GetModuleHandle(curModule.ModuleName);
                _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, mod, 0);
            }
        }

        private void UninstallKeyboardHook()
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }
        }

        private bool IsInsidePopup(Point pt)
        {
            if (!_isPopupVisible) return false;
            lock (_boundsLock)
            {
                return _popupBounds.Contains(pt);
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == NativeMethods.WM_LBUTTONDOWN
                    || msg == NativeMethods.WM_LBUTTONUP
                    || msg == NativeMethods.WM_RBUTTONDOWN
                    || msg == NativeMethods.WM_MBUTTONDOWN
                    || msg == NativeMethods.WM_MOUSEWHEEL
                    || msg == NativeMethods.WM_MOUSEHWHEEL)
                {
                    NativeMethods.MSLLHOOKSTRUCT info =
                        (NativeMethods.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.MSLLHOOKSTRUCT));
                    Point pt = new Point(info.pt.X, info.pt.Y);

                    if (msg == NativeMethods.WM_LBUTTONDOWN)
                    {
                        bool insidePopup = IsInsidePopup(pt);
                        if (_isPopupVisible && !_isPopupPinned && !insidePopup)
                        {
                            PostAction(delegate { if (OutsideClick != null) OutsideClick(); });
                        }

                        if (!insidePopup)
                        {
                            _isLeftDown = true;
                            _downPoint = pt;
                            _downTime = info.time;
                        }
                        else
                        {
                            _isLeftDown = false;
                        }
                    }
                    else if (msg == NativeMethods.WM_RBUTTONDOWN || msg == NativeMethods.WM_MBUTTONDOWN)
                    {
                        if (_isPopupVisible && !_isPopupPinned && !IsInsidePopup(pt))
                        {
                            PostAction(delegate { if (OutsideClick != null) OutsideClick(); });
                        }
                    }
                    else if (msg == NativeMethods.WM_MOUSEWHEEL || msg == NativeMethods.WM_MOUSEHWHEEL)
                    {
                        if (_isPopupVisible && !_isPopupPinned && !IsInsidePopup(pt))
                        {
                            PostAction(delegate { if (ScrollOccurred != null) ScrollOccurred(); });
                        }
                    }
                    else if (msg == NativeMethods.WM_LBUTTONUP)
                    {
                        if (_isLeftDown && !IsInsidePopup(pt))
                        {
                            _isLeftDown = false;
                            int dx = Math.Abs(pt.X - _downPoint.X);
                            int dy = Math.Abs(pt.Y - _downPoint.Y);
                            uint duration = info.time - _downTime;

                            bool isDrag = (dx >= MinDragDistance || dy >= MinDragDistance)
                                && duration >= MinDragDurationMs
                                && duration <= MaxDragDurationMs;

                            if (isDrag)
                            {
                                _clickCount = 0;
                                Point capturePt = pt;
                                PostAction(delegate { if (SelectionGesture != null) SelectionGesture(capturePt, 70); });
                            }
                            else
                            {
                                uint dblTime = NativeMethods.GetDoubleClickTime();
                                int dblX = Math.Max(4, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDOUBLECLK));
                                int dblY = Math.Max(4, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDOUBLECLK));

                                if (info.time - _lastClickUpTime <= dblTime
                                    && Math.Abs(pt.X - _lastClickUpPoint.X) <= dblX
                                    && Math.Abs(pt.Y - _lastClickUpPoint.Y) <= dblY)
                                {
                                    _clickCount++;
                                }
                                else
                                {
                                    _clickCount = 1;
                                }

                                _lastClickUpTime = info.time;
                                _lastClickUpPoint = pt;

                                if (_clickCount == 2 || _clickCount == 3)
                                {
                                    Point capturePt = pt;
                                    PostAction(delegate { if (SelectionGesture != null) SelectionGesture(capturePt, 110); });
                                }
                            }
                        }
                        else
                        {
                            _isLeftDown = false;
                        }
                    }
                }
            }

            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _isPopupVisible)
            {
                int msg = wParam.ToInt32();
                if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
                {
                    NativeMethods.KBDLLHOOKSTRUCT info =
                        (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));
                    if (info.vkCode == (uint)NativeMethods.VK_ESCAPE)
                    {
                        PostAction(delegate { if (EscapePressed != null) EscapePressed(); });
                    }
                }
            }
            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        private void OnHotkey(int id)
        {
            if (id == HotkeyToggleId)
            {
                if (ToggleHotkeyPressed != null) ToggleHotkeyPressed();
            }
            else if (id == HotkeyTranslateId)
            {
                if (TranslateHotkeyPressed != null) TranslateHotkeyPressed();
            }
        }

        private void PostAction(Action action)
        {
            try
            {
                if (_uiMarshal != null && _uiMarshal.IsHandleCreated && !_uiMarshal.IsDisposed)
                    _uiMarshal.BeginInvoke(action);
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            UninstallKeyboardHook();
            if (_mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            UnregisterHotkeys();
            _hotkeyWindow.DestroyHandle();
        }

        private sealed class HotkeyWindow : NativeWindow
        {
            private readonly GlobalHooks _owner;

            public HotkeyWindow(GlobalHooks owner)
            {
                _owner = owner;
                CreateParams cp = new CreateParams();
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WM_HOTKEY)
                {
                    _owner.OnHotkey(m.WParam.ToInt32());
                }
                base.WndProc(ref m);
            }
        }
    }
}
