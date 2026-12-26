using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;

namespace AdaptiveTranslator
{
    public sealed class SelectionCapture
    {
        private readonly Control _uiMarshal;
        private readonly int _currentPid;

        public SelectionCapture(Control uiMarshal)
        {
            _uiMarshal = uiMarshal;
            _currentPid = Process.GetCurrentProcess().Id;
        }

        public string CaptureSelectedText(AppConfig config, bool isManualTrigger)
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == IntPtr.Zero) return null;

            uint fgPid;
            NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
            if ((int)fgPid == _currentPid) return null;

            string procName = GetProcessNameSafe((int)fgPid);
            string className = GetWindowClassSafe(fg);

            if (!isManualTrigger && !string.IsNullOrEmpty(procName))
            {
                if (config.GetIgnoredAppsSet().Contains(procName))
                    return null;
            }

            // 1. Non-invasive UI Automation attempt (no clipboard touched!)
            string uiaText = TryGetSelectionViaUia();
            if (!string.IsNullOrWhiteSpace(uiaText))
                return uiaText;

            // 2. Skip automatic Ctrl+C fallback inside terminals/consoles (avoids accidental SIGINT)
            if (!isManualTrigger && IsConsoleOrExcludedForCopy(procName, className, config))
                return null;

            // On automatic selection, skip if Alt/Ctrl/Win are currently held down
            if (!isManualTrigger)
            {
                if (NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL)
                    || NativeMethods.IsKeyDown(NativeMethods.VK_MENU)
                    || NativeMethods.IsKeyDown(NativeMethods.VK_LWIN)
                    || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN))
                {
                    return null;
                }
            }
            else
            {
                // On manual hotkey (e.g. Ctrl+Shift+T), briefly wait for user to release modifiers
                WaitForModifiersReleased(350);
            }

            return TryGetSelectionViaClipboard();
        }

        private static bool IsConsoleOrExcludedForCopy(string procName, string className, AppConfig config)
        {
            if (string.Equals(className, "ConsoleWindowClass", StringComparison.OrdinalIgnoreCase)
                || string.Equals(className, "CASCADIA_HOSTING_WINDOW_CLASS", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrEmpty(procName) && config.GetExcludedCopySet().Contains(procName))
                return true;

            return false;
        }

        private static string GetProcessNameSafe(int pid)
        {
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    return p.ProcessName;
                }
            }
            catch
            {
                return "";
            }
        }

        private static string GetWindowClassSafe(IntPtr hwnd)
        {
            try
            {
                StringBuilder sb = new StringBuilder(128);
                int len = NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
                if (len > 0) return sb.ToString();
            }
            catch
            {
            }
            return "";
        }

        private static string TryGetSelectionViaUia()
        {
            try
            {
                AutomationElement focused = AutomationElement.FocusedElement;
                if (focused == null) return null;

                object patternObj;
                if (focused.TryGetCurrentPattern(TextPattern.Pattern, out patternObj))
                {
                    TextPattern textPattern = patternObj as TextPattern;
                    if (textPattern != null)
                    {
                        System.Windows.Automation.Text.TextPatternRange[] ranges = textPattern.GetSelection();
                        if (ranges != null && ranges.Length > 0)
                        {
                            StringBuilder sb = new StringBuilder();
                            foreach (System.Windows.Automation.Text.TextPatternRange range in ranges)
                            {
                                string chunk = range.GetText(4000);
                                if (!string.IsNullOrEmpty(chunk))
                                {
                                    if (sb.Length > 0) sb.AppendLine();
                                    sb.Append(chunk);
                                }
                            }
                            string result = sb.ToString().Trim();
                            if (result.Length > 0) return result;
                        }
                    }
                }
            }
            catch
            {
                // Many apps (browsers, Electron, PDF viewers, games) may not expose TextPattern reliably.
            }
            return null;
        }

        private sealed class ClipboardBackup
        {
            public bool HadData;
            public DataObject Snapshot;
        }

        private string TryGetSelectionViaClipboard()
        {
            ClipboardBackup backup = BackupClipboard();
            uint seqBefore = NativeMethods.GetClipboardSequenceNumber();

            SendCtrlC();

            bool changed = false;
            int waited = 0;
            while (waited < 280)
            {
                Thread.Sleep(20);
                waited += 20;
                if (NativeMethods.GetClipboardSequenceNumber() != seqBefore)
                {
                    changed = true;
                    break;
                }
            }

            if (!changed)
                return null;

            string captured = ReadClipboardTextSafe();

            // Give the OS/clipboard a brief moment before restoring original content
            Thread.Sleep(35);
            RestoreClipboard(backup);

            if (string.IsNullOrWhiteSpace(captured))
                return null;

            return captured;
        }

        private static void WaitForModifiersReleased(int maxWaitMs)
        {
            int waited = 0;
            while (waited < maxWaitMs)
            {
                if (!NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL)
                    && !NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT)
                    && !NativeMethods.IsKeyDown(NativeMethods.VK_MENU)
                    && !NativeMethods.IsKeyDown(NativeMethods.VK_LWIN)
                    && !NativeMethods.IsKeyDown(NativeMethods.VK_RWIN))
                {
                    break;
                }
                Thread.Sleep(15);
                waited += 15;
            }
        }

        private static void SendCtrlC()
        {
            NativeMethods.INPUT[] inputs = new NativeMethods.INPUT[4];
            inputs[0] = MakeKeyInput((ushort)NativeMethods.VK_CONTROL, 0);
            inputs[1] = MakeKeyInput((ushort)NativeMethods.VK_C, 0);
            inputs[2] = MakeKeyInput((ushort)NativeMethods.VK_C, NativeMethods.KEYEVENTF_KEYUP);
            inputs[3] = MakeKeyInput((ushort)NativeMethods.VK_CONTROL, NativeMethods.KEYEVENTF_KEYUP);
            NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        private static NativeMethods.INPUT MakeKeyInput(ushort vk, uint flags)
        {
            NativeMethods.INPUT input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.U.ki.wVk = vk;
            input.U.ki.wScan = 0;
            input.U.ki.dwFlags = flags;
            input.U.ki.time = 0;
            input.U.ki.dwExtraInfo = IntPtr.Zero;
            return input;
        }

        private ClipboardBackup BackupClipboard()
        {
            ClipboardBackup backup = new ClipboardBackup();
            RunOnSta(delegate
            {
                try
                {
                    if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    {
                        backup.Snapshot = new DataObject();
                        backup.Snapshot.SetData(DataFormats.UnicodeText, true, Clipboard.GetText(TextDataFormat.UnicodeText));
                        if (Clipboard.ContainsText(TextDataFormat.Html))
                            backup.Snapshot.SetData(DataFormats.Html, true, Clipboard.GetText(TextDataFormat.Html));
                        if (Clipboard.ContainsText(TextDataFormat.Rtf))
                            backup.Snapshot.SetData(DataFormats.Rtf, true, Clipboard.GetText(TextDataFormat.Rtf));
                        backup.HadData = true;
                    }
                    else if (Clipboard.ContainsFileDropList())
                    {
                        StringCollection files = Clipboard.GetFileDropList();
                        if (files != null && files.Count > 0)
                        {
                            backup.Snapshot = new DataObject();
                            backup.Snapshot.SetFileDropList(files);
                            backup.HadData = true;
                        }
                    }
                    else if (Clipboard.ContainsImage())
                    {
                        Image img = Clipboard.GetImage();
                        if (img != null)
                        {
                            backup.Snapshot = new DataObject();
                            backup.Snapshot.SetImage(new Bitmap(img));
                            img.Dispose();
                            backup.HadData = true;
                        }
                    }
                }
                catch
                {
                    backup.HadData = false;
                    backup.Snapshot = null;
                }
            });
            return backup;
        }

        private string ReadClipboardTextSafe()
        {
            string text = null;
            RunOnSta(delegate
            {
                for (int i = 0; i < 4; i++)
                {
                    try
                    {
                        if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                            text = Clipboard.GetText(TextDataFormat.UnicodeText);
                        else if (Clipboard.ContainsText())
                            text = Clipboard.GetText();
                        break;
                    }
                    catch
                    {
                        Thread.Sleep(15);
                    }
                }
            });
            return text;
        }

        private void RestoreClipboard(ClipboardBackup backup)
        {
            if (backup == null) return;
            RunOnSta(delegate
            {
                for (int i = 0; i < 4; i++)
                {
                    try
                    {
                        if (backup.HadData && backup.Snapshot != null)
                            Clipboard.SetDataObject(backup.Snapshot, true, 2, 15);
                        else
                            Clipboard.Clear();
                        break;
                    }
                    catch
                    {
                        Thread.Sleep(15);
                    }
                }
            });
        }

        private void RunOnSta(Action action)
        {
            if (_uiMarshal != null && _uiMarshal.IsHandleCreated && !_uiMarshal.IsDisposed)
            {
                if (_uiMarshal.InvokeRequired)
                    _uiMarshal.Invoke(action);
                else
                    action();
            }
            else
            {
                action();
            }
        }
    }
}
