using System;
using System.Threading;
using System.Threading.Tasks;
using Emby.AiSubtitle.Subtitles;
using MediaBrowser.Model.Logging;

namespace Emby.AiSubtitle.Services
{
    /// <summary>
    /// 自动翻译前的 AI 服务可用性检查（通过 /models 接口探测，结果缓存 60 秒）。
    /// </summary>
    public static class AiServiceHealth
    {
        private static readonly object Lock = new object();
        private static DateTime _lastCheckUtc = DateTime.MinValue;
        private static bool _lastOk;
        private static string _lastKey;
        private static string _lastError;

        public static bool IsConfigured(Configuration.PluginConfiguration config)
        {
            return config != null &&
                !string.IsNullOrWhiteSpace(config.Endpoint) &&
                !string.IsNullOrWhiteSpace(config.Model);
        }

        public static async Task<bool> IsAvailableAsync(TranslationOptions options, ILogger logger, CancellationToken cancellationToken)
        {
            if (options == null || string.IsNullOrWhiteSpace(options.Endpoint) || string.IsNullOrWhiteSpace(options.Model))
                return false;

            var key = (options.Endpoint ?? string.Empty).Trim() + "\n" +
                      (options.ApiKey ?? string.Empty).Trim() + "\n" +
                      (options.Model ?? string.Empty).Trim();

            lock (Lock)
            {
                if (string.Equals(key, _lastKey, StringComparison.Ordinal) &&
                    (DateTime.UtcNow - _lastCheckUtc).TotalSeconds < 60)
                {
                    return _lastOk;
                }
            }

            var ok = false;
            string error = null;
            try
            {
                var translator = new SubtitleTranslator();
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    cts.CancelAfter(TimeSpan.FromSeconds(10));
                    var models = await translator.ListModelsAsync(options, cts.Token).ConfigureAwait(false);
                    ok = models != null && models.Count > 0;
                    if (!ok)
                        error = "模型列表为空";
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }

            lock (Lock)
            {
                _lastKey = key;
                _lastCheckUtc = DateTime.UtcNow;
                _lastOk = ok;
                _lastError = error;
            }

            if (!ok)
                logger?.Warn("AI Subtitle: AI 服务不可用，跳过自动翻译: " + error);
            return ok;
        }

        public static void ResetCache()
        {
            lock (Lock)
            {
                _lastCheckUtc = DateTime.MinValue;
                _lastKey = null;
                _lastOk = false;
                _lastError = null;
            }
        }
    }
}
