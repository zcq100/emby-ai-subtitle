using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Emby.AiSubtitle.Subtitles;
using MediaBrowser.Common;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Querying;

namespace Emby.AiSubtitle.Services
{
    public class SubtitleStreamInfo
    {
        public int Index { get; set; }
        public string Language { get; set; }
        public string DisplayLanguage { get; set; }
        public string Codec { get; set; }
        public string Title { get; set; }
        public bool IsExternal { get; set; }
        public bool IsForced { get; set; }
        public bool IsText { get; set; }
        public bool MatchesTarget { get; set; }
    }

    public class MediaItemInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string SeriesName { get; set; }
        public string SeriesId { get; set; }
        public bool IsIgnored { get; set; }
        public int? SeasonNumber { get; set; }
        public int? EpisodeNumber { get; set; }
        public string ItemType { get; set; }
        public string Path { get; set; }
        public int? ProductionYear { get; set; }
        public bool HasTargetSubtitle { get; set; }
        public bool HasAiSubtitle { get; set; }
        public string AiSubtitlePath { get; set; }
        public bool CanTranslate { get; set; }
        public List<SubtitleStreamInfo> Subtitles { get; set; } = new List<SubtitleStreamInfo>();
    }

    public class ItemsPageResult
    {
        public List<MediaItemInfo> Items { get; set; } = new List<MediaItemInfo>();
        public int TotalCount { get; set; }
        public bool Exhausted { get; set; }
    }

    public class MediaInspector
    {
        private const int QueryChunkSize = 200;

        private readonly IApplicationHost _host;
        private readonly ILogger _logger;
        private readonly IgnoreList _ignoreList;

        public MediaInspector(IApplicationHost host, ILogger logger, IgnoreList ignoreList = null)
        {
            _host = host;
            _logger = logger;
            _ignoreList = ignoreList;
        }

        public ItemsPageResult Query(string targetLanguage, string search, bool onlyMissing, int startIndex, int limit, bool includeIgnored = false)
        {
            if (startIndex < 0) startIndex = 0;
            if (limit <= 0 || limit > 200) limit = 50;

            var libraryManager = _host.Resolve<ILibraryManager>();
            var loc = _host.TryResolve<ILocalizationManager>();

            var result = new ItemsPageResult();
            var matchedCount = 0;
            var offset = 0;
            var variant = 0;
            var skippedPath = 0;
            var skippedType = 0;
            var inspected = 0;

            while (true)
            {
                QueryResult<BaseItem> page;
                try
                {
                    page = QueryPage(libraryManager, variant, offset, search);
                }
                catch (Exception ex)
                {
                    _logger.ErrorException("AI Subtitle: 查询媒体库失败", ex);
                    throw new TranslationException("查询媒体库失败: " + ex.Message, false, ex);
                }

                if (page?.Items == null || page.Items.Length == 0)
                {
                    if (offset == 0 && variant < 2)
                    {
                        variant++;
                        continue;
                    }
                    result.Exhausted = true;
                    break;
                }

                if (offset == 0)
                {
                    _logger.Debug("AI Subtitle: 查询媒体库 variant={0}, 本页 {1} 条, 总计 {2} 条", variant, page.Items.Length, page.TotalRecordCount);
                }

                foreach (var item in page.Items)
                {
                    if (string.IsNullOrWhiteSpace(item.Path) || item.IsVirtualItem)
                    {
                        skippedPath++;
                        continue;
                    }
                    if (!(item is MediaBrowser.Controller.Entities.Movies.Movie) && !(item is MediaBrowser.Controller.Entities.TV.Episode))
                    {
                        skippedType++;
                        continue;
                    }

                    inspected++;

                    MediaItemInfo info;
                    try
                    {
                        info = Inspect(item, targetLanguage, loc);
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn("AI Subtitle: 检查条目 {0} 失败: {1}", item.Name, ex.Message);
                        continue;
                    }

                    if (!includeIgnored && info.IsIgnored)
                        continue;

                    if (onlyMissing && (info.HasTargetSubtitle || info.HasAiSubtitle) && !(includeIgnored && info.IsIgnored))
                        continue;

                    if (matchedCount >= startIndex && result.Items.Count < limit)
                        result.Items.Add(info);

                    matchedCount++;
                }

                offset += page.Items.Length;
                if (result.Items.Count >= limit && matchedCount >= startIndex + limit)
                {
                    result.Exhausted = offset >= page.TotalRecordCount;
                    break;
                }

                if (offset >= page.TotalRecordCount || page.Items.Length < QueryChunkSize)
                {
                    result.Exhausted = true;
                    break;
                }
            }

            result.TotalCount = matchedCount;
            _logger.Debug("AI Subtitle: 查询完成 variant={0}, inspected={1}, matched={2}, skippedPath={3}, skippedType={4}",
                variant, inspected, matchedCount, skippedPath, skippedType);
            return result;
        }

        private static QueryResult<BaseItem> QueryPage(ILibraryManager libraryManager, int variant, int offset, string search)
        {
            var query = new InternalItemsQuery
            {
                Recursive = true,
                StartIndex = offset,
                Limit = QueryChunkSize,
                OrderBy = new[] { ("DateCreated", SortOrder.Descending) }
            };

            switch (variant)
            {
                case 0:
                    query.IncludeItemTypes = new[] { "Movie", "Episode" };
                    break;
                case 1:
                    query.MediaTypes = new[] { "Video" };
                    query.IsFolder = false;
                    break;
                default:
                    query.MediaTypes = new[] { "Video" };
                    break;
            }

            if (!string.IsNullOrWhiteSpace(search))
                query.SearchTerm = search.Trim();

            return libraryManager.QueryItems(query);
        }

        public MediaItemInfo Inspect(BaseItem item, string targetLanguage, ILocalizationManager loc)
        {
            var info = new MediaItemInfo
            {
                Id = item.Id.ToString(),
                Name = item.Name,
                Path = item.Path,
                ProductionYear = item.ProductionYear,
                ItemType = item is MediaBrowser.Controller.Entities.TV.Episode ? "Episode" : "Movie"
            };

            var episode = item as MediaBrowser.Controller.Entities.TV.Episode;
            if (episode != null)
            {
                info.SeriesName = episode.SeriesName;
                info.SeriesId = episode.SeriesId > 0 ? episode.SeriesId.ToString() : null;
                info.SeasonNumber = episode.ParentIndexNumber;
                info.EpisodeNumber = episode.IndexNumber;
            }

            if (_ignoreList != null)
            {
                info.IsIgnored = _ignoreList.Contains("item:" + info.Id) ||
                    (!string.IsNullOrEmpty(info.SeriesId) && _ignoreList.Contains("series:" + info.SeriesId)) ||
                    (episode != null && !string.IsNullOrEmpty(info.SeriesName) && _ignoreList.Contains("series:" + info.SeriesName));
            }

            try
            {
                info.AiSubtitlePath = SubtitleExtractor.BuildOutputPath(item.Path, targetLanguage, loc);
                info.HasAiSubtitle = File.Exists(info.AiSubtitlePath);
            }
            catch
            {
                info.AiSubtitlePath = null;
                info.HasAiSubtitle = false;
            }

            var sources = GetMediaSources(item);
            var source = sources.FirstOrDefault();
            if (source?.MediaStreams == null)
                return info;

            var targetIsChinese = LanguageHelper.IsChineseLanguage(targetLanguage, loc);
            foreach (var stream in source.MediaStreams.Where(s => s.Type == MediaStreamType.Subtitle))
            {
                // 目标语言为中文时，过滤掉带 Chinese 标签的字幕流，并视为已有目标语言字幕
                if (targetIsChinese && LanguageHelper.IsChineseSubtitle(stream.Language, stream.DisplayLanguage, stream.Title, loc))
                {
                    if (!stream.IsForced) info.HasTargetSubtitle = true;
                    continue;
                }

                var streamInfo = new SubtitleStreamInfo
                {
                    Index = stream.Index,
                    Language = stream.Language,
                    DisplayLanguage = string.IsNullOrWhiteSpace(stream.DisplayLanguage)
                        ? stream.Language
                        : stream.DisplayLanguage,
                    Codec = stream.Codec,
                    Title = stream.Title,
                    IsExternal = stream.IsExternal,
                    IsForced = stream.IsForced,
                    IsText = SubtitleExtractor.IsTextStream(stream),
                    MatchesTarget = LanguageHelper.Matches(stream.Language, targetLanguage, loc)
                };
                info.Subtitles.Add(streamInfo);
            }

            info.HasTargetSubtitle = info.HasTargetSubtitle || info.Subtitles.Any(s => !s.IsForced && s.MatchesTarget);
            info.CanTranslate = info.Subtitles.Any(s => s.IsText && !s.IsForced);
            return info;
        }

        private List<MediaBrowser.Model.Dto.MediaSourceInfo> GetMediaSources(BaseItem item)
        {
            try
            {
                var sources = item.GetMediaSources(false, false, null);
                if (sources != null)
                    return sources.ToList();
            }
            catch (Exception ex)
            {
                _logger.Warn("AI Subtitle: GetMediaSources 失败: " + ex.Message);
            }

            return new List<MediaBrowser.Model.Dto.MediaSourceInfo>();
        }
    }
}
