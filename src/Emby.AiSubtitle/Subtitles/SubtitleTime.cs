using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Emby.AiSubtitle.Subtitles
{
    public static class SubtitleTime
    {
        private static readonly Regex TimeTokenRegex = new Regex(
            @"^\s*(?:(\d{1,3}):)?(\d{1,2}):(\d{1,2})[,.](\d{1,3})\s*$",
            RegexOptions.Compiled);

        /// <summary>把各种时间写法转换为毫秒；无法解析返回 null。</summary>
        public static long? ParseToMilliseconds(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var m = TimeTokenRegex.Match(token.Trim());
            if (!m.Success)
                return null;

            long hours = m.Groups[1].Success ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
            long minutes = long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            long seconds = long.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            var frac = m.Groups[4].Value;
            long ms;
            if (frac.Length == 1)
                ms = long.Parse(frac, CultureInfo.InvariantCulture) * 100;
            else if (frac.Length == 2)
                ms = long.Parse(frac, CultureInfo.InvariantCulture) * 10;
            else
                ms = long.Parse(frac.Substring(0, 3), CultureInfo.InvariantCulture);

            return ((hours * 60 + minutes) * 60 + seconds) * 1000 + ms;
        }

        public static string FormatMilliseconds(long ms)
        {
            if (ms < 0) ms = 0;
            var milli = ms % 1000;
            var totalSeconds = ms / 1000;
            var seconds = totalSeconds % 60;
            var totalMinutes = totalSeconds / 60;
            var minutes = totalMinutes % 60;
            var hours = totalMinutes / 60;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", hours, minutes, seconds, milli);
        }

        /// <summary>把 "start --> end" 时间行规范成标准 SRT 格式。</summary>
        public static string NormalizeTiming(string timing)
        {
            if (string.IsNullOrWhiteSpace(timing))
                return string.Empty;

            var parts = timing.Split(new[] { "-->" }, StringSplitOptions.None);
            if (parts.Length < 2)
                return timing.Trim();

            var startText = parts[0].Trim();
            var endText = parts[1].Trim();

            // VTT 的时间行末尾可能带有 cue settings，去掉末尾设置项
            var endToken = endText.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (endToken.Length > 0)
                endText = endToken[0];

            var start = ParseToMilliseconds(startText);
            var end = ParseToMilliseconds(endText);
            if (!start.HasValue || !end.HasValue)
                return timing.Trim();

            return FormatMilliseconds(start.Value) + " --> " + FormatMilliseconds(end.Value);
        }
    }
}
