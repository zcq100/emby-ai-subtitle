using System;
using MediaBrowser.Model.Plugins;

namespace Emby.AiSubtitle.Configuration
{
    /// <summary>
    /// 插件配置，保存在 Emby 的 plugin configurations 目录（XML）。
    /// </summary>
    public class PluginConfiguration : BasePluginConfiguration
    {

        /// <summary>
        /// OpenAI 兼容服务的端点，例如 https://api.openai.com/v1，
        /// 也可以直接填写完整的 .../chat/completions 地址。
        /// </summary>
        public string Endpoint { get; set; } = "https://api.openai.com/v1";

        /// <summary>
        /// API Key，通过 Authorization: Bearer 发送。本地服务可留空。
        /// </summary>
        public string ApiKey { get; set; } = string.Empty;

        /// <summary>
        /// 模型名称。
        /// </summary>
        public string Model { get; set; } = "gpt-4o-mini";
        /// <summary>计划任务专用端点，留空时继承全局端点。</summary>
        public string AutoTranslateEndpoint { get; set; } = string.Empty;

        /// <summary>计划任务专用 API Key，留空时继承全局 API Key。</summary>
        public string AutoTranslateApiKey { get; set; } = string.Empty;

        /// <summary>计划任务专用模型，留空时继承全局模型。</summary>
        public string AutoTranslateModel { get; set; } = string.Empty;

        /// <summary>
        /// 默认目标语言，如 zh-CN、zh-TW、en、ja。
        /// </summary>
        public string TargetLanguage { get; set; } = "zh-CN";

        /// <summary>
        /// 附加给模型的翻译要求（可选）。
        /// </summary>
        public string ExtraPrompt { get; set; } = string.Empty;

        /// <summary>
        /// 每次请求最多翻译多少条字幕。
        /// </summary>
        public int BatchSize { get; set; } = 40;

        /// <summary>
        /// 每次请求发送的字幕文本字符上限。
        /// </summary>
        public int MaxCharsPerRequest { get; set; } = 6000;

        /// <summary>
        /// 单次 HTTP 请求超时时间（秒）。
        /// </summary>
        public int TimeoutSeconds { get; set; } = 120;

        /// <summary>
        /// 单个翻译任务内的并发批次数（1-10）。
        /// </summary>
        public int TaskConcurrency { get; set; } = DefaultTaskConcurrency;
        public const int DefaultTaskConcurrency = 5;

        /// <summary>同时运行的翻译任务数。</summary>
        public int JobConcurrency { get; set; } = DefaultJobConcurrency;
        public const int DefaultJobConcurrency = 3;

        /// <summary>
        /// 是否启用计划任务，自动翻译缺少目标语言字幕的媒体。
        /// </summary>
        public bool AutoTranslateMissing { get; set; }

        /// <summary>
        /// 每次自动任务最多翻译多少个媒体条目。
        /// </summary>
        public int AutoTranslateMaxItems { get; set; } = 3;

        /// <summary>
        /// 任务历史保留数量（20-5000）。
        /// </summary>
        public int MaxHistoryJobs { get; set; } = 500;

        /// <summary>
        /// 自动任务跳过已有翻译失败记录的字幕，避免反复尝试消耗 token。
        /// </summary>
        public bool AutoTranslateSkipFailed { get; set; } = true;

        /// <summary>
        /// 自动任务跳过无法翻译的字幕（没有文本字幕，例如仅图形字幕）。
        /// </summary>
        public bool AutoTranslateSkipUntranslatable { get; set; } = true;

        /// <summary>
        /// 播放缺少目标语言字幕的媒体时自动创建翻译任务。
        /// </summary>
        public bool AutoTranslateOnPlayback { get; set; }
        public string CachedLatestVersion { get; set; } = string.Empty;
        public string CachedReleaseNotes { get; set; } = string.Empty;
        public bool CachedHasUpdate { get; set; }
        public DateTime? CachedUpdateCheckedAt { get; set; }
    }
}
