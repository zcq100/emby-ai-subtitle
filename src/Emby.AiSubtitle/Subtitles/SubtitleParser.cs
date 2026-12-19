using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Emby.AiSubtitle.Subtitles
{
    public static class SubtitleParser
    {
        private static readonly Regex AssOverrideRegex = new Regex(@"\{[^}]*\}", RegexOptions.Compiled);
        private static readonly Regex HtmlTagRegex = new Regex(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex VttTimeLineRegex = new Regex(@"\d{1,3}:\d{2}:\d{2}[,.]\d{1,3}|\d{1,2}:\d{2}[,.]\d{1,3}", RegexOptions.Compiled);

        public static SubtitleFormat DetectFormat(string text, string fileExtension = null)
        {
            if (!string.IsNullOrEmpty(text))
            {
                if (text.IndexOf("[Script Info]", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    Regex.IsMatch(text, @"^\s*Dialogue:", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                    return SubtitleFormat.Ass;

                if (text.TrimStart('﻿', ' ', '\t', '\r', '\n').StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase))
                    return SubtitleFormat.Vtt;
            }

            if (!string.IsNullOrEmpty(fileExtension))
            {
                var ext = fileExtension.ToLowerInvariant();
                if (ext == ".ass" || ext == ".ssa") return SubtitleFormat.Ass;
                if (ext == ".vtt" || ext == ".webvtt") return SubtitleFormat.Vtt;
            }

            return SubtitleFormat.Srt;
        }

        public static SubtitleDocument Parse(string text, string fileExtension = null)
        {
            text = (text ?? string.Empty).TrimStart('﻿');
            var format = DetectFormat(text, fileExtension);
            SubtitleDocument doc;
            switch (format)
            {
                case SubtitleFormat.Ass:
                    doc = ParseAss(text);
                    break;
                case SubtitleFormat.Vtt:
                    doc = ParseVtt(text);
                    break;
                default:
                    doc = ParseSrt(text);
                    break;
            }

            // 统一重排序号，保证 id 连续，便于和模型返回结果对应
            for (var i = 0; i < doc.Cues.Count; i++)
                doc.Cues[i].Id = i + 1;
            return doc;
        }

        public static SubtitleDocument ParseSrt(string text)
        {
            var doc = new SubtitleDocument { Format = SubtitleFormat.Srt };
            var lines = NormalizeLines(text);
            var i = 0;
            while (i < lines.Length)
            {
                var line = lines[i].Trim();
                if (line.Length == 0)
                {
                    i++;
                    continue;
                }

                // 可选的序号行
                if (IsInteger(line) && i + 1 < lines.Length && lines[i + 1].Contains("-->"))
                    i++;

                if (i >= lines.Length || !lines[i].Contains("-->"))
                {
                    i++;
                    continue;
                }

                var timing = SubtitleTime.NormalizeTiming(lines[i]);
                i++;

                var textLines = new List<string>();
                while (i < lines.Length)
                {
                    var current = lines[i];
                    if (current.Trim().Length == 0)
                    {
                        i++;
                        break;
                    }

                    // 容错：缺少空行分隔时，遇到下一条时间行或“序号 + 时间行”即停止
                    if (current.Contains("-->"))
                        break;
                    if (IsInteger(current.Trim()) && i + 1 < lines.Length && lines[i + 1].Contains("-->"))
                        break;

                    textLines.Add(current.TrimEnd());
                    i++;
                }

                var cueText = string.Join("\n", textLines).Trim('\n', '\r', ' ');
                cueText = Regex.Replace(cueText, @"<[^>]+>", string.Empty);
                if (cueText.Length > 0)
                    doc.Cues.Add(new SubtitleCue { Timing = timing, Text = cueText });
            }

            return doc;
        }

        public static SubtitleDocument ParseVtt(string text)
        {
            var doc = new SubtitleDocument { Format = SubtitleFormat.Vtt };
            var lines = NormalizeLines(text);
            var i = 0;
            while (i < lines.Length)
            {
                // 跳过空行
                while (i < lines.Length && lines[i].Trim().Length == 0) i++;
                if (i >= lines.Length) break;

                // 收集一个 cue 块
                var block = new List<string>();
                while (i < lines.Length && lines[i].Trim().Length > 0)
                {
                    block.Add(lines[i]);
                    i++;
                }

                if (block.Count == 0) continue;
                var first = block[0].Trim();
                if (first.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                    first.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase) ||
                    first.StartsWith("STYLE", StringComparison.OrdinalIgnoreCase) ||
                    first.StartsWith("REGION", StringComparison.OrdinalIgnoreCase))
                    continue;

                var timingIndex = block.FindIndex(l => l.Contains("-->"));
                if (timingIndex < 0) continue;

                // 块首行若不是时间行，则是 cue id，忽略
                var timing = SubtitleTime.NormalizeTiming(block[timingIndex]);
                var cueText = string.Join("\n", block.Skip(timingIndex + 1));
                cueText = HtmlTagRegex.Replace(cueText, string.Empty);
                cueText = cueText.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Trim();
                if (cueText.Length > 0)
                    doc.Cues.Add(new SubtitleCue { Timing = timing, Text = cueText });
            }

            return doc;
        }

        public static SubtitleDocument ParseAss(string text)
        {
            var doc = new SubtitleDocument { Format = SubtitleFormat.Ass };
            var lines = NormalizeLines(text);

            var inEvents = false;
            string[] fields = null;

            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    inEvents = string.Equals(line, "[Events]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inEvents)
                    continue;

                if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
                {
                    fields = line.Substring("Format:".Length)
                        .Split(',')
                        .Select(f => f.Trim())
                        .ToArray();
                    continue;
                }

                if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                    continue;

                var body = line.Substring("Dialogue:".Length).TrimStart();
                var defaultFields = new[] { "Layer", "Start", "End", "Style", "Name", "MarginL", "MarginR", "MarginV", "Effect", "Text" };
                var fieldNames = fields ?? defaultFields;
                var values = SplitAssFields(body, fieldNames.Length);

                var startIdx = Array.FindIndex(fieldNames, f => string.Equals(f, "Start", StringComparison.OrdinalIgnoreCase));
                var endIdx = Array.FindIndex(fieldNames, f => string.Equals(f, "End", StringComparison.OrdinalIgnoreCase));
                var textIdx = Array.FindIndex(fieldNames, f => string.Equals(f, "Text", StringComparison.OrdinalIgnoreCase));
                if (startIdx < 0 || endIdx < 0 || textIdx < 0) continue;
                if (values.Length <= Math.Max(startIdx, Math.Max(endIdx, textIdx))) continue;

                var startMs = SubtitleTime.ParseToMilliseconds(values[startIdx]);
                var endMs = SubtitleTime.ParseToMilliseconds(values[endIdx]);
                if (!startMs.HasValue || !endMs.HasValue) continue;

                var cueText = values[textIdx]
                    .Replace("\\N", "\n")
                    .Replace("\\n", "\n")
                    .Replace("\\h", " ");
                cueText = AssOverrideRegex.Replace(cueText, string.Empty)
                    .Replace("\\N", "\n")
                    .Replace("\\n", "\n")
                    .Trim();

                if (cueText.Length == 0) continue;

                doc.Cues.Add(new SubtitleCue
                {
                    Timing = SubtitleTime.FormatMilliseconds(startMs.Value) + " --> " + SubtitleTime.FormatMilliseconds(endMs.Value),
                    Text = cueText
                });
            }

            return doc;
        }

        public static string ToSrt(SubtitleDocument doc)
        {
            var sb = new StringBuilder();
            var index = 1;
            foreach (var cue in doc.Cues)
            {
                var timing = SubtitleTime.NormalizeTiming(cue.Timing);
                var text = (cue.Text ?? string.Empty)
                    .Replace("\r\n", "\n")
                    .Replace('\r', '\n')
                    .Replace("\n", "\r\n");
                sb.Append(index).Append("\r\n");
                sb.Append(timing).Append("\r\n");
                sb.Append(text).Append("\r\n\r\n");
                index++;
            }
            return sb.ToString();
        }

        private static string[] SplitAssFields(string body, int fieldCount)
        {
            if (fieldCount <= 1)
                return new[] { body };

            var result = new List<string>(fieldCount);
            var start = 0;
            for (var i = 0; i < body.Length && result.Count < fieldCount - 1; i++)
            {
                if (body[i] == ',')
                {
                    result.Add(body.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            result.Add(body.Substring(start));
            return result.ToArray();
        }

        private static string[] NormalizeLines(string text)
        {
            return (text ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split('\n');
        }

        private static bool IsInteger(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (var i = 0; i < s.Length; i++)
                if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }
    }
}
