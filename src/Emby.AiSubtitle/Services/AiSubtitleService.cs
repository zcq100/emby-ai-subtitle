using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Emby.AiSubtitle.Subtitles;
using MediaBrowser.Common;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;

namespace Emby.AiSubtitle.Services
{
    /// <summary>
    /// 插件自定义 REST 接口（均要求 Emby 管理员权限）。
    /// </summary>
    public class AiSubtitleService : IService, IRequiresRequest
    {
        private readonly ISessionContext _sessionContext;
        private readonly ILogger _logger;

        public IRequest Request { get; set; }

        public AiSubtitleService(ISessionContext sessionContext, ILogManager logManager)
        {
            _sessionContext = sessionContext;
            var lm = logManager ?? (Plugin.Instance != null ? Plugin.Instance.Host.TryResolve<ILogManager>() : null);
            _logger = lm != null ? lm.GetLogger("AiSubtitle") : null;
        }

        public object Get(GetItemsRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new ItemsResponse { Success = false, Error = authError };

            try
            {
                var config = Plugin.Instance.Configuration;
                var targetLanguage = string.IsNullOrWhiteSpace(request.TargetLanguage)
                    ? (string.IsNullOrWhiteSpace(config.TargetLanguage) ? "zh-CN" : config.TargetLanguage.Trim())
                    : request.TargetLanguage.Trim();
                var onlyMissing = request.OnlyMissing ?? true;
                var inspector = new MediaInspector(Plugin.Instance.Host, _logger, Plugin.Instance.IgnoreList);
                var page = inspector.Query(targetLanguage, request.Search, onlyMissing, request.StartIndex ?? 0, request.Limit ?? 50, request.IncludeIgnored ?? false);
                return new ItemsResponse
                {
                    Success = true,
                    Items = page.Items,
                    TotalCount = page.TotalCount,
                    Exhausted = page.Exhausted
                };
            }
            catch (Exception ex)
            {
                return new ItemsResponse { Success = false, Error = ex.Message };
            }
        }

        public object Get(GetVersionRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null) return new VersionResponse { Success = false };
            var c = Plugin.Instance.Configuration;
            return new VersionResponse { Success = true, CurrentVersion = UpdateChecker.GetCurrentVersion(), LatestVersion = c.CachedLatestVersion, HasUpdate = c.CachedHasUpdate, ReleaseNotes = c.CachedReleaseNotes };
        }
        public object Get(GetUsageRequest request) { var authError = CheckAdmin(); return authError != null ? new UsageResponse { Success = false } : Plugin.Instance.Jobs.GetUsage(); }

        public object Post(TranslateRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new TranslateResponse { Success = false, Error = authError };

            try
            {
                Guid itemGuid;
                if (string.IsNullOrWhiteSpace(request.ItemId) || !Guid.TryParse(request.ItemId, out itemGuid))
                    return new TranslateResponse { Success = false, Error = "无效的媒体条目 ID。" };

                var libraryManager = Plugin.Instance.Host.Resolve<ILibraryManager>();
                var item = libraryManager.GetItemById(itemGuid);
                if (item == null)
                    return new TranslateResponse { Success = false, Error = "找不到该媒体条目。" };

                var job = Plugin.Instance.Jobs.Enqueue(item, request.TargetLanguage, request.SourceStreamIndex);
                return new TranslateResponse { Success = true, Job = job };
            }
            catch (TranslationException ex)
            {
                return new TranslateResponse { Success = false, Error = ex.Message };
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("AI Subtitle: 创建翻译任务失败", ex);
                return new TranslateResponse { Success = false, Error = ex.Message };
            }
        }

        public object Get(GetJobsRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new JobsResponse { Success = false, Error = authError };

            var all = Plugin.Instance.Jobs.GetJobs();
            var startIndex = Math.Max(0, request.StartIndex ?? 0);
            var limit = request.Limit ?? 20;
            if (limit <= 0) limit = 20;
            if (limit > 100) limit = 100;

            return new JobsResponse
            {
                Success = true,
                Jobs = all.Skip(startIndex).Take(limit).ToList(),
                TotalCount = all.Count,
                ActiveCount = all.Count(j => j.Status == "queued" || j.Status == "running"),
                StartIndex = startIndex,
                Limit = limit
            };
        }

        public object Post(CancelJobRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new CancelJobResponse { Success = false, Error = authError };

            var cancelled = Plugin.Instance.Jobs.Cancel(request.JobId);
            return new CancelJobResponse
            {
                Success = cancelled,
                Error = cancelled ? null : "任务不存在或已结束。"
            };
        }

        public object Post(ResumeJobRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null) return new TranslateResponse { Success = false, Error = authError };
            var job = Plugin.Instance.Jobs.Resume(request.JobId);
            return job == null ? new TranslateResponse { Success = false, Error = "任务不存在、状态不可恢复或媒体已移除。" } : new TranslateResponse { Success = true, Job = job };
        }

        public object Post(TestRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new TestResponse { Success = false, Error = authError };

            var config = Plugin.Instance.Configuration;
            var options = TranslationOptions.FromConfiguration(config);
            if (request.Endpoint != null)
                options.Endpoint = request.Endpoint.Trim();
            if (request.ApiKey != null)
                options.ApiKey = request.ApiKey.Trim();
            if (request.Model != null)
                options.Model = request.Model.Trim();

            if (string.IsNullOrWhiteSpace(options.Endpoint))
                return new TestResponse { Success = false, Error = "请先填写 AI 服务端点。" };
            if (string.IsNullOrWhiteSpace(options.Model))
                return new TestResponse { Success = false, Error = "请先填写模型名称。" };

            try
            {
                var translator = new SubtitleTranslator();
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
                {
                    var reply = Task.Run(() => translator.TestConnectionAsync(options, cts.Token)).GetAwaiter().GetResult();
                    return new TestResponse
                    {
                        Success = true,
                        Message = "连接成功，模型回复: " + (reply ?? string.Empty).Trim()
                    };
                }
            }
            catch (TranslationException ex)
            {
                return new TestResponse { Success = false, Error = ex.Message };
            }
            catch (Exception ex)
            {
                return new TestResponse { Success = false, Error = ex.Message };
            }
        }

        public object Post(ModelsRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new ModelsResponse { Success = false, Error = authError };

            var config = Plugin.Instance.Configuration;
            var options = TranslationOptions.FromConfiguration(config);
            if (request.Endpoint != null)
                options.Endpoint = request.Endpoint.Trim();
            if (request.ApiKey != null)
                options.ApiKey = request.ApiKey.Trim();

            if (string.IsNullOrWhiteSpace(options.Endpoint))
                return new ModelsResponse { Success = false, Error = "请先填写 AI 服务端点。" };

            try
            {
                var translator = new SubtitleTranslator();
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35)))
                {
                    var models = Task.Run(() => translator.ListModelsAsync(options, cts.Token)).GetAwaiter().GetResult();
                    return new ModelsResponse { Success = true, Models = models };
                }
            }
            catch (TranslationException ex)
            {
                return new ModelsResponse { Success = false, Error = ex.Message };
            }
            catch (Exception ex)
            {
                return new ModelsResponse { Success = false, Error = ex.Message };
            }
        }

        public object Post(DeleteJobRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new DeleteJobResponse { Success = false, Error = authError };

            try
            {
                return Plugin.Instance.Jobs.DeleteJob(request.JobId, request.DeleteSubtitle);
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("AI Subtitle: 删除任务失败", ex);
                return new DeleteJobResponse { Success = false, Error = ex.Message };
            }
        }

        public object Post(CompareRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new CompareResponse { Success = false, Error = authError };

            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120)))
                {
                    return Task.Run(() => Plugin.Instance.Jobs.GetComparisonAsync(request.JobId, request.StartIndex ?? 0, request.Limit ?? 200, request.Filter, cts.Token)).GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("AI Subtitle: 读取字幕对比失败", ex);
                return new CompareResponse { Success = false, Error = ex.Message };
            }
        }

        public object Post(CleanJobsRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null) return new CleanJobsResponse { Success = false, Error = authError };
            return new CleanJobsResponse { Success = true, Count = Plugin.Instance.Jobs.CleanJobs(request.Status) };
        }

        public object Post(IgnoreRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new IgnoreResponse { Success = false, Error = authError };

            var key = request.Key != null ? request.Key.Trim() : string.Empty;
            if (key.Length == 0 || (!key.StartsWith("item:", StringComparison.OrdinalIgnoreCase) && !key.StartsWith("series:", StringComparison.OrdinalIgnoreCase)))
                return new IgnoreResponse { Success = false, Error = "无效的忽略项。" };

            try
            {
                Plugin.Instance.IgnoreList.Set(key, request.Ignore);
                return new IgnoreResponse { Success = true, Keys = Plugin.Instance.IgnoreList.GetAll() };
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("AI Subtitle: 更新忽略清单失败", ex);
                return new IgnoreResponse { Success = false, Error = ex.Message };
            }
        }

        public object Get(CheckUpdateRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new CheckUpdateResponse { Success = false, Error = authError };

            try
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                {
                    return Task.Run(() => UpdateChecker.CheckAsync(UpdateChecker.GetCurrentVersion(), _logger, cts.Token)).GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                return new CheckUpdateResponse
                {
                    Success = false,
                    Error = ex.Message,
                    CurrentVersion = UpdateChecker.GetCurrentVersion(),
                    ReleaseUrl = UpdateChecker.ReleasesPageUrl
                };
            }
        }

        public object Post(InstallUpdateRequest request)
        {
            var authError = CheckAdmin();
            if (authError != null)
                return new UpdateInstallResponse { Success = false, Error = authError };

            try
            {
                var currentVersion = UpdateChecker.GetCurrentVersion();
                // Emby 通过字节加载插件时 Assembly.Location 为空，优先使用插件宿主提供的路径
                var assemblyPath = Plugin.Instance != null ? Plugin.Instance.AssemblyFilePath : null;
                if (string.IsNullOrWhiteSpace(assemblyPath))
                    assemblyPath = typeof(Plugin).Assembly.Location;
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120)))
                {
                    return Task.Run(() => UpdateChecker.InstallLatestAsync(currentVersion, assemblyPath, _logger, cts.Token)).GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                _logger?.ErrorException("AI Subtitle: 自更新失败", ex);
                return new UpdateInstallResponse { Success = false, Error = ex.Message };
            }
        }

        private string CheckAdmin()
        {
            if (Request == null)
                return "无法验证登录身份，请刷新页面后重试。";

            try
            {
                var sessionContext = _sessionContext ??
                    (Plugin.Instance != null ? Plugin.Instance.Host.TryResolve<ISessionContext>() : null);
                if (sessionContext == null)
                    return "无法验证登录身份，请刷新页面后重试。";

                var user = sessionContext.GetUser(Request);
                if (user == null)
                    return "未登录或登录已失效，请刷新页面后重试。";
                if (user.Policy == null || !user.Policy.IsAdministrator)
                    return "仅 Emby 管理员可以执行此操作。";
                return null;
            }
            catch (Exception ex)
            {
                return "鉴权失败: " + ex.Message;
            }
        }
    }
}
