using System;
using System.Text.RegularExpressions;

namespace AdaptiveTranslator
{
    public static class TextDetector
    {
        private static readonly Regex UrlRegex = new Regex(
            @"^(https?://|ftp://|www\.)\S+$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex EmailRegex = new Regex(
            @"^[^@\s]+@[^@\s]+\.[^@\s]+$",
            RegexOptions.Compiled);

        private static readonly Regex WindowsPathRegex = new Regex(
            @"^([a-zA-Z]:\\|\\\\)[^\r\n]+$",
            RegexOptions.Compiled);

        private static readonly Regex GuidRegex = new Regex(
            @"^\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?$",
            RegexOptions.Compiled);

        private static readonly Regex MultiBlankRegex = new Regex(
            @"(\r?\n[ \t]*){3,}",
            RegexOptions.Compiled);

        private static readonly Regex HorizontalSpacesRegex = new Regex(
            @"[ \t]{2,}",
            RegexOptions.Compiled);

        public static string CleanText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            string text = raw.Replace("\r\n", "\n").Replace("\r", "\n");
            text = text.Replace('\u00A0', ' ');
            text = text.Trim();
            if (text.Length == 0) return string.Empty;

            // Normalize excessive blank lines while preserving paragraph breaks
            text = MultiBlankRegex.Replace(text, "\n\n");

            // Collapse multiple spaces within each line
            string[] lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = HorizontalSpacesRegex.Replace(lines[i].Trim(), " ");
            }
            return string.Join("\n", lines).Trim();
        }

        public static bool ShouldTranslate(string text, AppConfig config, bool isManualTrigger)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;

            if (text.Length < config.MinLength) return false;
            if (text.Length > config.MaxLength) return false;

            // Reject pure URLs, emails, paths, GUIDs for automatic triggers
            if (!isManualTrigger)
            {
                if (UrlRegex.IsMatch(text)) return false;
                if (EmailRegex.IsMatch(text)) return false;
                if (WindowsPathRegex.IsMatch(text)) return false;
                if (GuidRegex.IsMatch(text)) return false;
            }

            int latinCount = 0;
            int cyrillicCount = 0;
            int otherLetterCount = 0;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z'))
                {
                    latinCount++;
                }
                else if (ch >= '\u00C0' && ch <= '\u024F')
                {
                    // Extended Latin letters (French/German/Spanish/etc.)
                    latinCount++;
                }
                else if ((ch >= '\u0400' && ch <= '\u04FF') || (ch >= '\u0500' && ch <= '\u052F'))
                {
                    cyrillicCount++;
                }
                else if (char.IsLetter(ch))
                {
                    otherLetterCount++;
                }
            }

            int totalLetters = latinCount + cyrillicCount + otherLetterCount;
            if (totalLetters == 0) return false;

            string target = (config.TargetLang ?? "RU").ToUpperInvariant();
            bool targetIsRussian = target == "RU";

            if (config.OnlyEnglishText && !isManualTrigger)
            {
                if (latinCount == 0) return false;
                // Do not pop up when user selects predominantly Russian text
                if (cyrillicCount > 0 && cyrillicCount * 4 >= totalLetters) return false;
                if (otherLetterCount > latinCount) return false;
                return true;
            }

            // Even if OnlyEnglishText is off, avoid auto-translating pure Russian into Russian
            if (!isManualTrigger && targetIsRussian && cyrillicCount > 0 && latinCount == 0 && otherLetterCount == 0)
            {
                return false;
            }

            return true;
        }

        public static bool LooksLikePureEnglish(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            int asciiLatin = 0;
            int extendedLatin = 0;
            int otherLetters = 0;

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z'))
                    asciiLatin++;
                else if (ch >= '\u00C0' && ch <= '\u024F')
                    extendedLatin++;
                else if (char.IsLetter(ch))
                    otherLetters++;
            }

            return asciiLatin > 0 && extendedLatin == 0 && otherLetters == 0;
        }
    }
}
