using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace AdaptiveTranslator
{
    public sealed class SettingsForm : Form
    {
        private readonly AppConfig _config;
        private readonly DeepLService _deepL;

        private CheckBox _enabledCheck;
        private CheckBox _onlyEnglishCheck;
        private CheckBox _showOriginalCheck;
        private CheckBox _darkThemeCheck;
        private CheckBox _hideOnScrollCheck;
        private CheckBox _startupCheck;

        private ComboBox _providerCombo;
        private TextBox _apiKeyBox;
        private Label _apiKeyHint;
        private TextBox _deeplxUrlBox;
        private Label _deeplxLabel;
        private Button _testBtn;
        private Label _testStatusLabel;

        private ComboBox _targetLangCombo;
        private NumericUpDown _minLenNum;
        private NumericUpDown _maxLenNum;
        private NumericUpDown _autoHideNum;

        private TextBox _toggleHotkeyBox;
        private TextBox _translateHotkeyBox;
        private TextBox _excludedCopyBox;
        private TextBox _ignoredAppsBox;

        public SettingsForm(AppConfig currentConfig, DeepLService deepL)
        {
            _config = currentConfig.Clone();
            _deepL = deepL;

            Text = "AdaptiveTranslator — Настройки";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.2f);
            ClientSize = new Size(510, 610);
            BackColor = Color.FromArgb(248, 250, 252);

            BuildUi();
            LoadValues();
            UpdateProviderControls();
        }

        private void BuildUi()
        {
            int margin = 16;
            int w = ClientSize.Width - margin * 2;
            int y = 12;

            // Group 1: DeepL
            GroupBox grpDeepL = CreateGroup("Переводчик DeepL", margin, y, w, 198);
            int gy = 24;

            Label lblProv = CreateLabel("Режим DeepL:", 14, gy + 3);
            _providerCombo = new ComboBox();
            _providerCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _providerCombo.Location = new Point(125, gy);
            _providerCombo.Width = grpDeepL.Width - 140;
            _providerCombo.Items.Add("DeepL Free (без ключа, oneshot)");
            _providerCombo.Items.Add("DeepL API (официальный ключ Free / Pro)");
            _providerCombo.Items.Add("Свой сервер DeepLX (URL)");
            _providerCombo.SelectedIndexChanged += delegate { UpdateProviderControls(); };
            grpDeepL.Controls.Add(lblProv);
            grpDeepL.Controls.Add(_providerCombo);
            gy += 32;

            Label lblKey = CreateLabel("Ключ DeepL API:", 14, gy + 3);
            _apiKeyBox = new TextBox();
            _apiKeyBox.Location = new Point(125, gy);
            _apiKeyBox.Width = grpDeepL.Width - 140;
            _apiKeyBox.UseSystemPasswordChar = false;
            grpDeepL.Controls.Add(lblKey);
            grpDeepL.Controls.Add(_apiKeyBox);
            gy += 24;

            LinkLabel apiLink = new LinkLabel();
            apiLink.Text = "Получить бесплатный ключ DeepL API (1 млн симв. единовременно)";
            apiLink.AutoSize = true;
            apiLink.Location = new Point(125, gy);
            apiLink.LinkClicked += delegate
            {
                try { Process.Start("https://www.deepl.com/pro-api"); } catch { }
            };
            _apiKeyHint = apiLink;
            grpDeepL.Controls.Add(apiLink);
            gy += 24;

            _deeplxLabel = CreateLabel("URL DeepLX:", 14, gy + 3);
            _deeplxUrlBox = new TextBox();
            _deeplxUrlBox.Location = new Point(125, gy);
            _deeplxUrlBox.Width = grpDeepL.Width - 140;
            grpDeepL.Controls.Add(_deeplxLabel);
            grpDeepL.Controls.Add(_deeplxUrlBox);
            gy += 32;

            _testBtn = new Button();
            _testBtn.Text = "Проверить DeepL";
            _testBtn.Location = new Point(14, gy);
            _testBtn.Size = new Size(138, 28);
            _testBtn.Click += OnTestDeepL;
            grpDeepL.Controls.Add(_testBtn);

            _testStatusLabel = new Label();
            _testStatusLabel.Location = new Point(160, gy + 5);
            _testStatusLabel.Size = new Size(grpDeepL.Width - 174, 42);
            _testStatusLabel.ForeColor = Color.FromArgb(71, 85, 105);
            _testStatusLabel.Text = "Нажмите для проверки перевода.";
            grpDeepL.Controls.Add(_testStatusLabel);

            Controls.Add(grpDeepL);
            y += grpDeepL.Height + 10;

            // Group 2: Behavior & Appearance
            GroupBox grpBeh = CreateGroup("Поведение и внешний вид", margin, y, w, 178);
            gy = 24;

            _enabledCheck = CreateCheck("Включить автоперевод при выделении текста", 14, gy);
            grpBeh.Controls.Add(_enabledCheck);
            gy += 25;

            _onlyEnglishCheck = CreateCheck("Реагировать только на английский / латинский текст", 14, gy);
            grpBeh.Controls.Add(_onlyEnglishCheck);
            gy += 25;

            _showOriginalCheck = CreateCheck("Показывать строку оригинала в окошке", 14, gy);
            grpBeh.Controls.Add(_showOriginalCheck);
            gy += 25;

            _darkThemeCheck = CreateCheck("Тёмная тема окошка перевода", 14, gy);
            grpBeh.Controls.Add(_darkThemeCheck);
            _hideOnScrollCheck = CreateCheck("Закрывать при прокрутке", 255, gy);
            grpBeh.Controls.Add(_hideOnScrollCheck);
            gy += 26;

            _startupCheck = CreateCheck("Запускать вместе с Windows", 14, gy);
            grpBeh.Controls.Add(_startupCheck);
            gy += 28;

            Label lblLang = CreateLabel("Переводить на:", 14, gy + 3);
            _targetLangCombo = new ComboBox();
            _targetLangCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _targetLangCombo.Location = new Point(118, gy);
            _targetLangCombo.Width = 72;
            _targetLangCombo.Items.AddRange(new object[] { "RU", "UK", "EN-US", "DE", "FR", "ES", "IT", "PL" });
            grpBeh.Controls.Add(lblLang);
            grpBeh.Controls.Add(_targetLangCombo);

            Label lblAutoHide = CreateLabel("Автоскрытие (сек, 0=нет):", 205, gy + 3);
            _autoHideNum = new NumericUpDown();
            _autoHideNum.Location = new Point(375, gy);
            _autoHideNum.Width = 65;
            _autoHideNum.Minimum = 0;
            _autoHideNum.Maximum = 300;
            grpBeh.Controls.Add(lblAutoHide);
            grpBeh.Controls.Add(_autoHideNum);

            Controls.Add(grpBeh);
            y += grpBeh.Height + 10;

            // Group 3: Hotkeys & Filter
            GroupBox grpHot = CreateGroup("Горячие клавиши и исключения", margin, y, w, 152);
            gy = 24;

            grpHot.Controls.Add(CreateLabel("Вкл / выкл фон:", 14, gy + 3));
            _toggleHotkeyBox = new TextBox();
            _toggleHotkeyBox.Location = new Point(132, gy);
            _toggleHotkeyBox.Width = 110;
            grpHot.Controls.Add(_toggleHotkeyBox);

            grpHot.Controls.Add(CreateLabel("Перевести:", 260, gy + 3));
            _translateHotkeyBox = new TextBox();
            _translateHotkeyBox.Location = new Point(340, gy);
            _translateHotkeyBox.Width = 122;
            grpHot.Controls.Add(_translateHotkeyBox);
            gy += 30;

            grpHot.Controls.Add(CreateLabel("Длина текста:", 14, gy + 3));
            _minLenNum = new NumericUpDown();
            _minLenNum.Location = new Point(132, gy);
            _minLenNum.Width = 58;
            _minLenNum.Minimum = 1;
            _minLenNum.Maximum = 500;
            grpHot.Controls.Add(_minLenNum);

            grpHot.Controls.Add(CreateLabel("—", 198, gy + 3));
            _maxLenNum = new NumericUpDown();
            _maxLenNum.Location = new Point(216, gy);
            _maxLenNum.Width = 70;
            _maxLenNum.Minimum = 10;
            _maxLenNum.Maximum = 10000;
            grpHot.Controls.Add(_maxLenNum);
            grpHot.Controls.Add(CreateLabel("символов", 294, gy + 3));
            gy += 30;

            grpHot.Controls.Add(CreateLabel("Без авто-Ctrl+C:", 14, gy + 3));
            _excludedCopyBox = new TextBox();
            _excludedCopyBox.Location = new Point(132, gy);
            _excludedCopyBox.Width = grpHot.Width - 146;
            grpHot.Controls.Add(_excludedCopyBox);
            gy += 29;

            grpHot.Controls.Add(CreateLabel("Игнор. программы:", 14, gy + 3));
            _ignoredAppsBox = new TextBox();
            _ignoredAppsBox.Location = new Point(132, gy);
            _ignoredAppsBox.Width = grpHot.Width - 146;
            grpHot.Controls.Add(_ignoredAppsBox);

            Controls.Add(grpHot);
            y += grpHot.Height + 12;

            // Footer buttons
            Button saveBtn = new Button();
            saveBtn.Text = "Сохранить";
            saveBtn.Size = new Size(110, 32);
            saveBtn.Location = new Point(ClientSize.Width - margin - 230, y);
            saveBtn.DialogResult = DialogResult.OK;
            saveBtn.Click += OnSaveClick;

            Button cancelBtn = new Button();
            cancelBtn.Text = "Отмена";
            cancelBtn.Size = new Size(110, 32);
            cancelBtn.Location = new Point(ClientSize.Width - margin - 110, y);
            cancelBtn.DialogResult = DialogResult.Cancel;

            Controls.Add(saveBtn);
            Controls.Add(cancelBtn);
            AcceptButton = saveBtn;
            CancelButton = cancelBtn;
        }

        private GroupBox CreateGroup(string title, int x, int y, int w, int h)
        {
            GroupBox g = new GroupBox();
            g.Text = title;
            g.Location = new Point(x, y);
            g.Size = new Size(w, h);
            return g;
        }

        private Label CreateLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y);
            return l;
        }

        private CheckBox CreateCheck(string text, int x, int y)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.Location = new Point(x, y);
            return c;
        }

        private void LoadValues()
        {
            _enabledCheck.Checked = _config.Enabled;
            _onlyEnglishCheck.Checked = _config.OnlyEnglishText;
            _showOriginalCheck.Checked = _config.ShowOriginal;
            _darkThemeCheck.Checked = _config.DarkTheme;
            _hideOnScrollCheck.Checked = _config.HideOnScroll;
            _startupCheck.Checked = _config.StartWithWindows;

            _providerCombo.SelectedIndex = Math.Max(0, Math.Min(2, _config.Provider));
            _apiKeyBox.Text = _config.DeepLApiKey;
            _deeplxUrlBox.Text = _config.DeepLXUrl;

            int langIdx = _targetLangCombo.Items.IndexOf(_config.TargetLang);
            _targetLangCombo.SelectedIndex = langIdx >= 0 ? langIdx : 0;

            _minLenNum.Value = Math.Max(_minLenNum.Minimum, Math.Min(_minLenNum.Maximum, _config.MinLength));
            _maxLenNum.Value = Math.Max(_maxLenNum.Minimum, Math.Min(_maxLenNum.Maximum, _config.MaxLength));
            _autoHideNum.Value = Math.Max(_autoHideNum.Minimum, Math.Min(_autoHideNum.Maximum, _config.AutoHideSeconds));

            _toggleHotkeyBox.Text = _config.ToggleHotkey;
            _translateHotkeyBox.Text = _config.TranslateHotkey;
            _excludedCopyBox.Text = _config.ExcludedCopyProcesses;
            _ignoredAppsBox.Text = _config.IgnoredApps;
        }

        private AppConfig CollectValues()
        {
            AppConfig cfg = _config.Clone();
            cfg.Enabled = _enabledCheck.Checked;
            cfg.OnlyEnglishText = _onlyEnglishCheck.Checked;
            cfg.ShowOriginal = _showOriginalCheck.Checked;
            cfg.DarkTheme = _darkThemeCheck.Checked;
            cfg.HideOnScroll = _hideOnScrollCheck.Checked;
            cfg.StartWithWindows = _startupCheck.Checked;

            cfg.Provider = _providerCombo.SelectedIndex;
            cfg.DeepLApiKey = _apiKeyBox.Text.Trim();
            cfg.DeepLXUrl = _deeplxUrlBox.Text.Trim();
            cfg.TargetLang = _targetLangCombo.SelectedItem != null ? _targetLangCombo.SelectedItem.ToString() : "RU";

            cfg.MinLength = (int)_minLenNum.Value;
            cfg.MaxLength = (int)_maxLenNum.Value;
            cfg.AutoHideSeconds = (int)_autoHideNum.Value;

            cfg.ToggleHotkey = _toggleHotkeyBox.Text.Trim();
            cfg.TranslateHotkey = _translateHotkeyBox.Text.Trim();
            cfg.ExcludedCopyProcesses = _excludedCopyBox.Text.Trim();
            cfg.IgnoredApps = _ignoredAppsBox.Text.Trim();
            cfg.Normalize();
            return cfg;
        }

        public AppConfig ResultConfig
        {
            get { return _config; }
        }

        private void UpdateProviderControls()
        {
            int idx = _providerCombo.SelectedIndex;
            _apiKeyBox.Enabled = (idx == 1);
            _apiKeyHint.Enabled = (idx == 1);
            _deeplxUrlBox.Enabled = (idx == 2);
            _deeplxLabel.Enabled = (idx == 2);
        }

        private void OnTestDeepL(object sender, EventArgs e)
        {
            AppConfig testCfg = CollectValues();
            _testBtn.Enabled = false;
            _testStatusLabel.ForeColor = Color.FromArgb(71, 85, 105);
            _testStatusLabel.Text = "Проверяю соединение с DeepL...";

            ThreadPool.QueueUserWorkItem(delegate
            {
                TranslationResult res = _deepL.Translate("Good morning", testCfg, true);
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        _testBtn.Enabled = true;
                        if (res.Success)
                        {
                            _testStatusLabel.ForeColor = Color.FromArgb(22, 128, 60);
                            _testStatusLabel.Text = "OK (" + res.EngineLabel + "): Good morning → " + res.TranslatedText;
                        }
                        else
                        {
                            _testStatusLabel.ForeColor = Color.FromArgb(190, 35, 35);
                            _testStatusLabel.Text = res.ErrorMessage;
                        }
                    });
                }
                catch
                {
                }
            });
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            AppConfig updated = CollectValues();
            _config.Enabled = updated.Enabled;
            _config.OnlyEnglishText = updated.OnlyEnglishText;
            _config.ShowOriginal = updated.ShowOriginal;
            _config.DarkTheme = updated.DarkTheme;
            _config.HideOnScroll = updated.HideOnScroll;
            _config.StartWithWindows = updated.StartWithWindows;
            _config.Provider = updated.Provider;
            _config.DeepLApiKey = updated.DeepLApiKey;
            _config.DeepLXUrl = updated.DeepLXUrl;
            _config.TargetLang = updated.TargetLang;
            _config.MinLength = updated.MinLength;
            _config.MaxLength = updated.MaxLength;
            _config.AutoHideSeconds = updated.AutoHideSeconds;
            _config.ToggleHotkey = updated.ToggleHotkey;
            _config.TranslateHotkey = updated.TranslateHotkey;
            _config.ExcludedCopyProcesses = updated.ExcludedCopyProcesses;
            _config.IgnoredApps = updated.IgnoredApps;
            _config.Normalize();
            _config.Save();
        }
    }
}
