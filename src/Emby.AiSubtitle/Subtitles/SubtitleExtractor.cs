using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Logging;

namespace Emby.AiSubtitle.Subtitles
{
    public static class SubtitleExtractor
    {
        private static readonly HashSet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".srt", ".ass", ".ssa", ".vtt", ".smi", ".sami", ".mpl"
        };

        private static readonly HashSet<string> TextCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "srt", "subrip", "ass", "ssa", "vtt", "webvtt", "mov_text", "tx3g", "sami", "smi",
            "mpl2", "mpl", "ttml", "dfxp", "microdvd", "jacosub", "text", "utf8", "subviewer", "stext"
        };

        private static readonly HashSet<string> ImageCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pgssub", "pgs", "hdmv_pgs_subtitle", "dvdsub", "dvd_subtitle", "dvbsub", "dvb_subtitle",
            "vobsub", "dvd_subtitle", "idxsub", "xsub", "sup", "hdmv_text_subtitle"
        };

        public static bool IsImageCodec(string codec)
        {
            return !string.IsNullOrWhiteSpace(codec) && ImageCodecs.Contains(codec.Trim());
        }

        public static bool IsTextCodec(string codec)
        {
            return !string.IsNullOrWhiteSpace(codec) && TextCodecs.Contains(codec.Trim());
        }

        public static bool IsTextSubtitleFile(string path)
        {
            return !string.IsNullOrEmpty(path) && TextExtensions.Contains(Path.GetExtension(path));
        }

        public static bool IsTextStream(MediaStream stream)
        {
            if (stream == null || stream.Type != MediaStreamType.Subtitle)
                return false;

            if (IsImageCodec(stream.Codec))
                return false;

            if (stream.IsExternal)
                return IsTextSubtitleFile(stream.Path) || IsTextCodec(stream.Codec) || string.IsNullOrWhiteSpace(stream.Codec);

            return IsTextCodec(stream.Codec);
        }

        public static MediaStream PickSourceStream(
            MediaSourceInfo source,
            string targetLanguage,
            ILocalizationManager loc,
            int? requestedIndex)
        {
            if (source?.MediaStreams == null)
                return null;

            var subtitleStreams = source.MediaStreams.Where(s => s.Type == MediaStreamType.Subtitle).ToList();

            if (requestedIndex.HasValue)
                return subtitleStreams.FirstOrDefault(s => s.Index == requestedIndex.Value);

            return subtitleStreams
                .Where(s => !s.IsForced && IsTextStream(s))
                .OrderBy(s => LanguageHelper.Matches(s.Language, targetLanguage, loc) ? 1 : 0)
                .ThenByDescending(s => LanguageHelper.Matches(s.Language, "en", loc))
                .ThenBy(s => s.IsExternal ? 0 : 1)
                .FirstOrDefault();
        }

        public static async Task<string> ExtractAsync(
            BaseItem item,
            MediaSourceInfo source,
            MediaStream stream,
            ISubtitleEncoder subtitleEncoder,
            ILogger logger,
            CancellationToken cancellationToken)
        {
            if (item == null)
                throw new TranslationException("找不到媒体条目。");
            if (stream == null)
                throw new TranslationException("找不到可翻译的字幕流。");

            if (stream.IsExternal)
            {
                var path = ResolveExternalSubtitlePath(item, stream, logger);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    throw new TranslationException("找不到外部字幕文件：" + (stream.Path ?? stream.DisplayTitle ?? "未知路径"));

                var bytes = File.ReadAllBytes(path);
                return TextEncodingHelper.Decode(bytes);
            }

            if (IsImageCodec(stream.Codec))
                throw new TranslationException("该字幕是图形字幕（如 PGS/VobSub），无法直接翻译成文本，请先选择文本字幕。");

            if (subtitleEncoder == null)
                throw new TranslationException("Emby 字幕编码器不可用，无法提取内嵌字幕。");

            var inputPath = source.Path ?? item.Path;
            if (string.IsNullOrWhiteSpace(inputPath))
                throw new TranslationException("媒体文件路径为空，无法提取内嵌字幕。");

            try
            {
                var result = await subtitleEncoder.GetSubtitles(
                    inputPath,
                    source.Protocol,
                    false,
                    new Dictionary<string, string>(),
                    stream,
                    "srt",
                    0,
                    0,
                    true,
                    EncodingContext.Static,
                    cancellationToken).ConfigureAwait(false);

                if (string.IsNullOrWhiteSpace(result))
                    throw new TranslationException("提取内嵌字幕为空，可能该字幕流无法转换为文本。");

                // Emby 4.10 的 ISubtitleEncoder.GetSubtitles 返回的是生成的字幕文件路径
                if (File.Exists(result))
                {
                    logger?.Info("AI Subtitle: 内嵌字幕已提取到文件 {0}", result);
                    var extracted = TextEncodingHelper.Decode(File.ReadAllBytes(result));
                    if (string.IsNullOrWhiteSpace(extracted))
                        throw new TranslationException("提取内嵌字幕为空，可能该字幕流无法转换为文本。");
                    return extracted;
                }

                return result;
            }
            catch (TranslationException)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger?.ErrorException("AI Subtitle: 提取内嵌字幕失败", ex);
                throw new TranslationException("提取内嵌字幕失败: " + ex.Message, false, ex);
            }
        }

        private static string ResolveExternalSubtitlePath(BaseItem item, MediaStream stream, ILogger logger)
        {
            if (!string.IsNullOrWhiteSpace(stream.Path) && File.Exists(stream.Path))
                return stream.Path;

            // 兼容未返回完整路径的情况：在视频同目录按文件名前缀查找
            if (string.IsNullOrWhiteSpace(item.Path))
                return stream.Path;

            try
            {
                var directory = Path.GetDirectoryName(item.Path);
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                    return stream.Path;

                var baseName = Path.GetFileNameWithoutExtension(item.Path);
                var candidates = Directory.EnumerateFiles(directory, baseName + ".*")
                    .Where(IsTextSubtitleFile)
                    .ToList();

                if (candidates.Count == 0)
                    return stream.Path;

                if (!string.IsNullOrWhiteSpace(stream.Language))
                {
                    var matched = candidates.FirstOrDefault(p => ExternalFileMatchesLanguage(baseName, p, stream.Language, logger));
                    if (matched != null)
                        return matched;
                }

                return candidates.FirstOrDefault();
            }
            catch (Exception ex)
            {
                logger?.Warn("AI Subtitle: 查找外部字幕文件失败: " + ex.Message);
                return stream.Path;
            }
        }

        private static bool ExternalFileMatchesLanguage(string videoBaseName, string subtitlePath, string language, ILogger logger)
        {
            try
            {
                var name = Path.GetFileNameWithoutExtension(subtitlePath);
                if (!name.StartsWith(videoBaseName, StringComparison.OrdinalIgnoreCase))
                    return false;
                var suffix = name.Substring(videoBaseName.Length).Trim('.');
                if (suffix.Length == 0)
                    return false;
                var tokens = suffix.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length == 0)
                    return false;
                var langToken = tokens[tokens.Length - 1];
                return LanguageHelper.Matches(langToken, language) || LanguageHelper.Matches(language, langToken);
            }
            catch
            {
                return false;
            }
        }

        public static string BuildOutputPath(string videoPath, string targetLanguage, ILocalizationManager loc = null, string model = null)
        {
            if (string.IsNullOrWhiteSpace(videoPath))
                throw new TranslationException("媒体文件路径为空，无法写入字幕。");

            var directory = Path.GetDirectoryName(videoPath) ?? string.Empty;
            var baseName = Path.GetFileNameWithoutExtension(videoPath);
            var token = LanguageHelper.GetFileLanguageToken(targetLanguage, loc);
            // 使用 .ai.<language>.srt 命名：既保证 Emby 能解析出语言（倒数第二个字段为语言），
            // 也避免覆盖用户已有的原始字幕。
            var provider = string.IsNullOrWhiteSpace(model) ? "translated" : model.Trim();
            var slash = provider.LastIndexOf('/');
            if (slash >= 0) provider = provider.Substring(slash + 1);
            var dash = provider.IndexOf('-');
            if (dash > 0) provider = provider.Substring(0, dash);
            var safeProvider = new string(provider.Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '.').ToArray());
            if (string.IsNullOrWhiteSpace(safeProvider)) safeProvider = "translated";
            var fileName = baseName + "." + safeProvider + "." + token + ".srt";
            return Path.Combine(directory, fileName);
        }
    }
}
