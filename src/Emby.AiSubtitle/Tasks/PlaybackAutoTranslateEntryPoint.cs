using System;
using System.Threading.Tasks;
using Emby.AiSubtitle.Services;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Logging;

namespace Emby.AiSubtitle.Tasks
{
    /// <summary>
    /// 监听播放开始事件：当启用了“播放缺少目标语言字幕时自动翻译”，
    /// 在后台为缺少目标语言字幕的媒体自动创建翻译任务，不阻塞播放。
    /// </summary>
    public class PlaybackAutoTranslateEntryPoint : IServerEntryPoint
    {
        private ISessionManager _sessionManager;
        private ILogger _logger;

        public void Run()
        {
            try
            {
                var plugin = Plugin.Instance;
                if (plugin == null)
                    return;
                _logger = plugin.Host.TryResolve<ILogManager>()?.GetLogger("AiSubtitle");
                _sessionManager = plugin.Host.TryResolve<ISessionManager>();
                if (_sessionManager == null)
                {
                    _logger?.Warn("AI Subtitle: 无法获取 SessionManager，播放自动翻译不可用");
                    return;
                }
                _sessionManager.PlaybackStart += OnPlaybackStart;
                _logger?.Debug("AI Subtitle: 播放自动翻译监听已启动");
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("AI Subtitle: 启动播放自动翻译监听失败", ex);
            }
        }

        private void OnPlaybackStart(object sender, PlaybackProgressEventArgs e)
        {
            // 事件回调只做入队，耗时检查和翻译全部在后台线程执行，避免阻塞播放
            var item = e != null ? e.Item : null;
            if (item == null)
                return;

            Task.Run(async () =>
            {
                try
                {
                    await HandlePlaybackStartAsync(item).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger?.ErrorException("AI Subtitle: 播放自动翻译处理失败", ex);
                }
            });
        }

        private async Task HandlePlaybackStartAsync(BaseItem item)
        {
            var plugin = Plugin.Instance;
            if (plugin == null)
                return;

            var config = plugin.Configuration;
            if (!config.AutoTranslateOnPlayback)
                return;
            if (!AiServiceHealth.IsConfigured(config))
            {
                _logger?.Warn("AI Subtitle: 已启用播放自动翻译，但尚未配置服务端点或模型，已跳过");
                return;
            }
            if (!(item is MediaBrowser.Controller.Entities.Movies.Movie) && !(item is MediaBrowser.Controller.Entities.TV.Episode))
                return;

            var targetLanguage = string.IsNullOrWhiteSpace(config.TargetLanguage) ? "zh-CN" : config.TargetLanguage.Trim();
            var loc = plugin.Host.TryResolve<ILocalizationManager>();
            var inspector = new MediaInspector(plugin.Host, _logger, plugin.IgnoreList);
            var info = inspector.Inspect(item, targetLanguage, loc);

            if (info.IsIgnored)
                return;
            if (info.HasTargetSubtitle || info.HasAiSubtitle)
                return;
            if (config.AutoTranslateSkipUntranslatable && !info.CanTranslate)
                return;
            if (config.AutoTranslateSkipFailed && plugin.Jobs.HasFailedJob(item.Id, targetLanguage))
            {
                _logger?.Debug("AI Subtitle: 条目 {0} 存在失败任务记录，跳过播放自动翻译", item.Name);
                return;
            }
            if (plugin.Jobs.GetActiveJob(item.Id, targetLanguage) != null)
                return;

            var options = Subtitles.TranslationOptions.FromConfiguration(config);
            options.TargetLanguage = targetLanguage;
            if (!await AiServiceHealth.IsAvailableAsync(options, _logger, System.Threading.CancellationToken.None).ConfigureAwait(false))
                return;

            _logger?.Info("AI Subtitle: 播放触发自动翻译 [{0}] -> {1}", item.Name, targetLanguage);
            plugin.Jobs.Enqueue(item, targetLanguage, null);
        }

        public void Dispose()
        {
            try
            {
                if (_sessionManager != null)
                    _sessionManager.PlaybackStart -= OnPlaybackStart;
            }
            catch
            {
                // 忽略注销事件异常
            }
        }
    }
}
