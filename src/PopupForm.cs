using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AdaptiveTranslator
{
    public sealed class PopupForm : Form
    {
        private enum IconKind
        {
            Pin,
            Copy,
            Close
        }

        private sealed class Palette
        {
            public Color Bg;
            public Color HeaderBg;
            public Color Border;
            public Color Text;
            public Color Muted;
            public Color Accent;
            public Color HoverBg;
            public Color Error;
            public Color ButtonBg;
            public Color ButtonBorder;
            public Color Divider;
            public bool IsDark;

            public static Palette Create(bool dark)
            {
                Palette p = new Palette();
                p.IsDark = dark;
                if (dark)
                {
                    p.Bg = Color.FromArgb(30, 32, 40);
                    p.HeaderBg = Color.FromArgb(37, 40, 52);
                    p.Border = Color.FromArgb(62, 68, 88);
                    p.Text = Color.FromArgb(243, 244, 246);
                    p.Muted = Color.FromArgb(156, 163, 175);
                    p.Accent = Color.FromArgb(56, 165, 255);
                    p.HoverBg = Color.FromArgb(53, 58, 76);
                    p.Error = Color.FromArgb(252, 165, 165);
                    p.ButtonBg = Color.FromArgb(46, 51, 66);
                    p.ButtonBorder = Color.FromArgb(74, 82, 106);
                    p.Divider = Color.FromArgb(48, 53, 68);
                }
                else
                {
                    p.Bg = Color.FromArgb(255, 255, 255);
                    p.HeaderBg = Color.FromArgb(243, 246, 251);
                    p.Border = Color.FromArgb(208, 216, 229);
                    p.Text = Color.FromArgb(17, 24, 39);
                    p.Muted = Color.FromArgb(100, 116, 139);
                    p.Accent = Color.FromArgb(15, 108, 232);
                    p.HoverBg = Color.FromArgb(226, 232, 242);
                    p.Error = Color.FromArgb(210, 38, 38);
                    p.ButtonBg = Color.FromArgb(241, 245, 249);
                    p.ButtonBorder = Color.FromArgb(203, 213, 225);
                    p.Divider = Color.FromArgb(226, 232, 240);
                }
                return p;
            }
        }

        private readonly Panel _headerPanel;
        private readonly Label _badgeLabel;
        private readonly Label _langLabel;
        private readonly Panel _pinBtn;
        private readonly Panel _copyBtn;
        private readonly Panel _closeBtn;
        private readonly Panel _divider;
        private readonly Label _originalLabel;
        private readonly Panel _loadingBarHost;
        private readonly RichTextBox _bodyBox;
        private readonly FlowLayoutPanel _errorActions;
        private readonly Button _openSettingsBtn;
        private readonly Button _openWebBtn;
        private readonly Button _retryBtn;
        private readonly Label _toastLabel;

        private readonly Timer _animTimer;
        private readonly Timer _autoHideTimer;
        private readonly Timer _toastTimer;

        private Palette _palette;
        private float _scale = 1.0f;
        private bool _pinned;
        private bool _isLoading;
        private bool _isError;
        private int _animTick;
        private Point _anchorPoint;
        private string _currentOriginal = "";
        private string _currentTranslation = "";
        private string _targetLang = "RU";
        private bool _showOriginal = true;
        private bool _dragging;
        private Point _dragStartScreen;
        private Point _dragStartForm;
        private IconKind? _hoverIcon;

        public event Action OpenSettingsRequested;
        public event Action OpenInBrowserRequested;
        public event Action RetryRequested;
        public event Action StateChanged;

        public bool IsPinned
        {
            get { return _pinned; }
        }

        public string CurrentOriginal
        {
            get { return _currentOriginal; }
        }

        public string TargetLang
        {
            get { return _targetLang; }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeMethods.WS_EX_NOACTIVATE
                    | NativeMethods.WS_EX_TOOLWINDOW
                    | NativeMethods.WS_EX_TOPMOST;
                return cp;
            }
        }

        public PopupForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            KeyPreview = true;

            _palette = Palette.Create(true);

            _headerPanel = new Panel();
            _headerPanel.Dock = DockStyle.Top;
            _headerPanel.Cursor = Cursors.SizeAll;
            _headerPanel.MouseDown += OnHeaderMouseDown;
            _headerPanel.MouseMove += OnHeaderMouseMove;
            _headerPanel.MouseUp += OnHeaderMouseUp;

            _badgeLabel = new Label();
            _badgeLabel.Text = "DeepL";
            _badgeLabel.TextAlign = ContentAlignment.MiddleCenter;
            _badgeLabel.AutoSize = false;
            _badgeLabel.Cursor = Cursors.SizeAll;
            _badgeLabel.MouseDown += OnHeaderMouseDown;
            _badgeLabel.MouseMove += OnHeaderMouseMove;
            _badgeLabel.MouseUp += OnHeaderMouseUp;

            _langLabel = new Label();
            _langLabel.Text = "EN → RU";
            _langLabel.AutoSize = true;
            _langLabel.Cursor = Cursors.SizeAll;
            _langLabel.MouseDown += OnHeaderMouseDown;
            _langLabel.MouseMove += OnHeaderMouseMove;
            _langLabel.MouseUp += OnHeaderMouseUp;

            _toastLabel = new Label();
            _toastLabel.Text = "Скопировано";
            _toastLabel.AutoSize = true;
            _toastLabel.Visible = false;

            _pinBtn = CreateIconButton(IconKind.Pin, "Закрепить окно", OnPinClick);
            _copyBtn = CreateIconButton(IconKind.Copy, "Копировать перевод", OnCopyClick);
            _closeBtn = CreateIconButton(IconKind.Close, "Закрыть (Esc)", delegate { HidePopup(); });

            _headerPanel.Controls.Add(_badgeLabel);
            _headerPanel.Controls.Add(_langLabel);
            _headerPanel.Controls.Add(_toastLabel);
            _headerPanel.Controls.Add(_pinBtn);
            _headerPanel.Controls.Add(_copyBtn);
            _headerPanel.Controls.Add(_closeBtn);

            _divider = new Panel();
            _divider.Dock = DockStyle.Top;
            _divider.Height = 1;

            _originalLabel = new Label();
            _originalLabel.AutoSize = false;
            _originalLabel.UseMnemonic = false;

            _loadingBarHost = new Panel();
            _loadingBarHost.Visible = false;
            _loadingBarHost.Paint += OnLoadingBarPaint;

            _bodyBox = new RichTextBox();
            _bodyBox.BorderStyle = BorderStyle.None;
            _bodyBox.ReadOnly = true;
            _bodyBox.WordWrap = true;
            _bodyBox.ScrollBars = RichTextBoxScrollBars.Vertical;
            _bodyBox.DetectUrls = false;
            _bodyBox.ShortcutsEnabled = true;

            _errorActions = new FlowLayoutPanel();
            _errorActions.FlowDirection = FlowDirection.LeftToRight;
            _errorActions.WrapContents = true;
            _errorActions.AutoSize = false;
            _errorActions.Visible = false;

            _openSettingsBtn = CreateActionButton("Настройки DeepL", delegate
            {
                if (OpenSettingsRequested != null) OpenSettingsRequested();
            });
            _openWebBtn = CreateActionButton("Открыть в DeepL", delegate
            {
                if (OpenInBrowserRequested != null) OpenInBrowserRequested();
            });
            _retryBtn = CreateActionButton("Повторить", delegate
            {
                if (RetryRequested != null) RetryRequested();
            });

            _errorActions.Controls.Add(_openWebBtn);
            _errorActions.Controls.Add(_openSettingsBtn);
            _errorActions.Controls.Add(_retryBtn);

            Controls.Add(_errorActions);
            Controls.Add(_bodyBox);
            Controls.Add(_loadingBarHost);
            Controls.Add(_originalLabel);
            Controls.Add(_divider);
            Controls.Add(_headerPanel);

            _animTimer = new Timer();
            _animTimer.Interval = 30;
            _animTimer.Tick += OnAnimTick;

            _autoHideTimer = new Timer();
            _autoHideTimer.Tick += delegate
            {
                _autoHideTimer.Stop();
                if (!_pinned) HidePopup();
            };

            _toastTimer = new Timer();
            _toastTimer.Interval = 1300;
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                _toastLabel.Visible = false;
                _langLabel.Visible = true;
            };

            // Pre-create handle to inspect DPI safely
            IntPtr dummy = Handle;
            _scale = NativeMethods.GetScaleFactor(dummy);
            ApplyTheme(true);

            Paint += OnFormPaint;
            Move += delegate { NotifyStateChanged(); };
            SizeChanged += delegate { NotifyStateChanged(); };
            Resize += delegate { LayoutHeader(); };
        }

        private Panel CreateIconButton(IconKind kind, string tooltip, EventHandler onClick)
        {
            Panel p = new Panel();
            p.Tag = kind;
            p.Cursor = Cursors.Hand;
            p.BackColor = Color.Transparent;
            p.Paint += OnIconButtonPaint;
            p.Click += onClick;
            p.MouseEnter += delegate
            {
                _hoverIcon = kind;
                p.Invalidate();
            };
            p.MouseLeave += delegate
            {
                if (_hoverIcon == kind) _hoverIcon = null;
                p.Invalidate();
            };

            ToolTip tt = new ToolTip();
            tt.SetToolTip(p, tooltip);
            return p;
        }

        private Button CreateActionButton(string text, EventHandler onClick)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.FlatStyle = FlatStyle.Flat;
            btn.AutoSize = true;
            btn.Cursor = Cursors.Hand;
            btn.UseVisualStyleBackColor = false;
            btn.Margin = new Padding(0, 0, S(6), S(4));
            btn.Padding = new Padding(S(6), S(1), S(6), S(1));
            btn.Click += onClick;
            return btn;
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _scale);
        }

        public void ApplyTheme(bool dark)
        {
            _palette = Palette.Create(dark);
            BackColor = _palette.Bg;
            ForeColor = _palette.Text;

            _headerPanel.BackColor = _palette.HeaderBg;
            _divider.BackColor = _palette.Divider;

            _badgeLabel.BackColor = _palette.Accent;
            _badgeLabel.ForeColor = Color.White;
            _badgeLabel.Font = new Font("Segoe UI Semibold", 8.2f, FontStyle.Bold);

            _langLabel.ForeColor = _palette.Muted;
            _langLabel.BackColor = _palette.HeaderBg;
            _langLabel.Font = new Font("Segoe UI", 8.2f, FontStyle.Regular);

            _toastLabel.ForeColor = _palette.Accent;
            _toastLabel.BackColor = _palette.HeaderBg;
            _toastLabel.Font = new Font("Segoe UI Semibold", 8.2f, FontStyle.Bold);

            _originalLabel.ForeColor = _palette.Muted;
            _originalLabel.BackColor = _palette.Bg;
            _originalLabel.Font = new Font("Segoe UI", 8.5f, FontStyle.Italic);

            _bodyBox.BackColor = _palette.Bg;
            _bodyBox.ForeColor = _isError ? _palette.Error : _palette.Text;
            _bodyBox.Font = new Font("Segoe UI", 10.2f, FontStyle.Regular);

            _loadingBarHost.BackColor = _palette.Bg;
            _errorActions.BackColor = _palette.Bg;

            StyleActionButton(_openWebBtn, true);
            StyleActionButton(_openSettingsBtn, false);
            StyleActionButton(_retryBtn, false);

            NativeMethods.TrySetRoundedCorners(Handle, dark);

            _pinBtn.Invalidate();
            _copyBtn.Invalidate();
            _closeBtn.Invalidate();
            Invalidate();
        }

        private void StyleActionButton(Button btn, bool primary)
        {
            btn.Font = new Font("Segoe UI", 8.2f, primary ? FontStyle.Bold : FontStyle.Regular);
            if (primary)
            {
                btn.BackColor = _palette.Accent;
                btn.ForeColor = Color.White;
                btn.FlatAppearance.BorderColor = _palette.Accent;
            }
            else
            {
                btn.BackColor = _palette.ButtonBg;
                btn.ForeColor = _palette.Text;
                btn.FlatAppearance.BorderColor = _palette.ButtonBorder;
            }
            btn.FlatAppearance.BorderSize = 1;
        }

        public void ShowLoading(string originalText, Point anchor, AppConfig config)
        {
            _scale = NativeMethods.GetScaleFactor(Handle);
            _anchorPoint = anchor;
            _currentOriginal = originalText ?? "";
            _currentTranslation = "";
            _targetLang = (config.TargetLang ?? "RU").ToUpperInvariant();
            _showOriginal = config.ShowOriginal;
            _isLoading = true;
            _isError = false;
            _toastLabel.Visible = false;
            _langLabel.Visible = true;
            _langLabel.Text = "EN → " + _targetLang;
            _badgeLabel.Text = GetShortBadge(config.GetProvider());

            if (_palette.IsDark != config.DarkTheme)
                ApplyTheme(config.DarkTheme);
            else
                NativeMethods.TrySetRoundedCorners(Handle, config.DarkTheme);

            _bodyBox.ForeColor = _palette.Muted;
            _bodyBox.Text = "Перевожу через DeepL...";
            _loadingBarHost.Visible = true;
            _errorActions.Visible = false;
            _autoHideTimer.Stop();

            _animTick = 0;
            _animTimer.Start();

            LayoutContent(true);
            ShowNoActivate();
            NotifyStateChanged();
        }

        public void ShowResult(string originalText, TranslationResult result, AppConfig config)
        {
            _scale = NativeMethods.GetScaleFactor(Handle);
            _animTimer.Stop();
            _loadingBarHost.Visible = false;
            _isLoading = false;
            _currentOriginal = originalText ?? _currentOriginal;
            _targetLang = (config.TargetLang ?? "RU").ToUpperInvariant();
            _showOriginal = config.ShowOriginal;
            _badgeLabel.Text = string.IsNullOrEmpty(result.EngineLabel) ? "DeepL" : result.EngineLabel;

            if (result.Success)
            {
                _isError = false;
                _currentTranslation = result.TranslatedText ?? "";
                string src = string.IsNullOrEmpty(result.DetectedSourceLang) ? "AUTO" : result.DetectedSourceLang;
                string suffix = result.FromCache ? " • кэш" : "";
                _langLabel.Text = src + " → " + result.TargetLang + suffix;
                _bodyBox.ForeColor = _palette.Text;
                _bodyBox.Text = _currentTranslation;
                _errorActions.Visible = false;
            }
            else
            {
                _isError = true;
                _currentTranslation = "";
                _langLabel.Text = "Ошибка";
                _bodyBox.ForeColor = _palette.Error;
                _bodyBox.Text = string.IsNullOrEmpty(result.ErrorMessage) ? "Не удалось получить перевод." : result.ErrorMessage;
                _openSettingsBtn.Visible = result.SuggestApiKey;
                _errorActions.Visible = true;
            }

            LayoutContent(false);
            if (!Visible)
                ShowNoActivate();
            else
                KeepOnScreen();

            RestartAutoHideTimer(config.AutoHideSeconds);
            NotifyStateChanged();
        }

        public void HidePopup()
        {
            _animTimer.Stop();
            _autoHideTimer.Stop();
            _toastTimer.Stop();
            if (Visible)
            {
                Hide();
                NotifyStateChanged();
            }
        }

        public void Unpin()
        {
            if (_pinned)
            {
                _pinned = false;
                _pinBtn.Invalidate();
                NotifyStateChanged();
            }
        }

        private string GetShortBadge(DeepLProvider provider)
        {
            if (provider == DeepLProvider.DeepLApi) return "DeepL API";
            if (provider == DeepLProvider.DeepLXCustom) return "DeepLX";
            return "DeepL Free";
        }

        private void RestartAutoHideTimer(int seconds)
        {
            _autoHideTimer.Stop();
            if (seconds > 0 && !_pinned)
            {
                _autoHideTimer.Interval = seconds * 1000;
                _autoHideTimer.Start();
            }
        }

        private void LayoutContent(bool repositionToAnchor)
        {
            int padX = S(12);
            int padTop = S(8);
            int padBottom = S(10);
            int headerH = S(30);
            int minW = S(220);
            int maxW = S(420);
            int maxBodyH = S(290);

            string bodyText = _bodyBox.Text ?? "";
            string origPreview = BuildOriginalPreview(_currentOriginal);
            bool showOrig = _showOriginal && origPreview.Length > 0;

            // Measure desired width based on text content
            Size bodySingleLine = TextRenderer.MeasureText(
                bodyText,
                _bodyBox.Font,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);

            int desiredInnerW = bodySingleLine.Width + S(26);
            if (showOrig)
            {
                Size origSingle = TextRenderer.MeasureText(
                    origPreview,
                    _originalLabel.Font,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix);
                desiredInnerW = Math.Max(desiredInnerW, Math.Min(origSingle.Width + S(8), maxW - padX * 2));
            }
            if (_errorActions.Visible)
                desiredInnerW = Math.Max(desiredInnerW, S(310));
            if (_isLoading)
                desiredInnerW = Math.Max(desiredInnerW, S(240));

            int formW = Math.Max(minW, Math.Min(maxW, desiredInnerW + padX * 2));
            int innerW = formW - padX * 2;

            // Now measure wrapped height for the chosen width
            Size bodyWrapped = TextRenderer.MeasureText(
                bodyText,
                _bodyBox.Font,
                new Size(innerW - S(10), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);

            int lineH = _bodyBox.Font.Height;
            int bodyH = Math.Max(lineH + S(8), bodyWrapped.Height + S(10));
            if (bodyH > maxBodyH)
                bodyH = maxBodyH;

            _headerPanel.Height = headerH;
            _divider.Top = headerH;

            int y = headerH + 1 + padTop;

            if (showOrig)
            {
                _originalLabel.Visible = true;
                _originalLabel.Text = origPreview;
                Size origSize = TextRenderer.MeasureText(
                    origPreview,
                    _originalLabel.Font,
                    new Size(innerW, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                int maxOrigH = _originalLabel.Font.Height * 2 + S(2);
                int origH = Math.Min(maxOrigH, Math.Max(_originalLabel.Font.Height + S(2), origSize.Height + S(2)));
                _originalLabel.SetBounds(padX, y, innerW, origH);
                y += origH + S(5);
            }
            else
            {
                _originalLabel.Visible = false;
            }

            if (_loadingBarHost.Visible)
            {
                _loadingBarHost.SetBounds(padX, y, innerW, S(3));
                y += S(7);
            }

            _bodyBox.SetBounds(padX, y, innerW, bodyH);
            _bodyBox.ScrollBars = (bodyWrapped.Height + S(10) > maxBodyH)
                ? RichTextBoxScrollBars.Vertical
                : RichTextBoxScrollBars.None;
            y += bodyH;

            if (_errorActions.Visible)
            {
                y += S(8);
                _errorActions.SetBounds(padX, y, innerW, S(32));
                int prefH = _errorActions.GetPreferredSize(new Size(innerW, 0)).Height;
                _errorActions.Height = Math.Max(S(28), prefH);
                y += _errorActions.Height;
            }

            int formH = y + padBottom;
            Size = new Size(formW, formH);
            LayoutHeader();

            if (repositionToAnchor)
                PositionNear(_anchorPoint);
            else
                KeepOnScreen();
        }

        private void LayoutHeader()
        {
            int h = _headerPanel.Height;
            int iconSize = S(22);
            int rightX = _headerPanel.Width - S(6);

            _closeBtn.SetBounds(rightX - iconSize, (h - iconSize) / 2, iconSize, iconSize);
            rightX -= iconSize + S(2);
            _copyBtn.SetBounds(rightX - iconSize, (h - iconSize) / 2, iconSize, iconSize);
            rightX -= iconSize + S(2);
            _pinBtn.SetBounds(rightX - iconSize, (h - iconSize) / 2, iconSize, iconSize);

            Size badgePref = TextRenderer.MeasureText(_badgeLabel.Text, _badgeLabel.Font);
            int badgeW = Math.Max(S(46), badgePref.Width + S(8));
            int badgeH = S(18);
            _badgeLabel.SetBounds(S(10), (h - badgeH) / 2, badgeW, badgeH);

            int langX = _badgeLabel.Right + S(8);
            _langLabel.Location = new Point(langX, (h - _langLabel.Height) / 2);
            _toastLabel.Location = new Point(langX, (h - _toastLabel.Height) / 2);
        }

        private void PositionNear(Point anchor)
        {
            Screen screen = Screen.FromPoint(anchor);
            Rectangle work = screen.WorkingArea;
            int offsetX = S(14);
            int offsetY = S(18);

            int x = anchor.X + offsetX;
            int y = anchor.Y + offsetY;

            if (x + Width > work.Right - S(8))
                x = anchor.X - Width - offsetX;
            if (x < work.Left + S(8))
                x = work.Left + S(8);
            if (x + Width > work.Right - S(8))
                x = work.Right - Width - S(8);

            if (y + Height > work.Bottom - S(8))
                y = anchor.Y - Height - S(14);
            if (y < work.Top + S(8))
                y = work.Top + S(8);
            if (y + Height > work.Bottom - S(8))
                y = work.Bottom - Height - S(8);

            Location = new Point(x, y);
        }

        private void KeepOnScreen()
        {
            Screen screen = Screen.FromControl(this);
            Rectangle work = screen.WorkingArea;
            int x = Left;
            int y = Top;
            if (x + Width > work.Right - S(4)) x = work.Right - Width - S(4);
            if (y + Height > work.Bottom - S(4)) y = work.Bottom - Height - S(4);
            if (x < work.Left + S(4)) x = work.Left + S(4);
            if (y < work.Top + S(4)) y = work.Top + S(4);
            Location = new Point(x, y);
        }

        private void ShowNoActivate()
        {
            if (!IsHandleCreated)
            {
                IntPtr h = Handle;
            }

            NativeMethods.SetWindowPos(
                Handle,
                NativeMethods.HWND_TOPMOST,
                Left,
                Top,
                Width,
                Height,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            Visible = true;
            Invalidate(true);
        }

        private string BuildOriginalPreview(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string single = raw.Replace('\n', ' ').Replace('\r', ' ').Trim();
            while (single.Contains("  ")) single = single.Replace("  ", " ");
            if (single.Length > 140)
                single = single.Substring(0, 137) + "...";
            return single;
        }

        private void OnPinClick(object sender, EventArgs e)
        {
            _pinned = !_pinned;
            if (_pinned)
                _autoHideTimer.Stop();
            _pinBtn.Invalidate();
            NotifyStateChanged();
        }

        private void OnCopyClick(object sender, EventArgs e)
        {
            string toCopy = _isError ? _currentOriginal : _currentTranslation;
            if (string.IsNullOrEmpty(toCopy)) return;
            try
            {
                Clipboard.SetText(toCopy);
                _langLabel.Visible = false;
                _toastLabel.Visible = true;
                _toastTimer.Stop();
                _toastTimer.Start();
            }
            catch
            {
            }
        }

        private void OnHeaderMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragStartScreen = Cursor.Position;
            _dragStartForm = Location;
        }

        private void OnHeaderMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Point cur = Cursor.Position;
            Location = new Point(
                _dragStartForm.X + (cur.X - _dragStartScreen.X),
                _dragStartForm.Y + (cur.Y - _dragStartScreen.Y));
        }

        private void OnHeaderMouseUp(object sender, MouseEventArgs e)
        {
            _dragging = false;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            _animTick = (_animTick + 1) % 60;
            if (_loadingBarHost.Visible)
                _loadingBarHost.Invalidate();
        }

        private void OnLoadingBarPaint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = _loadingBarHost.Width;
            int h = _loadingBarHost.Height;
            using (SolidBrush bg = new SolidBrush(_palette.Divider))
            {
                g.FillRectangle(bg, 0, 0, w, h);
            }

            int barW = Math.Max(S(36), w / 3);
            float t = _animTick / 60.0f;
            int x = (int)((w + barW) * t) - barW;
            using (SolidBrush fg = new SolidBrush(_palette.Accent))
            {
                g.FillRectangle(fg, x, 0, barW, h);
            }
        }

        private void OnIconButtonPaint(object sender, PaintEventArgs e)
        {
            Panel p = (Panel)sender;
            IconKind kind = (IconKind)p.Tag;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            bool hovered = (_hoverIcon == kind);
            bool activePin = (kind == IconKind.Pin && _pinned);

            if (hovered || activePin)
            {
                Color bg = activePin
                    ? Color.FromArgb(45, _palette.Accent.R, _palette.Accent.G, _palette.Accent.B)
                    : (kind == IconKind.Close ? Color.FromArgb(196, 43, 28) : _palette.HoverBg);
                using (SolidBrush b = new SolidBrush(bg))
                {
                    g.FillRectangle(b, 0, 0, p.Width, p.Height);
                }
            }

            Color fg = activePin
                ? _palette.Accent
                : (hovered && kind == IconKind.Close ? Color.White : _palette.Muted);

            float cx = p.Width / 2.0f;
            float cy = p.Height / 2.0f;
            float r = S(5);

            using (Pen pen = new Pen(fg, Math.Max(1.3f, 1.4f * _scale)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;

                if (kind == IconKind.Close)
                {
                    g.DrawLine(pen, cx - r + 1, cy - r + 1, cx + r - 1, cy + r - 1);
                    g.DrawLine(pen, cx + r - 1, cy - r + 1, cx - r + 1, cy + r - 1);
                }
                else if (kind == IconKind.Copy)
                {
                    float off = S(2);
                    g.DrawRectangle(pen, cx - r + off, cy - r, r * 1.45f, r * 1.45f);
                    g.DrawLine(pen, cx - r, cy - r + off, cx - r, cy + r);
                    g.DrawLine(pen, cx - r, cy + r, cx + r - off, cy + r);
                }
                else if (kind == IconKind.Pin)
                {
                    if (_pinned)
                    {
                        using (SolidBrush pinFill = new SolidBrush(fg))
                        {
                            g.FillEllipse(pinFill, cx - S(3), cy - r, S(6), S(6));
                        }
                        g.DrawLine(pen, cx, cy + 1, cx, cy + r + 1);
                    }
                    else
                    {
                        g.DrawEllipse(pen, cx - S(3), cy - r, S(6), S(6));
                        g.DrawLine(pen, cx, cy + 1, cx, cy + r + 1);
                    }
                }
            }
        }

        private void OnFormPaint(object sender, PaintEventArgs e)
        {
            using (Pen pen = new Pen(_palette.Border, 1))
            {
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            }
        }

        private void NotifyStateChanged()
        {
            if (StateChanged != null)
                StateChanged();
        }
    }
}
