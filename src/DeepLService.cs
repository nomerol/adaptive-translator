using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web;
using System.Web.Script.Serialization;

namespace AdaptiveTranslator
{
    public sealed class TranslationResult
    {
        public bool Success { get; set; }
        public string TranslatedText { get; set; }
        public string DetectedSourceLang { get; set; }
        public string TargetLang { get; set; }
        public string EngineLabel { get; set; }
        public string ErrorMessage { get; set; }
        public bool FromCache { get; set; }
        public bool SuggestApiKey { get; set; }

        public static TranslationResult Ok(string text, string sourceLang, string targetLang, string engineLabel, bool fromCache)
        {
            TranslationResult r = new TranslationResult();
            r.Success = true;
            r.TranslatedText = text ?? "";
            r.DetectedSourceLang = string.IsNullOrEmpty(sourceLang) ? "EN" : sourceLang.ToUpperInvariant();
            r.TargetLang = (targetLang ?? "RU").ToUpperInvariant();
            r.EngineLabel = engineLabel;
            r.FromCache = fromCache;
            return r;
        }

        public static TranslationResult Fail(string error, string engineLabel, bool suggestApiKey)
        {
            TranslationResult r = new TranslationResult();
            r.Success = false;
            r.ErrorMessage = error;
            r.EngineLabel = engineLabel;
            r.SuggestApiKey = suggestApiKey;
            return r;
        }
    }

    public sealed class DeepLService
    {
        private const string OneshotEndpoint = "https://oneshot-free.www.deepl.com/v1/translate";
        private const string FreeApiEndpoint = "https://api-free.deepl.com/v2/translate";
        private const string ProApiEndpoint = "https://api.deepl.com/v2/translate";
        private const int MaxCacheEntries = 300;
        private const int RequestTimeoutMs = 10000;

        private readonly object _cacheLock = new object();
        private readonly Dictionary<string, TranslationResult> _cache = new Dictionary<string, TranslationResult>(StringComparer.Ordinal);
        private readonly LinkedList<string> _lru = new LinkedList<string>();

        public static void EnsureTls()
        {
            try
            {
                // TLS 1.2 | TLS 1.3 (if OS supports 12288)
                ServicePointManager.SecurityProtocol =
                    SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
            }
            catch
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                }
                catch
                {
                }
            }
            ServicePointManager.DefaultConnectionLimit = 8;
        }

        public TranslationResult Translate(string text, AppConfig config, bool bypassCache)
        {
            if (string.IsNullOrWhiteSpace(text))
                return TranslationResult.Fail("Пустой текст для перевода.", "DeepL", false);

            DeepLProvider provider = config.GetProvider();
            string targetLang = (config.TargetLang ?? "RU").ToUpperInvariant();
            string cacheKey = ((int)provider).ToString() + "|" + targetLang + "|" + text;

            if (!bypassCache)
            {
                TranslationResult cached = GetFromCache(cacheKey);
                if (cached != null)
                {
                    return TranslationResult.Ok(
                        cached.TranslatedText,
                        cached.DetectedSourceLang,
                        cached.TargetLang,
                        cached.EngineLabel,
                        true);
                }
            }

            TranslationResult result;
            switch (provider)
            {
                case DeepLProvider.DeepLApi:
                    result = TranslateOfficialApi(text, targetLang, config.DeepLApiKey, config.OnlyEnglishText);
                    break;
                case DeepLProvider.DeepLXCustom:
                    result = TranslateCustomDeepLX(text, targetLang, config.DeepLXUrl);
                    break;
                default:
                    result = TranslateOneshotFree(text, targetLang, config.OnlyEnglishText);
                    break;
            }

            if (result.Success && !string.IsNullOrEmpty(result.TranslatedText))
            {
                PutInCache(cacheKey, result);
            }

            return result;
        }

        public static string BuildWebTranslatorUrl(string text, string targetLang)
        {
            string target = (targetLang ?? "ru").ToLowerInvariant();
            string source = TextDetector.LooksLikePureEnglish(text) ? "en" : "auto";
            string encoded = Uri.EscapeDataString(text ?? "");
            return "https://www.deepl.com/translator#" + source + "/" + target + "/" + encoded;
        }

        private TranslationResult GetFromCache(string key)
        {
            lock (_cacheLock)
            {
                TranslationResult value;
                if (_cache.TryGetValue(key, out value))
                {
                    _lru.Remove(key);
                    _lru.AddFirst(key);
                    return value;
                }
                return null;
            }
        }

        private void PutInCache(string key, TranslationResult value)
        {
            lock (_cacheLock)
            {
                if (_cache.ContainsKey(key))
                {
                    _lru.Remove(key);
                    _lru.AddFirst(key);
                    _cache[key] = value;
                    return;
                }

                _cache[key] = value;
                _lru.AddFirst(key);

                while (_lru.Count > MaxCacheEntries)
                {
                    LinkedListNode<string> last = _lru.Last;
                    if (last == null) break;
                    _cache.Remove(last.Value);
                    _lru.RemoveLast();
                }
            }
        }

        private static TranslationResult TranslateOfficialApi(string text, string targetLang, string apiKey, bool preferEnglish)
        {
            string engine = "DeepL API";
            string key = (apiKey ?? "").Trim();
            if (key.Length == 0)
            {
                return TranslationResult.Fail(
                    "Не указан ключ DeepL API. Откройте настройки и вставьте ключ DeepL API Free/Pro.",
                    engine,
                    true);
            }

            bool isFree = key.EndsWith(":fx", StringComparison.OrdinalIgnoreCase);
            string endpoint = isFree ? FreeApiEndpoint : ProApiEndpoint;
            engine = isFree ? "DeepL API Free" : "DeepL API Pro";

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["text"] = new string[] { text };
            payload["target_lang"] = targetLang;
            if (preferEnglish && TextDetector.LooksLikePureEnglish(text))
            {
                payload["source_lang"] = "EN";
            }

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string jsonBody = ser.Serialize(payload);

            try
            {
                string responseJson = PostJson(
                    endpoint,
                    jsonBody,
                    "DeepL-Auth-Key " + key,
                    null);

                Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(responseJson);
                object translationsObj;
                if (root == null || !root.TryGetValue("translations", out translationsObj))
                    return TranslationResult.Fail("Неожиданный ответ от DeepL API.", engine, false);

                object[] items = ToObjectArray(translationsObj);
                if (items == null || items.Length == 0)
                    return TranslationResult.Fail("DeepL API вернул пустой результат.", engine, false);

                Dictionary<string, object> first = items[0] as Dictionary<string, object>;
                if (first == null)
                    return TranslationResult.Fail("Не удалось разобрать ответ DeepL API.", engine, false);

                string translated = GetString(first, "text");
                string detected = GetString(first, "detected_source_language");
                if (string.IsNullOrEmpty(translated))
                    return TranslationResult.Fail("DeepL API вернул пустой перевод.", engine, false);

                return TranslationResult.Ok(translated, detected, targetLang, engine, false);
            }
            catch (WebException ex)
            {
                return HandleWebException(ex, engine, true);
            }
            catch (Exception ex)
            {
                return TranslationResult.Fail("Ошибка DeepL API: " + ex.Message, engine, false);
            }
        }

        private static TranslationResult TranslateOneshotFree(string text, string targetLang, bool preferEnglish)
        {
            string engine = "DeepL Free";
            // DeepL oneshot endpoint is case-sensitive and requires lowercase language codes (e.g. "ru", not "RU").
            string lowerTarget = (targetLang ?? "ru").ToLowerInvariant();

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["text"] = new string[] { text };
            payload["target_lang"] = lowerTarget;

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string jsonBody = ser.Serialize(payload);

            try
            {
                string responseJson = PostJson(
                    OneshotEndpoint,
                    jsonBody,
                    null,
                    "DeepL/25.1");

                Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(responseJson);
                object translationsObj;
                if (root == null || !root.TryGetValue("translations", out translationsObj))
                    return TranslationResult.Fail("Неожиданный ответ от DeepL Free.", engine, true);

                object[] items = ToObjectArray(translationsObj);
                if (items == null || items.Length == 0)
                    return TranslationResult.Fail("DeepL Free вернул пустой ответ.", engine, true);

                Dictionary<string, object> first = items[0] as Dictionary<string, object>;
                if (first == null)
                    return TranslationResult.Fail("Не удалось разобрать ответ DeepL Free.", engine, true);

                string translated = GetString(first, "text");
                string detected = GetString(first, "detected_source_language");
                bool confident = GetBool(first, "is_language_detection_confident", true);

                if (string.IsNullOrEmpty(translated))
                    return TranslationResult.Fail("DeepL Free вернул пустой перевод.", engine, true);

                if (ContainsDeprecatedNotice(translated))
                {
                    return TranslationResult.Fail(
                        "DeepL отклонил запрос без ключа (устаревший протокол). Укажите ключ DeepL API Free/Pro в настройках.",
                        engine,
                        true);
                }

                // Catch untranslated echo responses (e.g., throttling or unsupported language tag)
                bool isEnglishTarget = lowerTarget == "en" || lowerTarget.StartsWith("en-");
                bool sameAsSource = string.Equals(translated.Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase);
                if (sameAsSource
                    && !isEnglishTarget
                    && text.Trim().Length >= 3
                    && (!confident || TextDetector.LooksLikePureEnglish(text)))
                {
                    return TranslationResult.Fail(
                        "DeepL Free вернул исходный текст без перевода. Попробуйте ещё раз позже, укажите ключ DeepL API в настройках или откройте текст в DeepL.",
                        engine,
                        true);
                }

                return TranslationResult.Ok(translated, detected, targetLang, engine, false);
            }
            catch (WebException ex)
            {
                return HandleWebException(ex, engine, true);
            }
            catch (Exception ex)
            {
                return TranslationResult.Fail("Ошибка DeepL Free: " + ex.Message, engine, true);
            }
        }

        private static TranslationResult TranslateCustomDeepLX(string text, string targetLang, string url)
        {
            string engine = "DeepLX";
            string endpoint = (url ?? "").Trim();
            if (endpoint.Length == 0)
                return TranslationResult.Fail("Не указан URL сервера DeepLX в настройках.", engine, true);

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["text"] = text;
            payload["source_lang"] = TextDetector.LooksLikePureEnglish(text) ? "EN" : "AUTO";
            payload["target_lang"] = targetLang;

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string jsonBody = ser.Serialize(payload);

            try
            {
                string responseJson = PostJson(endpoint, jsonBody, null, null);
                Dictionary<string, object> root = ser.Deserialize<Dictionary<string, object>>(responseJson);
                if (root == null)
                    return TranslationResult.Fail("Пустой ответ от сервера DeepLX.", engine, false);

                string data = GetString(root, "data");
                if (string.IsNullOrEmpty(data))
                {
                    // Fallback: support official-style {"translations":[{"text":"..."}]}
                    object translationsObj;
                    if (root.TryGetValue("translations", out translationsObj))
                    {
                        object[] items = ToObjectArray(translationsObj);
                        if (items != null && items.Length > 0)
                        {
                            Dictionary<string, object> first = items[0] as Dictionary<string, object>;
                            if (first != null)
                                data = GetString(first, "text");
                        }
                    }
                }

                if (string.IsNullOrEmpty(data))
                {
                    string msg = GetString(root, "message");
                    return TranslationResult.Fail(
                        string.IsNullOrEmpty(msg) ? "DeepLX не вернул перевод." : "DeepLX: " + msg,
                        engine,
                        false);
                }

                if (ContainsDeprecatedNotice(data))
                {
                    return TranslationResult.Fail(
                        "Сервер DeepLX вернул уведомление об устаревшей версии DeepL. Обновите DeepLX или используйте ключ DeepL API.",
                        engine,
                        true);
                }

                string detected = GetString(root, "source_lang");
                return TranslationResult.Ok(data, detected, targetLang, engine, false);
            }
            catch (WebException ex)
            {
                return HandleWebException(ex, engine, false);
            }
            catch (Exception ex)
            {
                return TranslationResult.Fail("Ошибка DeepLX: " + ex.Message, engine, false);
            }
        }

        private static bool ContainsDeprecatedNotice(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("older version of DeepL", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("старую версию DeepL", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string PostJson(string url, string jsonBody, string authorizationHeader, string userAgent)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.Accept = "application/json";
            req.Timeout = RequestTimeoutMs;
            req.ReadWriteTimeout = RequestTimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            if (!string.IsNullOrEmpty(authorizationHeader))
                req.Headers["Authorization"] = authorizationHeader;

            if (!string.IsNullOrEmpty(userAgent))
                req.UserAgent = userAgent;

            byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
            req.ContentLength = bytes.Length;

            using (Stream reqStream = req.GetRequestStream())
            {
                reqStream.Write(bytes, 0, bytes.Length);
            }

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream respStream = resp.GetResponseStream())
            using (StreamReader reader = new StreamReader(respStream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        private static TranslationResult HandleWebException(WebException ex, string engine, bool suggestApiKey)
        {
            HttpWebResponse httpResp = ex.Response as HttpWebResponse;
            if (httpResp != null)
            {
                int code = (int)httpResp.StatusCode;
                if (code == 429)
                {
                    return TranslationResult.Fail(
                        "DeepL временно ограничил запросы (HTTP 429). Подождите немного или укажите ключ DeepL API Free/Pro в настройках.",
                        engine,
                        suggestApiKey);
                }
                if (code == 401 || code == 403)
                {
                    return TranslationResult.Fail(
                        "DeepL отклонил доступ (HTTP " + code + "). Проверьте правильность ключа DeepL API в настройках.",
                        engine,
                        true);
                }
                if (code == 456)
                {
                    return TranslationResult.Fail(
                        "Исчерпан месячный лимит символов DeepL API (HTTP 456).",
                        engine,
                        true);
                }
                if (code == 400)
                {
                    return TranslationResult.Fail(
                        "Некорректный запрос к DeepL (HTTP 400).",
                        engine,
                        false);
                }

                return TranslationResult.Fail(
                    "Ошибка сервера " + engine + " (HTTP " + code + ").",
                    engine,
                    suggestApiKey);
            }

            if (ex.Status == WebExceptionStatus.Timeout)
                return TranslationResult.Fail("Таймаут соединения с DeepL. Проверьте интернет.", engine, false);

            return TranslationResult.Fail("Нет связи с DeepL: " + ex.Message, engine, false);
        }

        private static object[] ToObjectArray(object obj)
        {
            if (obj == null) return null;
            object[] arr = obj as object[];
            if (arr != null) return arr;

            System.Collections.ArrayList list = obj as System.Collections.ArrayList;
            if (list != null) return list.ToArray();

            return null;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
                return val.ToString();
            return "";
        }

        private static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val is bool)
                return (bool)val;
            return fallback;
        }
    }
}
