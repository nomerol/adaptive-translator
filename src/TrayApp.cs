using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace AdaptiveTranslator
{
    public sealed class TrayApp : ApplicationContext
    {
        private readonly AppConfig _config;
        private readonly DeepLService _deepL;
        private readonly PopupForm _popup;
        private readonly SelectionCapture _capture;
        private readonly GlobalHooks _hooks;

        private readonly NotifyIcon _trayIcon;
        private readonly ToolStripMenuItem _toggleMenuItem;
        private readonly ToolStripMenuItem _translateMenuItem;
        private readonly Icon _iconEnabled;
        private readonly Icon _iconDisabled;

        private SettingsForm _settingsForm;
        private int _requestSeq;
        private int _captureBusy;
        private string _lastOriginal = "";
        private Point _lastAnchor;

        public TrayApp()
        {
            _config = AppConfig.Load();
            _deepL = new DeepLService();
            _popup = new PopupForm();
            // Ensure popup handle is created for STA marshaling
            IntPtr h = _popup.Handle;

            _capture = new SelectionCapture(_popup);
            _hooks = new GlobalHooks(_popup);

            _iconEnabled = CreateTrayIcon(true);
            _iconDisabled = CreateTrayIcon(false);

            ContextMenuStrip menu = new ContextMenuStrip();
            _toggleMenuItem = new ToolStripMenuItem();
            _toggleMenuItem.Click += delegate { ToggleEnabled(true); };

            _translateMenuItem = new ToolStripMenuItem();
            _translateMenuItem.Click += delegate { TriggerCapture(Cursor.Position, 0, true); };

            ToolStripMenuItem clipItem = new ToolStripMenuItem("Перевести из буфера обмена");
            clipItem.Click += delegate { TranslateClipboard(); };

            ToolStripMenuItem webItem = new ToolStripMenuItem("Открыть DeepL в браузере");
            webItem.Click += delegate
            {
                try { Process.Start("https://www.deepl.com/translator#en/" + _config.TargetLang.ToLowerInvariant() + "/"); } catch { }
            };

            ToolStripMenuItem settingsItem = new ToolStripMenuItem("Настройки...");
            settingsItem.Click += delegate { ShowSettings(); };

            ToolStripMenuItem exitItem = new ToolStripMenuItem("Выход");
            exitItem.Click += delegate { ExitApp(); };

            menu.Items.Add(_toggleMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_translateMenuItem);
            menu.Items.Add(clipItem);
            menu.Items.Add(webItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(settingsItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon = new NotifyIcon();
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.MouseClick += OnTrayMouseClick;

            _popup.StateChanged += SyncPopupBoundsToHooks;
            _popup.OpenSettingsRequested += ShowSettings;
            _popup.OpenInBrowserRequested += OpenCurrentInBrowser;
            _popup.RetryRequested += RetryLast;

            _hooks.SelectionGesture += OnSelectionGesture;
            _hooks.OutsideClick += delegate { _popup.HidePopup(); };
            _hooks.ScrollOccurred += delegate
            {
                if (_config.HideOnScroll) _popup.HidePopup();
            };
            _hooks.EscapePressed += delegate
            {
                if (_popup.Visible)
                {
                    _popup.Unpin();
                    _popup.HidePopup();
                }
            };
            _hooks.ToggleHotkeyPressed += delegate { ToggleEnabled(true); };
            _hooks.TranslateHotkeyPressed += delegate { TriggerCapture(Cursor.Position, 0, true); };

            _hooks.InstallMouseHook();
            _hooks.RegisterHotkeys(_config.ToggleHotkey, _config.TranslateHotkey);
            UpdateTrayState();

            if (!_config.FirstRunHintShown)
            {
                _config.FirstRunHintShown = true;
                _config.Save();
                _trayIcon.ShowBalloonTip(
                    3500,
                    "AdaptiveTranslator запущен",
                    "Выделите английский текст для перевода через DeepL. Левый клик по значку в трее — вкл/выкл.",
                    ToolTipIcon.Info);
            }
        }

        private void OnTrayMouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleEnabled(false);
            }
        }

        private void ToggleEnabled(bool showBalloon)
        {
            _config.Enabled = !_config.Enabled;
            _config.Save();
            if (!_config.Enabled)
                _popup.HidePopup();
            UpdateTrayState();

            if (showBalloon)
            {
                _trayIcon.ShowBalloonTip(
                    1500,
                    "AdaptiveTranslator",
                    _config.Enabled ? "Автоперевод включён" : "Автоперевод выключен",
                    ToolTipIcon.None);
            }
        }

        private void UpdateTrayState()
        {
            _trayIcon.Icon = _config.Enabled ? _iconEnabled : _iconDisabled;
            _trayIcon.Text = _config.Enabled
                ? "AdaptiveTranslator: Включено (DeepL)"
                : "AdaptiveTranslator: Выключено";

            _toggleMenuItem.Text = _config.Enabled
                ? "Включено (" + _config.ToggleHotkey + ")"
                : "Выключено (" + _config.ToggleHotkey + ")";
            _toggleMenuItem.Checked = _config.Enabled;

            _translateMenuItem.Text = "Перевести выделенное (" + _config.TranslateHotkey + ")";
        }

        private void OnSelectionGesture(Point anchor, int delayMs)
        {
            if (!_config.Enabled) return;
            TriggerCapture(anchor, delayMs, false);
        }

        private void TriggerCapture(Point anchor, int delayMs, bool isManualTrigger)
        {
            if (Interlocked.CompareExchange(ref _captureBusy, 1, 0) != 0)
                return;

            AppConfig snapshot = _config.Clone();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (delayMs > 0)
                        Thread.Sleep(delayMs);

                    string raw = _capture.CaptureSelectedText(snapshot, isManualTrigger);
                    string clean = TextDetector.CleanText(raw);
                    if (!TextDetector.ShouldTranslate(clean, snapshot, isManualTrigger))
                        return;

                    StartTranslationOnUi(clean, anchor, snapshot, false);
                }
                catch
                {
                }
                finally
                {
                    Interlocked.Exchange(ref _captureBusy, 0);
                }
            });
        }

        private void TranslateClipboard()
        {
            string raw = null;
            try
            {
                if (Clipboard.ContainsText(TextDataFormat.UnicodeText))
                    raw = Clipboard.GetText(TextDataFormat.UnicodeText);
                else if (Clipboard.ContainsText())
                    raw = Clipboard.GetText();
            }
            catch
            {
            }

            string clean = TextDetector.CleanText(raw);
            if (string.IsNullOrEmpty(clean))
            {
                _trayIcon.ShowBalloonTip(1800, "AdaptiveTranslator", "Буфер обмена пуст.", ToolTipIcon.Warning);
                return;
            }

            if (clean.Length > _config.MaxLength)
                clean = clean.Substring(0, _config.MaxLength);

            StartTranslationOnUi(clean, Cursor.Position, _config.Clone(), false);
        }

        private void StartTranslationOnUi(string text, Point anchor, AppConfig cfg, bool bypassCache)
        {
            int seq = Interlocked.Increment(ref _requestSeq);
            try
            {
                _popup.BeginInvoke((Action)delegate
                {
                    if (seq != Volatile.Read(ref _requestSeq)) return;
                    _lastOriginal = text;
                    _lastAnchor = anchor;
                    _popup.ShowLoading(text, anchor, cfg);
                });
            }
            catch
            {
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                TranslationResult result = _deepL.Translate(text, cfg, bypassCache);
                if (seq != Volatile.Read(ref _requestSeq)) return;

                try
                {
                    _popup.BeginInvoke((Action)delegate
                    {
                        if (seq != Volatile.Read(ref _requestSeq)) return;
                        _popup.ShowResult(text, result, cfg);
                    });
                }
                catch
                {
                }
            });
        }

        private void RetryLast()
        {
            if (string.IsNullOrWhiteSpace(_lastOriginal)) return;
            StartTranslationOnUi(_lastOriginal, _lastAnchor, _config.Clone(), true);
        }

        private void OpenCurrentInBrowser()
        {
            string text = _popup.CurrentOriginal;
            if (string.IsNullOrWhiteSpace(text)) text = _lastOriginal;
            string url = DeepLService.BuildWebTranslatorUrl(text, _config.TargetLang);
            try
            {
                Process.Start(url);
            }
            catch
            {
            }
        }

        private void ShowSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Activate();
                return;
            }

            _popup.HidePopup();
            _settingsForm = new SettingsForm(_config, _deepL);
            if (_settingsForm.ShowDialog() == DialogResult.OK)
            {
                AppConfig updated = _settingsForm.ResultConfig;
                _config.Enabled = updated.Enabled;
                _config.Provider = updated.Provider;
                _config.DeepLApiKey = updated.DeepLApiKey;
                _config.DeepLXUrl = updated.DeepLXUrl;
                _config.TargetLang = updated.TargetLang;
                _config.OnlyEnglishText = updated.OnlyEnglishText;
                _config.ShowOriginal = updated.ShowOriginal;
                _config.DarkTheme = updated.DarkTheme;
                _config.HideOnScroll = updated.HideOnScroll;
                _config.AutoHideSeconds = updated.AutoHideSeconds;
                _config.MinLength = updated.MinLength;
                _config.MaxLength = updated.MaxLength;
                _config.StartWithWindows = updated.StartWithWindows;
                _config.ToggleHotkey = updated.ToggleHotkey;
                _config.TranslateHotkey = updated.TranslateHotkey;
                _config.ExcludedCopyProcesses = updated.ExcludedCopyProcesses;
                _config.IgnoredApps = updated.IgnoredApps;

                _hooks.RegisterHotkeys(_config.ToggleHotkey, _config.TranslateHotkey);
                _popup.ApplyTheme(_config.DarkTheme);
                UpdateTrayState();
            }
            _settingsForm.Dispose();
            _settingsForm = null;
        }

        private void SyncPopupBoundsToHooks()
        {
            _hooks.UpdatePopupState(_popup.Visible, _popup.Bounds, _popup.IsPinned);
        }

        private void ExitApp()
        {
            _trayIcon.Visible = false;
            _hooks.Dispose();
            _popup.Close();
            _popup.Dispose();
            _iconEnabled.Dispose();
            _iconDisabled.Dispose();
            _trayIcon.Dispose();
            ExitThread();
        }

        private static Icon CreateTrayIcon(bool enabled)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                Color bg = enabled ? Color.FromArgb(15, 108, 232) : Color.FromArgb(100, 108, 122);
                using (GraphicsPath path = RoundedRect(new Rectangle(2, 2, 28, 28), 7))
                using (SolidBrush brush = new SolidBrush(bg))
                {
                    g.FillPath(brush, path);
                }

                using (Font font = new Font("Segoe UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush textBrush = new SolidBrush(enabled ? Color.White : Color.FromArgb(215, 220, 228)))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("D", font, textBrush, new RectangleF(2, 1, 28, 28), sf);
                }

                // Status dot in bottom-right corner
                Color dotColor = enabled ? Color.FromArgb(52, 211, 153) : Color.FromArgb(160, 168, 180);
                using (SolidBrush border = new SolidBrush(bg))
                using (SolidBrush dot = new SolidBrush(dotColor))
                {
                    g.FillEllipse(border, 20, 20, 11, 11);
                    g.FillEllipse(dot, 22, 22, 7, 7);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
        {
            int d = radius * 2;
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
