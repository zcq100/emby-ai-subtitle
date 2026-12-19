using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Emby.AiSubtitle.Services;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace Emby.AiSubtitle.Tasks
{
    /// <summary>
    /// 可选计划任务：自动为缺少目标语言字幕的媒体翻译字幕。
    /// 需要在插件配置中勾选“启用自动翻译”。
    /// </summary>
    public class AutoTranslateTask : IScheduledTask
    {
        internal sealed class AutoServiceSettings
        {
            public string Endpoint { get; set; }
            public string ApiKey { get; set; }
            public string Model { get; set; }
        }

        internal static AutoServiceSettings ResolveService(Emby.AiSubtitle.Configuration.PluginConfiguration config)
        {
            return new AutoServiceSettings
            {
                Endpoint = string.IsNullOrWhiteSpace(config.AutoTranslateEndpoint) ? config.Endpoint : config.AutoTranslateEndpoint.Trim(),
                ApiKey = string.IsNullOrWhiteSpace(config.AutoTranslateApiKey) ? config.ApiKey : config.AutoTranslateApiKey,
                Model = string.IsNullOrWhiteSpace(config.AutoTranslateModel) ? config.Model : config.AutoTranslateModel.Trim()
            };
        }

        internal static List<MediaItemInfo> SelectCandidates(IEnumerable<MediaItemInfo> items, int maxItems, bool skipFailed, Func<MediaItemInfo, bool> failed, bool skipUntranslatable = true)
        {
            var result = new List<MediaItemInfo>();
            foreach (var item in items)
            {
                if (result.Count >= maxItems) break;
                if (skipUntranslatable && !item.CanTranslate) continue;
                if (skipFailed && failed != null && failed(item)) continue;
                result.Add(item);
            }
            return result;
        }

        public string Name => "AI 字幕自动翻译";

        public string Key => "AiSubtitleAutoTranslate";

        public string Description => "扫描媒体库，为缺少目标语言字幕的媒体自动调用 AI 翻译字幕（仅翻译已存在的文本字幕）。";

        public string Category => "Library";

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var plugin = Plugin.Instance;
            if (plugin == null)
                return;

            var config = plugin.Configuration;
            if (!config.AutoTranslateMissing)
                return;

            var logger = plugin.Host.TryResolve<ILogManager>()?.GetLogger("AiSubtitle");
            var autoService = ResolveService(config);
            var autoEndpoint = autoService.Endpoint;
            var autoModel = autoService.Model;
            if (string.IsNullOrWhiteSpace(autoEndpoint) || string.IsNullOrWhiteSpace(autoModel))
            {
                logger?.Warn("AI Subtitle 自动任务: 尚未配置服务端点或模型，已跳过");
                return;
            }
            var targetLanguage = string.IsNullOrWhiteSpace(config.TargetLanguage) ? "zh-CN" : config.TargetLanguage.Trim();
            var maxItems = config.AutoTranslateMaxItems <= 0 ? 1 : config.AutoTranslateMaxItems;

            var healthOptions = Subtitles.TranslationOptions.FromConfiguration(config);
            healthOptions.Endpoint = autoEndpoint;
            healthOptions.Model = autoModel;
            healthOptions.ApiKey = autoService.ApiKey;
            if (!await AiServiceHealth.IsAvailableAsync(healthOptions, logger, cancellationToken).ConfigureAwait(false))
                return;

            var inspector = new MediaInspector(plugin.Host, logger, plugin.IgnoreList);
            var fetchLimit = Math.Min(200, Math.Max(maxItems * 20, 100));
            var candidates = new List<MediaItemInfo>();
            var scanStart = 0;
            var skipFailed = config.AutoTranslateSkipFailed;
            var skipUntranslatable = config.AutoTranslateSkipUntranslatable;
            ItemsPageResult page;
            do
            {
                page = inspector.Query(targetLanguage, null, true, scanStart, fetchLimit);
                scanStart += page.Items.Count;
                var remaining = maxItems - candidates.Count;
                if (remaining > 0)
                {
                    var selected = SelectCandidates(page.Items, remaining, skipFailed,
                        item => Guid.TryParse(item.Id, out var id) && plugin.Jobs.HasFailedJob(id, targetLanguage),
                        skipUntranslatable);
                    candidates.AddRange(selected);
                }
            } while (candidates.Count < maxItems && !page.Exhausted && page.Items.Count > 0);

            if (candidates.Count == 0)
            {
                progress?.Report(100);
                return;
            }

            for (var i = 0; i < candidates.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = candidates[i];
                logger?.Info("AI Subtitle 自动任务: 翻译 {0} -> {1}", info.Name, targetLanguage);
                try
                {
                    Guid itemGuid;
                    if (!Guid.TryParse(info.Id, out itemGuid))
                        continue;
                    var item = plugin.Host.Resolve<MediaBrowser.Controller.Library.ILibraryManager>().GetItemById(itemGuid);
                    if (item == null)
                        continue;
                    var job = await plugin.Jobs.TranslateAsync(item, targetLanguage, null, cancellationToken, autoEndpoint, autoModel).ConfigureAwait(false);
                    if (job.Status == "failed")
                        logger?.Warn("AI Subtitle 自动任务: {0} 翻译失败: {1}", info.Name, job.Error);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    logger?.ErrorException("AI Subtitle 自动任务: 翻译 {0} 时出错", ex, info.Name);
                }

                progress?.Report(100.0 * (i + 1) / candidates.Count);
            }
        }

        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        {
            return new[]
            {
                new TaskTriggerInfo
                {
                    Type = TaskTriggerInfo.TriggerDaily,
                    TimeOfDayTicks = TimeSpan.FromHours(3).Ticks
                }
            };
        }
    }
}
