using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AdaptiveTranslator
{
    public enum DeepLProvider
    {
        DeepLFreeOneshot = 0,
        DeepLApi = 1,
        DeepLXCustom = 2
    }

    public sealed class AppConfig
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValueName = "AdaptiveTranslator";

        public bool Enabled { get; set; }
        public int Provider { get; set; }
        public string DeepLApiKey { get; set; }
        public string DeepLXUrl { get; set; }
        public string TargetLang { get; set; }
        public bool OnlyEnglishText { get; set; }
        public bool ShowOriginal { get; set; }
        public bool DarkTheme { get; set; }
        public bool HideOnScroll { get; set; }
        public int AutoHideSeconds { get; set; }
        public int MinLength { get; set; }
        public int MaxLength { get; set; }
        public bool StartWithWindows { get; set; }
        public bool FirstRunHintShown { get; set; }
        public string ToggleHotkey { get; set; }
        public string TranslateHotkey { get; set; }
        public string ExcludedCopyProcesses { get; set; }
        public string IgnoredApps { get; set; }

        public AppConfig()
        {
            Enabled = true;
            Provider = (int)DeepLProvider.DeepLFreeOneshot;
            DeepLApiKey = "";
            DeepLXUrl = "http://127.0.0.1:1188/translate";
            TargetLang = "RU";
            OnlyEnglishText = true;
            ShowOriginal = true;
            DarkTheme = true;
            HideOnScroll = true;
            AutoHideSeconds = 0;
            MinLength = 1;
            MaxLength = 2500;
            StartWithWindows = false;
            FirstRunHintShown = false;
            ToggleHotkey = "Ctrl+Alt+D";
            TranslateHotkey = "Ctrl+Shift+T";
            ExcludedCopyProcesses = "cmd,powershell,pwsh,windowsterminal,conhost,mintty,alacritty,wezterm-gui,putty,wt";
            IgnoredApps = "";
        }

        public DeepLProvider GetProvider()
        {
            if (Provider == (int)DeepLProvider.DeepLApi) return DeepLProvider.DeepLApi;
            if (Provider == (int)DeepLProvider.DeepLXCustom) return DeepLProvider.DeepLXCustom;
            return DeepLProvider.DeepLFreeOneshot;
        }

        public AppConfig Clone()
        {
            return (AppConfig)MemberwiseClone();
        }

        public HashSet<string> GetExcludedCopySet()
        {
            return ParseProcessList(ExcludedCopyProcesses);
        }

        public HashSet<string> GetIgnoredAppsSet()
        {
            return ParseProcessList(IgnoredApps);
        }

        private static HashSet<string> ParseProcessList(string raw)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(raw)) return set;

            string[] parts = raw.Split(new char[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                string name = part.Trim();
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    name = name.Substring(0, name.Length - 4);
                if (name.Length > 0)
                    set.Add(name);
            }
            return set;
        }

        public static string GetConfigDirectory()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "AdaptiveTranslator");
        }

        public static string GetConfigPath()
        {
            return Path.Combine(GetConfigDirectory(), "config.json");
        }

        public static AppConfig Load()
        {
            AppConfig cfg = new AppConfig();
            try
            {
                string path = GetConfigPath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    AppConfig loaded = ser.Deserialize<AppConfig>(json);
                    if (loaded != null)
                        cfg = loaded;
                }
            }
            catch
            {
                cfg = new AppConfig();
            }

            cfg.Normalize();
            return cfg;
        }

        public void Normalize()
        {
            if (DeepLApiKey == null) DeepLApiKey = "";
            if (string.IsNullOrWhiteSpace(DeepLXUrl)) DeepLXUrl = "http://127.0.0.1:1188/translate";
            if (string.IsNullOrWhiteSpace(TargetLang)) TargetLang = "RU";
            TargetLang = TargetLang.Trim().ToUpperInvariant();
            if (MinLength < 1) MinLength = 1;
            if (MaxLength < MinLength) MaxLength = Math.Max(MinLength, 2500);
            if (MaxLength > 10000) MaxLength = 10000;
            if (AutoHideSeconds < 0) AutoHideSeconds = 0;
            if (AutoHideSeconds > 300) AutoHideSeconds = 300;
            if (ExcludedCopyProcesses == null) ExcludedCopyProcesses = "";
            if (IgnoredApps == null) IgnoredApps = "";
            if (ToggleHotkey == null) ToggleHotkey = "Ctrl+Alt+D";
            if (TranslateHotkey == null) TranslateHotkey = "Ctrl+Shift+T";
        }

        public void Save()
        {
            Normalize();
            try
            {
                string dir = GetConfigDirectory();
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                JavaScriptSerializer ser = new JavaScriptSerializer();
                string json = PrettyJson(ser.Serialize(this));
                File.WriteAllText(GetConfigPath(), json, new UTF8Encoding(false));
            }
            catch
            {
            }

            ApplyStartupSetting(StartWithWindows);
        }

        public static void ApplyStartupSetting(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        string exePath = Application.ExecutablePath;
                        key.SetValue(RunValueName, "\"" + exePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue(RunValueName, false);
                    }
                }
            }
            catch
            {
            }
        }

        public static bool TryParseHotkey(string text, out uint modifiers, out uint vk)
        {
            modifiers = 0;
            vk = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string[] parts = text.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in parts)
            {
                string token = raw.Trim().ToUpperInvariant();
                if (token == "CTRL" || token == "CONTROL")
                    modifiers |= NativeMethods.MOD_CONTROL;
                else if (token == "ALT")
                    modifiers |= NativeMethods.MOD_ALT;
                else if (token == "SHIFT")
                    modifiers |= NativeMethods.MOD_SHIFT;
                else if (token == "WIN")
                    modifiers |= NativeMethods.MOD_WIN;
                else
                {
                    Keys parsed;
                    if (Enum.TryParse<Keys>(token, true, out parsed) && parsed != Keys.None)
                    {
                        vk = (uint)parsed;
                    }
                    else if (token.Length == 1 && token[0] >= 'A' && token[0] <= 'Z')
                    {
                        vk = (uint)token[0];
                    }
                    else if (token.Length == 1 && token[0] >= '0' && token[0] <= '9')
                    {
                        vk = (uint)token[0];
                    }
                    else
                    {
                        return false;
                    }
                }
            }

            if (vk == 0) return false;
            modifiers |= NativeMethods.MOD_NOREPEAT;
            return true;
        }

        private static string PrettyJson(string json)
        {
            StringBuilder sb = new StringBuilder();
            bool inQuotes = false;
            bool escaped = false;
            int indent = 0;

            foreach (char ch in json)
            {
                if (escaped)
                {
                    sb.Append(ch);
                    escaped = false;
                    continue;
                }

                if (ch == '\\' && inQuotes)
                {
                    sb.Append(ch);
                    escaped = true;
                    continue;
                }

                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    sb.Append(ch);
                    continue;
                }

                if (inQuotes)
                {
                    sb.Append(ch);
                    continue;
                }

                if (ch == '{' || ch == '[')
                {
                    sb.Append(ch);
                    sb.AppendLine();
                    indent++;
                    sb.Append(' ', indent * 2);
                }
                else if (ch == '}' || ch == ']')
                {
                    sb.AppendLine();
                    indent = Math.Max(0, indent - 1);
                    sb.Append(' ', indent * 2);
                    sb.Append(ch);
                }
                else if (ch == ',')
                {
                    sb.Append(ch);
                    sb.AppendLine();
                    sb.Append(' ', indent * 2);
                }
                else if (ch == ':')
                {
                    sb.Append(": ");
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }
    }
}
