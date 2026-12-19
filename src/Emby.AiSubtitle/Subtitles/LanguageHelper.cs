using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MediaBrowser.Model.Globalization;

namespace Emby.AiSubtitle.Subtitles
{
    public static class LanguageHelper
    {
        private static readonly Dictionary<string, string> ThreeToTwo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "eng", "en" }, { "chi", "zh" }, { "zho", "zh" }, { "jpn", "ja" }, { "kor", "ko" },
            { "fre", "fr" }, { "fra", "fr" }, { "ger", "de" }, { "deu", "de" }, { "spa", "es" },
            { "rus", "ru" }, { "por", "pt" }, { "ita", "it" }, { "ara", "ar" }, { "tha", "th" },
            { "vie", "vi" }, { "ind", "id" }, { "msa", "ms" }, { "may", "ms" }, { "tur", "tr" },
            { "dut", "nl" }, { "nld", "nl" }, { "pol", "pl" }, { "ukr", "uk" }, { "swe", "sv" },
            { "dan", "da" }, { "fin", "fi" }, { "nor", "no" }, { "ell", "el" }, { "gre", "el" },
            { "ces", "cs" }, { "cze", "cs" }, { "hun", "hu" }, { "ron", "ro" }, { "rum", "ro" },
            { "heb", "he" }, { "hin", "hi" }, { "per", "fa" }, { "fas", "fa" }, { "tam", "ta" },
            { "tel", "te" }, { "ben", "bn" }, { "urd", "ur" }, { "mys", "my" }, { "khm", "km" }
        };

        private static readonly Dictionary<string, string> NameToCode = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "chinese", "zh-CN" }, { "simplified chinese", "zh-CN" }, { "traditional chinese", "zh-TW" },
            { "english", "en" }, { "japanese", "ja" }, { "korean", "ko" }, { "french", "fr" },
            { "german", "de" }, { "spanish", "es" }, { "russian", "ru" }, { "portuguese", "pt" },
            { "italian", "it" }, { "arabic", "ar" }, { "thai", "th" }, { "vietnamese", "vi" }
        };

        private static readonly Regex CultureCodeRegex = new Regex(@"^[A-Za-z]{2}(-[A-Za-z0-9]{2,8})?$", RegexOptions.Compiled);

        public static string GetBaseLanguage(string language, ILocalizationManager loc = null)
        {
            if (string.IsNullOrWhiteSpace(language))
                return string.Empty;

            if (loc != null)
            {
                try
                {
                    var info = loc.FindLanguageInfo(language.Trim());
                    if (info != null)
                    {
                        var two = info.TwoLetterISOLanguageNames?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
                        if (!string.IsNullOrWhiteSpace(two))
                            return two.Trim().ToLowerInvariant();
                        var three = info.ThreeLetterISOLanguageNames?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
                        if (!string.IsNullOrWhiteSpace(three))
                        {
                            string mapped;
                            if (ThreeToTwo.TryGetValue(three.Trim(), out mapped))
                                return mapped;
                            return three.Trim().ToLowerInvariant();
                        }
                    }
                }
                catch
                {
                    // 继续使用内置映射
                }
            }

            var key = language.Trim().ToLowerInvariant().Replace('_', '-');
            string result;
            if (ThreeToTwo.TryGetValue(key, out result))
                return result;
            if (NameToCode.TryGetValue(key, out result))
                return GetBaseLanguage(result, null);
            if (key.Length == 3 && ThreeToTwo.TryGetValue(key, out result))
                return result;
            if (key.Length >= 2)
                return key.Substring(0, 2);
            return key;
        }

        /// <summary>判断字幕语言是否已满足目标语言（区分简体/繁体中文）。</summary>
        public static bool Matches(string streamLanguage, string targetLanguage, ILocalizationManager loc = null)
        {
            if (string.IsNullOrWhiteSpace(streamLanguage) || string.IsNullOrWhiteSpace(targetLanguage))
                return false;

            var streamBaseLang = GetBaseLanguage(streamLanguage, loc);
            var targetBaseLang = GetBaseLanguage(targetLanguage, loc);
            if (string.IsNullOrEmpty(streamBaseLang) || !string.Equals(streamBaseLang, targetBaseLang, StringComparison.OrdinalIgnoreCase))
                return false;

            if (targetBaseLang == "zh")
            {
                var streamVariant = GetChineseVariant(streamLanguage);
                var targetVariant = GetChineseVariant(targetLanguage);
                // 字幕语言未标明简繁时视为通用中文，认为满足目标
                if (string.IsNullOrEmpty(streamVariant))
                    return true;
                if (string.IsNullOrEmpty(targetVariant))
                    return true;
                return string.Equals(streamVariant, targetVariant, StringComparison.OrdinalIgnoreCase);
            }

            return true;
        }

        private static string GetChineseVariant(string language)
        {
            var key = (language ?? string.Empty).Trim().ToLowerInvariant().Replace('_', '-');
            switch (key)
            {
                case "zh-cn":
                case "zh-hans":
                case "zh-hans-cn":
                case "zhs":
                case "chs":
                    return "zh-cn";
                case "zh-tw":
                case "zh-hk":
                case "zh-mo":
                case "zh-hant":
                case "zh-hant-tw":
                case "zht":
                case "cht":
                    return "zh-tw";
                default:
                    return string.Empty;
            }
        }

        /// <summary>判断语言值/名称是否为中文（兼容 zh-CN、Chinese、中文、简中、简体等别名）。</summary>
        public static bool IsChineseLanguage(string language, ILocalizationManager loc = null)
        {
            if (string.IsNullOrWhiteSpace(language))
                return false;

            var text = language.Trim();
            var key = text.ToLowerInvariant().Replace('_', '-');
            if (key == "zh" || key.StartsWith("zh-", StringComparison.Ordinal) || key.StartsWith("zh-", StringComparison.Ordinal) ||
                key == "zhcn" || key == "zhtw" || key == "zhhk" ||
                key == "chi" || key == "zho" || key == "chs" || key == "cht" || key == "zhs" || key == "zht")
                return true;

            if (GetBaseLanguage(text, loc) == "zh")
                return true;

            if (key.Contains("chinese") || key.Contains("mandarin") || key.Contains("cantonese") ||
                key.Contains("simplified") || key.Contains("traditional") ||
                text.Contains("中文") || text.Contains("简体") || text.Contains("簡體") ||
                text.Contains("繁体") || text.Contains("繁體") ||
                text.Contains("简中") || text.Contains("簡中") || text.Contains("繁中") ||
                text.Contains("华语") || text.Contains("華語") || text.Contains("国语") || text.Contains("國語"))
                return true;

            return false;
        }

        /// <summary>判断字幕的语言/显示名/标题是否带有中文（Chinese）标签。</summary>
        public static bool IsChineseSubtitle(string language, string displayLanguage, string title, ILocalizationManager loc = null)
        {
            return IsChineseLanguage(language, loc) ||
                   IsChineseLanguage(displayLanguage, loc) ||
                   IsChineseLanguage(title, loc);
        }

        /// <summary>把目标语言转换为写入字幕文件名用的语言标记，如 zh-CN / en / zho。</summary>
        public static string GetFileLanguageToken(string targetLanguage, ILocalizationManager loc = null)
        {
            var raw = (targetLanguage ?? string.Empty).Trim().Replace('_', '-');
            if (raw.Length == 0)
                return "und";

            string mapped;
            if (NameToCode.TryGetValue(raw, out mapped))
                raw = mapped;

            if (CultureCodeRegex.IsMatch(raw))
                return NormalizeCultureCode(raw);

            if (loc != null)
            {
                try
                {
                    var info = loc.FindLanguageInfo(raw);
                    if (info != null)
                    {
                        if (!string.IsNullOrWhiteSpace(info.Name) && CultureCodeRegex.IsMatch(info.Name.Trim()))
                            return NormalizeCultureCode(info.Name.Trim());
                        var three = info.ThreeLetterISOLanguageNames?.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
                        if (!string.IsNullOrWhiteSpace(three))
                            return Sanitize(three.Trim().ToLowerInvariant());
                    }
                }
                catch
                {
                    // 忽略，使用下面的兜底
                }
            }

            return Sanitize(raw.ToLowerInvariant());
        }

        private static string NormalizeCultureCode(string code)
        {
            var parts = code.Split('-');
            if (parts.Length == 1)
                return parts[0].ToLowerInvariant();
            return parts[0].ToLowerInvariant() + "-" + parts[1].ToUpperInvariant();
        }

        private static string Sanitize(string value)
        {
            var cleaned = Regex.Replace(value ?? string.Empty, @"[^A-Za-z0-9-]", string.Empty);
            return cleaned.Length == 0 ? "und" : cleaned;
        }
    }
}
