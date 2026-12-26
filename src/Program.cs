using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AdaptiveTranslator
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            DeepLService.EnsureTls();

            // Optional CLI diagnostic mode: AdaptiveTranslator.exe --test-deepl "Hello world"
            if (args != null && args.Length >= 1 && string.Equals(args[0], "--test-deepl", StringComparison.OrdinalIgnoreCase))
            {
                string sample = args.Length >= 2 ? args[1] : "Hello world";
                AppConfig cfg = AppConfig.Load();
                DeepLService svc = new DeepLService();
                TranslationResult res = svc.Translate(sample, cfg, true);
                string report = res.Success
                    ? "OK | " + res.EngineLabel + " | " + res.DetectedSourceLang + " -> " + res.TargetLang + " | " + res.TranslatedText
                    : "FAIL | " + res.EngineLabel + " | " + res.ErrorMessage;
                try
                {
                    string logPath = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "deepl_test.txt");
                    File.WriteAllText(logPath, report, new UTF8Encoding(false));
                }
                catch
                {
                }
                return;
            }

            NativeMethods.TryEnablePerMonitorDpi();

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Local\AdaptiveTranslator_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                    return;

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }
    }
}
