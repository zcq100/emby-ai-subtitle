using System;
using Emby.AiSubtitle.Configuration;

namespace Emby.AiSubtitle.Subtitles
{
    public class TranslationOptions
    {
        public string Endpoint { get; set; } = "https://api.openai.com/v1";
        public string ApiKey { get; set; } = string.Empty;
        public string Model { get; set; } = "gpt-4o-mini";
        public string TargetLanguage { get; set; } = "zh-CN";
        public string ExtraPrompt { get; set; } = string.Empty;
        public int BatchSize { get; set; } = 40;
        public int MaxCharsPerRequest { get; set; } = 6000;
        public int TimeoutSeconds { get; set; } = 120;
        public int Concurrency { get; set; } = PluginConfiguration.DefaultTaskConcurrency;

        internal static int NormalizeConcurrency(int value) =>
            value < 1 ? PluginConfiguration.DefaultTaskConcurrency : Math.Min(10, value);

        public static TranslationOptions FromConfiguration(PluginConfiguration config)
        {
            return new TranslationOptions
            {
                Endpoint = config.Endpoint ?? string.Empty,
                ApiKey = config.ApiKey ?? string.Empty,
                Model = string.IsNullOrWhiteSpace(config.Model) ? "gpt-4o-mini" : config.Model.Trim(),
                TargetLanguage = string.IsNullOrWhiteSpace(config.TargetLanguage) ? "zh-CN" : config.TargetLanguage.Trim(),
                ExtraPrompt = (config.ExtraPrompt ?? string.Empty).Trim(),
                BatchSize = config.BatchSize <= 0 ? 40 : config.BatchSize,
                MaxCharsPerRequest = config.MaxCharsPerRequest <= 0 ? 6000 : config.MaxCharsPerRequest,
                TimeoutSeconds = config.TimeoutSeconds <= 0 ? 120 : config.TimeoutSeconds,
                Concurrency = NormalizeConcurrency(config.TaskConcurrency)
            };
        }
    }

    public class TokenUsage
    {
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }
    }

    public class TranslationException : System.Exception
    {
        public bool Retryable { get; }

        public TimeSpan? RetryAfter { get; set; }

        public TranslationException(string message, bool retryable = false, System.Exception inner = null)
            : base(message, inner)
        {
            Retryable = retryable;
        }
    }

    /// <summary>模型返回内容无法解析为字幕译文，可通过拆分批次重试。</summary>
    public class ResponseParseException : TranslationException
    {
        public ResponseParseException(string message)
            : base(message)
        {
        }
    }

    /// <summary>请求超出模型上下文/长度限制，可通过拆分批次重试。</summary>
    public class ContextOverflowException : TranslationException
    {
        public ContextOverflowException(string message)
            : base(message)
        {
        }
    }
}
