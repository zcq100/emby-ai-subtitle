using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using System.Threading;
using System.Threading.Tasks;
using Emby.AiSubtitle.Configuration;
using Emby.AiSubtitle.Subtitles;
using MediaBrowser.Common;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Globalization;
using MediaBrowser.Model.Logging;

namespace Emby.AiSubtitle.Services
{
    public class TranslationJob
    {
        public string Id { get; set; }
        public string ItemId { get; set; }
        public string ItemName { get; set; }
        public string SeriesName { get; set; }
        public string TargetLanguage { get; set; }
        public int? SourceStreamIndex { get; set; }
        public string SourceLanguage { get; set; }
        public string SourceCodec { get; set; }
        public string Status { get; set; } = "queued";
        public int TotalCues { get; set; }
        public int TranslatedCues { get; set; }
        public string Error { get; set; }
        public string OutputPath { get; set; }
        public string OutputSha256 { get; set; }
        public string ServiceEndpoint { get; set; }
        public string ServiceModel { get; set; }
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }

        private readonly List<string> _log = new List<string>();

        /// <summary>任务日志快照，用于接口序列化。</summary>
        public List<string> Log
        {
            get
            {
                lock (_log)
                {
                    return _log.ToList();
                }
            }
            set
            {
                lock (_log)
                {
                    _log.Clear();
                    if (value != null)
                        _log.AddRange(value);
                }
            }
        }

        internal void AddLog(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;
            var line = DateTime.Now.ToString("HH:mm:ss") + " " + message;
            if (line.Length > 1000)
                line = line.Substring(0, 1000) + "...";
            lock (_log)
            {
                _log.Add(line);
                if (_log.Count > 300)
                    _log.RemoveAt(0);
            }
        }
    }

    public class TranslationManager
    {
        private const int DefaultMaxStoredJobs = 500;

        private static readonly JsonSerializerOptions JobJsonOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false
        };

        private readonly IApplicationHost _host;
        private readonly Func<PluginConfiguration> _configProvider;
        private readonly ILogger _logger;
        private readonly string _storagePath;
        private readonly object _persistLock = new object();
        private DateTime _lastProgressSave = DateTime.MinValue;

        private readonly ConcurrentDictionary<string, TranslationJob> _jobs = new ConcurrentDictionary<string, TranslationJob>();
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _cts = new ConcurrentDictionary<string, CancellationTokenSource>();
        private readonly object _enqueueLock = new object();
        private readonly SemaphoreSlim _jobSemaphore;

        private int GetMaxStoredJobs()
        {
            try
            {
                var configured = _configProvider() != null ? _configProvider().MaxHistoryJobs : DefaultMaxStoredJobs;
                return Math.Max(20, Math.Min(5000, configured));
            }
            catch
            {
                return DefaultMaxStoredJobs;
            }
        }

        public TranslationManager(IApplicationHost host, Func<PluginConfiguration> configProvider, ILogger logger, string storagePath = null)
        {
            _host = host;
            _configProvider = configProvider;
            _logger = logger;
            _storagePath = storagePath;
            var configuredConcurrency = PluginConfiguration.DefaultJobConcurrency;
            try { configuredConcurrency = Math.Max(1, Math.Min(10, _configProvider()?.JobConcurrency ?? PluginConfiguration.DefaultJobConcurrency)); } catch { }
            _jobSemaphore = new SemaphoreSlim(configuredConcurrency, configuredConcurrency);
            LoadStoredJobs();
        }

        private void LoadStoredJobs()
        {
            if (string.IsNullOrEmpty(_storagePath)) return;
            try
            {
                var legacyPath = Path.ChangeExtension(_storagePath, ".json");
                if (!File.Exists(_storagePath) && File.Exists(legacyPath))
                {
                    var legacy = JsonSerializer.Deserialize<List<TranslationJob>>(File.ReadAllText(legacyPath, Encoding.UTF8), JobJsonOptions);
                    if (legacy != null) foreach (var item in legacy) if (item != null && !string.IsNullOrEmpty(item.Id)) _jobs[item.Id] = item;
                    if (_jobs.Count > 0) SaveJobs();
                }
                using (var db = OpenDatabase()) using (var cmd = db.CreateCommand()) { cmd.CommandText = "SELECT Payload FROM Jobs ORDER BY CreatedAt DESC"; using (var r = cmd.ExecuteReader()) while (r.Read()) { var job = JsonSerializer.Deserialize<TranslationJob>(r.GetString(0), JobJsonOptions); if (job == null || string.IsNullOrEmpty(job.Id)) continue; if (job.Status == "queued" || job.Status == "running") { job.Status = "failed"; job.Error = "服务重启，任务已中断"; job.CompletedAt = DateTime.UtcNow; } _jobs[job.Id] = job; } } _logger?.Info("AI Subtitle: 已加载 {0} 条历史任务记录", _jobs.Count); } catch (Exception ex) { _logger?.Warn("AI Subtitle: 读取 SQLite 任务记录失败: " + ex.Message); }
        }
        private SqliteConnection OpenDatabase()
        {
            // Emby can load plugins in separate contexts. Initialize the
            // provider in the same context that Microsoft.Data.Sqlite uses.
            SQLitePCL.Batteries.Init();
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlite3());
            var dir = Path.GetDirectoryName(_storagePath); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); var db = new SqliteConnection("Data Source=" + _storagePath); db.Open(); using (var c = db.CreateCommand()) { c.CommandText = "CREATE TABLE IF NOT EXISTS Jobs (Id TEXT PRIMARY KEY, CreatedAt TEXT NOT NULL, Payload TEXT NOT NULL); CREATE INDEX IF NOT EXISTS IX_Jobs_CreatedAt ON Jobs(CreatedAt DESC); CREATE TABLE IF NOT EXISTS SubtitleCues (JobId TEXT NOT NULL, CueId INTEGER NOT NULL, Timing TEXT NOT NULL, SourceText TEXT NOT NULL, TranslatedText TEXT NOT NULL, Completed INTEGER NOT NULL DEFAULT 1, PRIMARY KEY(JobId, CueId));"; c.ExecuteNonQuery(); try { c.CommandText = "ALTER TABLE SubtitleCues ADD COLUMN Completed INTEGER NOT NULL DEFAULT 1"; c.ExecuteNonQuery(); } catch { } } return db;
        }

        private void SaveJobs()
        {
            if (string.IsNullOrEmpty(_storagePath)) return;
            lock (_persistLock)
            {
                try
                {
                    using (var db = OpenDatabase()) using (var tx = db.BeginTransaction())
                    {
                        using (var clear = db.CreateCommand()) { clear.Transaction = tx; clear.CommandText = "DELETE FROM Jobs"; clear.ExecuteNonQuery(); }
                        foreach (var job in _jobs.Values.OrderByDescending(j => j.Status != "completed").ThenByDescending(j => j.CreatedAt).Take(GetMaxStoredJobs() + _jobs.Values.Count(j => j.Status != "completed")))
                        using (var cmd = db.CreateCommand()) { cmd.Transaction = tx; cmd.CommandText = "INSERT INTO Jobs (Id, CreatedAt, Payload) VALUES ($id, $created, $payload)"; cmd.Parameters.AddWithValue("$id", job.Id); cmd.Parameters.AddWithValue("$created", job.CreatedAt.ToString("O")); cmd.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(job, JobJsonOptions)); cmd.ExecuteNonQuery(); }
                        tx.Commit();
                    }
                }
                catch (Exception ex) { _logger?.Warn("AI Subtitle: 保存 SQLite 任务记录失败: " + ex.Message); }
            }
        }

        private void SaveCueBatch(string jobId, IReadOnlyList<SubtitleCue> cues)
        {
            if (string.IsNullOrEmpty(_storagePath) || cues == null || cues.Count == 0) return;
            lock (_persistLock) using (var db = OpenDatabase()) using (var tx = db.BeginTransaction()) { foreach (var cue in cues) using (var cmd = db.CreateCommand()) { cmd.Transaction = tx; cmd.CommandText = "INSERT OR REPLACE INTO SubtitleCues(JobId,CueId,Timing,SourceText,TranslatedText,Completed) VALUES($j,$i,$t,$s,$x,1)"; cmd.Parameters.AddWithValue("$j", jobId); cmd.Parameters.AddWithValue("$i", cue.Id); cmd.Parameters.AddWithValue("$t", cue.Timing ?? ""); cmd.Parameters.AddWithValue("$s", cue.Text ?? ""); cmd.Parameters.AddWithValue("$x", cue.Text ?? ""); cmd.ExecuteNonQuery(); } tx.Commit(); }
        }

        private int LoadCompletedCues(string jobId, SubtitleDocument document)
        {
            if (string.IsNullOrEmpty(_storagePath) || document == null) return 0;
            var count = 0;
            using (var db = OpenDatabase()) using (var cmd = db.CreateCommand()) { cmd.CommandText = "SELECT CueId, TranslatedText FROM SubtitleCues WHERE JobId=$j AND Completed=1"; cmd.Parameters.AddWithValue("$j", jobId); using (var r = cmd.ExecuteReader()) while (r.Read()) { var cue = document.Cues.FirstOrDefault(c => c.Id == r.GetInt32(0)); if (cue != null) { cue.Text = r.GetString(1); cue.IsCompleted = true; count++; } } }
            return count;
        }

        private void ClearCueDetails(string jobId) { using (var db = OpenDatabase()) using (var cmd = db.CreateCommand()) { cmd.CommandText = "DELETE FROM SubtitleCues WHERE JobId=$j"; cmd.Parameters.AddWithValue("$j", jobId); cmd.ExecuteNonQuery(); } }

        public TranslationJob Resume(string id)
        {
            var job = GetJob(id);
            if (job == null || (job.Status != "cancelled" && job.Status != "failed")) return null;
            var item = _host.Resolve<ILibraryManager>().GetItemById(Guid.Parse(job.ItemId));
            if (item == null) return null;
            CancellationTokenSource cts;
            lock (_enqueueLock)
            {
                job.Status = "queued";
                job.Error = null;
                job.CompletedAt = null;
                job.AddLog("开始恢复任务，将跳过已完成字幕");
                cts = new CancellationTokenSource();
                _cts[job.Id] = cts;
                SaveJobs();
            }
            Task.Run(() => RunJobAsync(job, cts.Token));
            return job;
        }

        public IReadOnlyList<TranslationJob> GetJobs()
        {
            return _jobs.Values
                .OrderByDescending(j => j.CreatedAt)
                .ToList();
        }
        public UsageResponse GetUsage() { var jobs = _jobs.Values.ToList(); Func<TranslationJob,string> day = j => j.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd"); Func<TranslationJob,string> month = j => j.CreatedAt.ToLocalTime().ToString("yyyy-MM"); var r = new UsageResponse { Success = true, TaskCount = jobs.Count, SubtitleLineCount = jobs.Sum(j => (long)j.TranslatedCues), PromptTokens = jobs.Sum(j => (long)j.PromptTokens), CompletionTokens = jobs.Sum(j => (long)j.CompletionTokens), TotalTokens = jobs.Sum(j => (long)j.TotalTokens) }; r.Daily = jobs.GroupBy(day).OrderBy(x => x.Key).Select(x => new UsagePoint { Period = x.Key, Tokens = x.Sum(j => (long)j.TotalTokens), Tasks = x.LongCount() }).ToList(); r.Monthly = jobs.GroupBy(month).OrderBy(x => x.Key).Select(x => new UsagePoint { Period = x.Key, Tokens = x.Sum(j => (long)j.TotalTokens), Tasks = x.LongCount() }).ToList(); return r; }

        public TranslationJob GetActiveJob(Guid itemId, string targetLanguage)
        {
            var itemIdText = itemId.ToString();
            var lang = (targetLanguage ?? string.Empty).Trim();
            return _jobs.Values.FirstOrDefault(j =>
                (j.Status == "queued" || j.Status == "running") &&
                string.Equals(j.ItemId, itemIdText, StringComparison.OrdinalIgnoreCase) &&
                string.Equals((j.TargetLanguage ?? string.Empty).Trim(), lang, StringComparison.OrdinalIgnoreCase));
        }

        public bool HasFailedJob(Guid itemId, string targetLanguage)
        {
            var itemIdText = itemId.ToString();
            var lang = (targetLanguage ?? string.Empty).Trim();
            return _jobs.Values.Any(j =>
                j.Status == "failed" &&
                string.Equals(j.ItemId, itemIdText, StringComparison.OrdinalIgnoreCase) &&
                string.Equals((j.TargetLanguage ?? string.Empty).Trim(), lang, StringComparison.OrdinalIgnoreCase));
        }

        public TranslationJob GetJob(string id)
        {
            TranslationJob job;
            return id != null && _jobs.TryGetValue(id, out job) ? job : null;
        }

        public bool Cancel(string id)
        {
            CancellationTokenSource cts;
            if (id != null && _cts.TryGetValue(id, out cts))
            {
                try { cts.Cancel(); } catch { }
                return true;
            }
            return false;
        }

        public TranslationJob Enqueue(BaseItem item, string targetLanguage, int? sourceStreamIndex)
        {
            return Enqueue(item, targetLanguage, sourceStreamIndex, null, null);
        }

        public TranslationJob Enqueue(BaseItem item, string targetLanguage, int? sourceStreamIndex, string endpoint, string model)
        {
            if (item == null)
                throw new TranslationException("找不到媒体条目。");

            var config = _configProvider();
            endpoint = string.IsNullOrWhiteSpace(endpoint) ? config.Endpoint : endpoint.Trim();
            model = string.IsNullOrWhiteSpace(model) ? config.Model : model.Trim();
            if (string.IsNullOrWhiteSpace(endpoint))
                throw new TranslationException("尚未配置 AI 服务端点，请先在插件设置中填写 Endpoint。");
            if (string.IsNullOrWhiteSpace(model))
                throw new TranslationException("尚未配置模型名称，请先在插件设置中填写 Model。");

            var language = string.IsNullOrWhiteSpace(targetLanguage)
                ? (string.IsNullOrWhiteSpace(config.TargetLanguage) ? "zh-CN" : config.TargetLanguage.Trim())
                : targetLanguage.Trim();

            TranslationJob job;
            CancellationTokenSource cts;
            var itemIdText = item.Id.ToString();
            lock (_enqueueLock)
            {
                // 同一媒体 + 同一目标语言已有进行中的任务时直接复用，避免重复提交/重复消耗 token
                var existing = _jobs.Values.FirstOrDefault(j =>
                    (j.Status == "queued" || j.Status == "running") &&
                    string.Equals(j.ItemId, itemIdText, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals((j.TargetLanguage ?? string.Empty).Trim(), language, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    _logger?.Info("AI Subtitle: 条目 {0} 已有进行中的翻译任务 [{1}]，跳过重复创建", item.Name, existing.Id);
                    return existing;
                }

                job = new TranslationJob
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ItemId = itemIdText,
                    ItemName = item.Name,
                    SeriesName = (item as MediaBrowser.Controller.Entities.TV.Episode)?.SeriesName,
                    TargetLanguage = language,
                    SourceStreamIndex = sourceStreamIndex,
                    ServiceEndpoint = endpoint,
                    ServiceModel = model,
                    Status = "queued",
                    CreatedAt = DateTime.UtcNow
                };

                job.AddLog("创建任务：" + item.Name + " -> " + language + "，源字幕：" +
                    (sourceStreamIndex.HasValue ? "#" + sourceStreamIndex.Value : "自动选择"));

                _jobs[job.Id] = job;
                TrimOldJobs();
                SaveJobs();

                cts = new CancellationTokenSource();
                _cts[job.Id] = cts;
            }

            Task.Run(() => RunJobAsync(job, cts.Token));
            return job;
        }

        /// <summary>供计划任务使用：同步等待翻译完成。</summary>
        public Task<TranslationJob> TranslateAsync(BaseItem item, string targetLanguage, int? sourceStreamIndex, CancellationToken ct)
        {
            return TranslateAsync(item, targetLanguage, sourceStreamIndex, ct, null, null);
        }

        public async Task<TranslationJob> TranslateAsync(BaseItem item, string targetLanguage, int? sourceStreamIndex, CancellationToken ct, string endpoint, string model)
        {
            var job = Enqueue(item, targetLanguage, sourceStreamIndex, endpoint, model);
            try
            {
                while (!ct.IsCancellationRequested)
                {
                if (job.Status == "completed" || job.Status == "failed" || job.Status == "cancelled")
                    return job;
                await Task.Delay(300, ct).ConfigureAwait(false);
            }
                Cancel(job.Id);
                return job;
            }
            catch (OperationCanceledException)
            {
                Cancel(job.Id);
                throw;
            }
        }

        private void TrimOldJobs()
        {
            var maxStored = GetMaxStoredJobs();
            if (_jobs.Count <= maxStored)
                return;

            var stale = _jobs.Values
                .Where(j => j.Status == "completed")
                .OrderBy(j => j.CreatedAt)
                .Take(_jobs.Count - maxStored)
                .ToList();
            foreach (var job in stale)
            {
                TranslationJob removed;
                _jobs.TryRemove(job.Id, out removed);
            }
        }

        private async Task RunJobAsync(TranslationJob job, CancellationToken ct)
        {
            var slotAcquired = false;
            try
            {
                await _jobSemaphore.WaitAsync(ct).ConfigureAwait(false);
                slotAcquired = true;
            }
            catch (OperationCanceledException)
            {
                job.Status = "cancelled";
                job.Error = "任务已暂停";
                job.CompletedAt = DateTime.UtcNow;
                job.AddLog("任务已暂停");
                SaveJobs();
                _cts.TryRemove(job.Id, out var queuedCts);
                if (queuedCts != null) queuedCts.Dispose();
                return;
            }
            job.Status = "running";
            job.StartedAt = DateTime.UtcNow;
            job.AddLog("任务开始");
            SaveJobs();
            try
            {
                var itemGuid = Guid.Parse(job.ItemId);
                var libraryManager = _host.Resolve<ILibraryManager>();
                var item = libraryManager.GetItemById(itemGuid);
                if (item == null)
                    throw new TranslationException("媒体条目不存在，可能已被移除。");

                job.AddLog("媒体文件：" + item.Path);
                var loc = _host.TryResolve<ILocalizationManager>();
                var subtitleEncoder = _host.TryResolve<ISubtitleEncoder>();

                var sources = GetMediaSources(item);
                var source = sources.FirstOrDefault();
                if (source == null)
                    throw new TranslationException("该媒体没有可用的媒体源。");
                job.AddLog("媒体源数量：" + sources.Count + "，媒体源：" + (source.Path ?? item.Path));

                var stream = SubtitleExtractor.PickSourceStream(source, job.TargetLanguage, loc, job.SourceStreamIndex);
                if (stream == null)
                    throw new TranslationException("没有找到可用的文本字幕。自动选择会跳过强制字幕（Forced），如需翻译请手动选择。");
                if (!SubtitleExtractor.IsTextStream(stream))
                    throw new TranslationException("所选字幕不是文本字幕，无法翻译。");

                job.SourceLanguage = stream.Language;
                job.SourceCodec = stream.Codec;
                job.AddLog("已选字幕流 #" + stream.Index + "：语言=" + (stream.Language ?? "未标注") +
                    "，格式=" + (stream.Codec ?? "未知") + "，来源=" + (stream.IsExternal ? "外挂 " + stream.Path : "内嵌"));

                _logger.Info("AI Subtitle: 开始翻译 [{0}] {1} -> {2} (stream {3}, {4})",
                    job.Id, job.ItemName, job.TargetLanguage, stream.Index, stream.Codec);

                job.AddLog("正在提取字幕...");
                var sourceText = await SubtitleExtractor.ExtractAsync(item, source, stream, subtitleEncoder, _logger, ct).ConfigureAwait(false);
                job.AddLog("字幕提取完成，共 " + (sourceText ?? string.Empty).Length + " 字符");

                job.AddLog("正在解析字幕...");
                var document = SubtitleParser.Parse(sourceText, stream.IsExternal ? stream.Path : null);
                if (document.Cues.Count == 0)
                {
                    job.AddLog("字幕解析结果为空，内容开头预览：" + Truncate(sourceText, 500));
                    throw new TranslationException("字幕内容为空或无法解析。");
                }
                job.AddLog("字幕解析完成，共 " + document.Cues.Count + " 条");
                var restoredCues = LoadCompletedCues(job.Id, document);
                if (restoredCues > 0)
                {
                    job.TranslatedCues = restoredCues;
                    job.AddLog("已恢复 " + restoredCues + " 条已完成字幕，将跳过这些片段");
                    SaveJobs();
                }

                job.TotalCues = document.Cues.Count;

                var options = TranslationOptions.FromConfiguration(_configProvider());
                if (!string.IsNullOrWhiteSpace(job.ServiceEndpoint)) options.Endpoint = job.ServiceEndpoint;
                if (!string.IsNullOrWhiteSpace(job.ServiceModel)) options.Model = job.ServiceModel;
                var currentConfig = _configProvider();
                if (currentConfig != null && !string.IsNullOrWhiteSpace(currentConfig.AutoTranslateEndpoint) &&
                    string.Equals(currentConfig.AutoTranslateEndpoint.Trim(), job.ServiceEndpoint, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(currentConfig.AutoTranslateApiKey))
                    options.ApiKey = currentConfig.AutoTranslateApiKey;
                options.TargetLanguage = job.TargetLanguage;
                job.AddLog("调用模型 " + options.Model + "，端点 " + SubtitleTranslator.GetBaseEndpoint(options.Endpoint));

                var translator = new SubtitleTranslator();
                await translator.TranslateDocumentAsync(
                    document,
                    options,
                    (done, total) =>
                    {
                        job.TranslatedCues = done;
                        job.TotalCues = total;
                        if ((DateTime.UtcNow - _lastProgressSave).TotalSeconds >= 3)
                        {
                            _lastProgressSave = DateTime.UtcNow;
                            SaveJobs();
                        }
                    },
                    ct,
                    message => job.AddLog(message),
                    usage =>
                    {
                        job.PromptTokens = usage.PromptTokens;
                        job.CompletionTokens = usage.CompletionTokens;
                        job.TotalTokens = usage.TotalTokens;
                    },
                    cues => SaveCueBatch(job.Id, cues)).ConfigureAwait(false);

                var srt = SubtitleParser.ToSrt(document);
                var outputPath = SubtitleExtractor.BuildOutputPath(item.Path, job.TargetLanguage, loc, job.ServiceModel);
                var directory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                    Directory.CreateDirectory(directory);

                var tempOutput = outputPath + ".tmp." + job.Id;
                File.WriteAllText(tempOutput, srt, new UTF8Encoding(false));
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(tempOutput, outputPath);
                job.OutputPath = outputPath;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    job.OutputSha256 = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(outputPath))).Replace("-", "").ToLowerInvariant();
                if (!string.IsNullOrEmpty(job.OutputSha256) && File.Exists(outputPath)) ClearCueDetails(job.Id);
                job.AddLog("已写入字幕文件：" + outputPath + "（" + srt.Length + " 字符）");

                await TryRefreshItemAsync(item, outputPath, ct, message => job.AddLog(message)).ConfigureAwait(false);

                job.TranslatedCues = job.TotalCues;
                job.Status = "completed";
                job.CompletedAt = DateTime.UtcNow;
                job.AddLog("任务完成");
                SaveJobs();
                _logger.Info("AI Subtitle: 翻译完成 [{0}] -> {1}", job.Id, outputPath);
            }
            catch (OperationCanceledException)
            {
                job.Status = "cancelled";
                job.Error = "任务已暂停";
                job.CompletedAt = DateTime.UtcNow;
                job.AddLog("任务已暂停");
                SaveJobs();
                _logger.Info("AI Subtitle: 翻译任务已暂停 [{0}]", job.Id);
            }
            catch (Exception ex)
            {
                job.Status = "failed";
                job.Error = ex.Message;
                job.CompletedAt = DateTime.UtcNow;
                job.AddLog("任务失败：" + ex.Message);
                job.AddLog(ex.ToString());
                SaveJobs();
                _logger.ErrorException("AI Subtitle: 翻译失败 [{0}]", ex, job.Id);
            }
            finally
            {
                if (slotAcquired) _jobSemaphore.Release();
                CancellationTokenSource cts;
                _cts.TryRemove(job.Id, out cts);
                if (cts != null)
                    cts.Dispose();
            }
        }

        internal static bool CanDeleteOutput(string path, string expectedSha256)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
            if (string.IsNullOrWhiteSpace(expectedSha256)) return false;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var actual = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
                return string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase);
            }
        }

        public DeleteJobResponse DeleteJob(string id, bool deleteSubtitle)
        {
            var job = GetJob(id);
            if (job == null)
                return new DeleteJobResponse { Success = false, Error = "任务不存在或已删除。" };
            if (job.Status == "queued" || job.Status == "running")
                return new DeleteJobResponse { Success = false, Error = "任务正在进行中，请先取消后再删除。" };

            var deleted = false;
            if (deleteSubtitle && !string.IsNullOrWhiteSpace(job.OutputPath) && File.Exists(job.OutputPath))
            {
                if (CanDeleteOutput(job.OutputPath, job.OutputSha256))
                {
                    File.Delete(job.OutputPath);
                    deleted = true;
                }
                var itemId = job.ItemId;
                var outputPath = job.OutputPath;
                Task.Run(async () =>
                {
                    try
                    {
                        Guid itemGuid;
                        if (!Guid.TryParse(itemId, out itemGuid))
                            return;
                        var item = _host.Resolve<ILibraryManager>().GetItemById(itemGuid);
                        if (item != null)
                            await TryRefreshItemAsync(item, outputPath, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                        // 删除字幕后的刷新失败不影响任务删除结果
                    }
                });
            }

            TranslationJob removed;
            _jobs.TryRemove(id, out removed);
            SaveJobs();
            return new DeleteJobResponse { Success = true, SubtitleDeleted = deleted };
        }

        public int CleanJobs(string status)
        {
            if (status != "failed" && status != "completed" && status != "cancelled") return 0;
            var jobs = _jobs.Values.Where(j => j.Status == status).ToList();
            foreach (var job in jobs) { if (status == "cancelled") ClearCueDetails(job.Id); _jobs.TryRemove(job.Id, out var ignored); }
            SaveJobs(); return jobs.Count;
        }

        public async Task<CompareResponse> GetComparisonAsync(string id, int startIndex, int limit, string filter, CancellationToken ct)
        {
            var job = GetJob(id);
            if (job == null)
                return new CompareResponse { Success = false, Error = "任务不存在或已删除。" };

            Guid itemGuid;
            if (!Guid.TryParse(job.ItemId, out itemGuid))
                return new CompareResponse { Success = false, Error = "无效的媒体条目 ID。" };

            var item = _host.Resolve<ILibraryManager>().GetItemById(itemGuid);
            if (item == null)
                return new CompareResponse { Success = false, Error = "媒体条目不存在，可能已被移除。" };

            var loc = _host.TryResolve<ILocalizationManager>();
            var subtitleEncoder = _host.TryResolve<ISubtitleEncoder>();
            var sources = GetMediaSources(item);
            var source = sources.FirstOrDefault();
            if (source == null)
                return new CompareResponse { Success = false, Error = "该媒体没有可用的媒体源。" };

            var stream = SubtitleExtractor.PickSourceStream(source, job.TargetLanguage, loc, job.SourceStreamIndex);
            if (stream == null)
                return new CompareResponse { Success = false, Error = "找不到源字幕流。" };

            var response = new CompareResponse
            {
                Success = true,
                ItemName = job.SeriesName != null ? job.SeriesName + " - " + job.ItemName : job.ItemName,
                TargetLanguage = job.TargetLanguage,
                SourceLanguage = job.SourceLanguage ?? stream.Language
            };

            var notes = new List<string>();
            SubtitleDocument sourceDoc = null;
            try
            {
                var sourceText = await SubtitleExtractor.ExtractAsync(item, source, stream, subtitleEncoder, _logger, ct).ConfigureAwait(false);
                var parsed = SubtitleParser.Parse(sourceText, stream.IsExternal ? stream.Path : null);
                if (parsed.Cues.Count > 0)
                    sourceDoc = parsed;
                else
                    notes.Add("源字幕内容解析为空");
            }
            catch (Exception ex)
            {
                notes.Add("读取源字幕失败: " + ex.Message);
            }

            SubtitleDocument targetDoc = null;
            if (!string.IsNullOrWhiteSpace(job.OutputPath) && File.Exists(job.OutputPath))
            {
                try
                {
                    var targetText = TextEncodingHelper.Decode(File.ReadAllBytes(job.OutputPath));
                    var parsed = SubtitleParser.Parse(targetText, ".srt");
                    if (parsed.Cues.Count > 0)
                        targetDoc = parsed;
                }
                catch (Exception ex)
                {
                    notes.Add("读取 AI 字幕失败: " + ex.Message);
                }
            }
            else
            {
                try
                {
                    targetDoc = new SubtitleDocument();
                    using (var db = OpenDatabase()) using (var cmd = db.CreateCommand())
                    {
                        cmd.CommandText = "SELECT Timing, TranslatedText FROM SubtitleCues WHERE JobId=$j AND Completed=1 ORDER BY CueId";
                        cmd.Parameters.AddWithValue("$j", job.Id);
                        using (var r = cmd.ExecuteReader()) while (r.Read()) targetDoc.Cues.Add(new SubtitleCue { Timing = r.GetString(0), Text = r.GetString(1) });
                    }
                    if (targetDoc.Cues.Count == 0) targetDoc = null;
                }
                catch (Exception ex) { notes.Add("读取已完成字幕片段失败: " + ex.Message); }
                if (targetDoc == null) notes.Add("任务尚无已生成的 AI 字幕");
            }

            var cues = new List<CompareCueInfo>();
            if (targetDoc != null && targetDoc.Cues.Count > 0)
            {
                var sourceByTiming = new Dictionary<string, Queue<SubtitleCue>>(StringComparer.Ordinal);
                if (sourceDoc != null)
                {
                    foreach (var sc in sourceDoc.Cues)
                    {
                        var key = SubtitleTime.NormalizeTiming(sc.Timing);
                        Queue<SubtitleCue> queue;
                        if (!sourceByTiming.TryGetValue(key, out queue))
                        {
                            queue = new Queue<SubtitleCue>();
                            sourceByTiming[key] = queue;
                        }
                        queue.Enqueue(sc);
                    }
                }

                var compareCount = sourceDoc != null && sourceDoc.Cues.Count > targetDoc.Cues.Count ? sourceDoc.Cues.Count : targetDoc.Cues.Count;
                for (var i = 0; i < compareCount; i++)
                {
                    var tc = i < targetDoc.Cues.Count ? targetDoc.Cues[i] : null;
                    var timing = SubtitleTime.NormalizeTiming(tc != null ? tc.Timing : sourceDoc.Cues[i].Timing);
                    var sourceText = string.Empty;
                    if (sourceDoc != null && sourceDoc.Cues.Count > 0)
                    {
                        Queue<SubtitleCue> queue;
                        if (sourceByTiming.TryGetValue(timing, out queue) && queue.Count > 0)
                            sourceText = queue.Dequeue().Text;
                        else if (i < sourceDoc.Cues.Count)
                            sourceText = sourceDoc.Cues[i].Text;
                    }

                    cues.Add(new CompareCueInfo
                    {
                        Timing = timing,
                        Source = sourceText,
                        Translation = tc == null ? string.Empty : tc.Text
                    });
                }
            }
            else if (sourceDoc != null)
            {
                foreach (var sc in sourceDoc.Cues)
                {
                    cues.Add(new CompareCueInfo
                    {
                        Timing = SubtitleTime.NormalizeTiming(sc.Timing),
                        Source = sc.Text,
                        Translation = string.Empty
                    });
                }
            }

            var total = cues.Count;
            response.CompletedCount = cues.Count(c => !string.IsNullOrWhiteSpace(c.Translation));
            response.IncompleteCount = cues.Count - response.CompletedCount;
            if (string.Equals(filter, "incomplete", StringComparison.OrdinalIgnoreCase)) cues = cues.Where(c => string.IsNullOrWhiteSpace(c.Translation)).ToList();
            else if (string.Equals(filter, "completed", StringComparison.OrdinalIgnoreCase)) cues = cues.Where(c => !string.IsNullOrWhiteSpace(c.Translation)).ToList();
            total = cues.Count;
            if (startIndex < 0) startIndex = 0;
            if (limit <= 0) limit = 200;
            if (limit > 500) limit = 500;
            response.TotalCount = total;
            response.StartIndex = startIndex;
            response.Limit = limit;
            response.Cues = cues.Skip(startIndex).Take(limit).ToList();
            response.HasMore = startIndex + response.Cues.Count < total;
            response.Note = notes.Count > 0 ? string.Join("；", notes) : null;
            return response;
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

        private async Task TryRefreshItemAsync(BaseItem item, string outputPath, CancellationToken ct, Action<string> log = null)
        {
            try
            {
                var fileSystem = _host.TryResolve<MediaBrowser.Model.IO.IFileSystem>();
                if (fileSystem == null)
                    return;

                var options = new MetadataRefreshOptions(new DirectoryService(_logger, fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.Default,
                    ImageRefreshMode = MetadataRefreshMode.ValidationOnly,
                    ReplaceAllMetadata = false,
                    ForceSave = false,
                    EnableRemoteContentProbe = false,
                    EnableSubtitleDownloading = false,
                    EnableThumbnailImageExtraction = false
                };
                await item.RefreshMetadata(options, ct).ConfigureAwait(false);
                log?.Invoke("已刷新媒体条目");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 刷新失败不影响翻译结果，Emby 下次扫描媒体库时仍会发现新字幕
                log?.Invoke("刷新媒体条目失败：" + ex.Message);
                _logger.Warn("AI Subtitle: 刷新媒体条目失败（字幕文件已写入 {0}）: {1}", outputPath, ex.Message);
            }
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
                return value ?? string.Empty;
            return value.Substring(0, maxLength) + "...";
        }
    }
}
