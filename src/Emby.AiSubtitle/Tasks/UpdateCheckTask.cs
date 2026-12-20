using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Emby.AiSubtitle.Services;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Tasks;

namespace Emby.AiSubtitle.Tasks
{
    /// <summary>每日检查插件更新，只检查版本，不自动安装。</summary>
    public class UpdateCheckTask : IScheduledTask
    {
        public string Name => "AI 字幕版本检查";
        public string Key => "AiSubtitleUpdateCheck";
        public string Description => "每日检查 AI 字幕插件的新版本，不会自动安装更新。";
        public string Category => "AI 字幕";
        public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => new[] { new TaskTriggerInfo { Type = TaskTriggerInfo.TriggerDaily, TimeOfDayTicks = TimeSpan.FromHours(3).Ticks } };

        public async Task Execute(CancellationToken cancellationToken, IProgress<double> progress)
        {
            var plugin = Plugin.Instance;
            if (plugin == null) return;
            var logger = plugin.Host.TryResolve<ILogManager>()?.GetLogger("AiSubtitle");
            var result = await UpdateChecker.CheckAsync(UpdateChecker.GetCurrentVersion(), logger, cancellationToken).ConfigureAwait(false);
            if (result != null && result.Success)
            {
                plugin.Configuration.CachedLatestVersion = result.LatestVersion;
                plugin.Configuration.CachedReleaseNotes = result.ReleaseNotes ?? string.Empty;
                plugin.Configuration.CachedHasUpdate = result.HasUpdate;
                plugin.Configuration.CachedUpdateCheckedAt = DateTime.UtcNow;
                plugin.UpdateConfiguration(plugin.Configuration);
                logger?.Info("AI Subtitle: 每日版本检查完成，当前 v{0}，最新 v{1}，有更新={2}", result.CurrentVersion, result.LatestVersion, result.HasUpdate);
            }
            progress?.Report(100);
        }
    }
}
