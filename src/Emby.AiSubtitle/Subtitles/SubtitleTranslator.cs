using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Emby.AiSubtitle.Subtitles
{
    /// <summary>
    /// 调用 OpenAI 兼容的 /chat/completions 接口翻译字幕条目。
    /// </summary>
    public class SubtitleTranslator
    {
        private static readonly HttpClient SharedClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        private static readonly Regex LetterRegex = new Regex(@"\p{L}", RegexOptions.Compiled);
        private static readonly Regex FencedBlockRegex = new Regex(@"```(?:json)?\s*(.*?)```", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex PipeLineRegex = new Regex(@"^\s*(\d+)\s*(?:\|\|\||\t)\s*(.*)$", RegexOptions.Compiled | RegexOptions.Multiline);
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private readonly HttpClient _httpClient;

        public SubtitleTranslator(HttpClient httpClient = null)
        {
            _httpClient = httpClient ?? SharedClient;
        }

        public static string GetBaseEndpoint(string endpoint)
        {
            if (string.IsNullOrWhiteSpace(endpoint))
                throw new TranslationException("尚未配置 AI 服务端点（Endpoint）。");

            var trimmed = endpoint.Trim();
            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                trimmed = "https://" + trimmed;

            if (trimmed.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                trimmed = trimmed.Substring(0, trimmed.Length - "/chat/completions".Length);

            return trimmed.TrimEnd('/');
        }

        public static string BuildChatCompletionsUrl(string endpoint)
        {
            return GetBaseEndpoint(endpoint) + "/chat/completions";
        }

        public static string BuildModelsUrl(string endpoint)
        {
            var baseUrl = GetBaseEndpoint(endpoint);
            if (baseUrl.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
                return baseUrl;
            return baseUrl + "/models";
        }

        public static string GetLanguagePromptName(string language)
        {
            var key = (language ?? string.Empty).Trim().ToLowerInvariant().Replace('_', '-');
            switch (key)
            {
                case "zh":
                case "zh-cn":
                case "zh-hans":
                case "zhs":
                case "zho":
                case "chi":
                case "chs":
                    return "Simplified Chinese";
                case "zh-tw":
                case "zh-hk":
                case "zh-hant":
                case "zht":
                case "cht":
                    return "Traditional Chinese";
                case "en":
                case "en-us":
                case "en-gb":
                case "eng":
                    return "English";
                case "ja":
                case "jp":
                case "jpn":
                    return "Japanese";
                case "ko":
                case "kor":
                    return "Korean";
                case "fr":
                case "fra":
                case "fre":
                    return "French";
                case "de":
                case "deu":
                case "ger":
                    return "German";
                case "es":
                case "spa":
                    return "Spanish";
                case "ru":
                case "rus":
                    return "Russian";
                case "pt":
                case "por":
                case "pt-br":
                    return "Portuguese";
                case "it":
                case "ita":
                    return "Italian";
                case "ar":
                case "ara":
                    return "Arabic";
                case "th":
                case "tha":
                    return "Thai";
                case "vi":
                case "vie":
                    return "Vietnamese";
                case "id":
                case "ind":
                    return "Indonesian";
                case "ms":
                case "msa":
                case "may":
                    return "Malay";
                case "tr":
                case "tur":
                    return "Turkish";
                case "nl":
                case "nld":
                case "dut":
                    return "Dutch";
                case "pl":
                case "pol":
                    return "Polish";
                case "uk":
                case "ukr":
                    return "Ukrainian";
                case "sv":
                case "swe":
                    return "Swedish";
                case "da":
                case "dan":
                    return "Danish";
                case "fi":
                case "fin":
                    return "Finnish";
                case "no":
                case "nor":
                    return "Norwegian";
                case "el":
                case "ell":
                case "gre":
                    return "Greek";
                case "cs":
                case "ces":
                case "cze":
                    return "Czech";
                case "hu":
                case "hun":
                    return "Hungarian";
                case "ro":
                case "ron":
                case "rum":
                    return "Romanian";
                case "he":
                case "heb":
                    return "Hebrew";
                case "hi":
                case "hin":
                    return "Hindi";
                default:
                    return string.IsNullOrWhiteSpace(language) ? "the target language" : language.Trim();
            }
        }

        /// <summary>测试端点、Key 和模型是否可用。</summary>
        public async Task<string> TestConnectionAsync(TranslationOptions options, CancellationToken cancellationToken)
        {
            var messages = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = "Connectivity test. Reply with OK." }
            };
            var response = await SendChatAsync(options, messages, 0, 16, cancellationToken).ConfigureAwait(false);
            return response.Content;
        }

        /// <summary>从 OpenAI 兼容服务的 /models 接口获取可用模型列表。</summary>
        public async Task<List<string>> ListModelsAsync(TranslationOptions options, CancellationToken cancellationToken)
        {
            var baseUrl = GetBaseEndpoint(options.Endpoint);
            var candidates = new List<string>();
            if (baseUrl.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(baseUrl);
            }
            else
            {
                candidates.Add(baseUrl + "/models");
                // 少数服务的基础地址不带版本号（如 https://api.deepseek.com），补充 /v1/models 兜底
                if (!Regex.IsMatch(baseUrl, @"/v\d+(?:[a-z0-9-]*)?$", RegexOptions.IgnoreCase))
                    candidates.Add(baseUrl + "/v1/models");
            }

            Exception lastError = null;
            foreach (var url in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                    {
                        if (!string.IsNullOrWhiteSpace(options.ApiKey))
                            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey.Trim());
                        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                        {
                            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Min(Math.Max(5, options.TimeoutSeconds), 30)));
                            using (var response = await _httpClient.SendAsync(request, timeoutCts.Token).ConfigureAwait(false))
                            {
                                var responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (!response.IsSuccessStatusCode)
                                {
                                    var status = (int)response.StatusCode;
                                    lastError = new TranslationException("获取模型列表失败 HTTP " + status + ": " + Truncate(responseText, 200));
                                    if (response.StatusCode == HttpStatusCode.NotFound && url != candidates[candidates.Count - 1])
                                        continue;
                                    throw lastError;
                                }

                                return ParseModelsResponse(responseText);
                            }
                        }
                    }
                }
                catch (TranslationException)
                {
                    throw;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = new TranslationException("获取模型列表失败: " + ex.Message, false, ex);
                    if (url != candidates[candidates.Count - 1])
                        continue;
                    throw lastError;
                }
            }

            throw lastError ?? new TranslationException("获取模型列表失败。");
        }

        public static List<string> ParseModelsResponse(string responseText)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse((responseText ?? string.Empty).Trim());
            }
            catch (Exception ex)
            {
                throw new TranslationException("模型列表响应不是合法 JSON: " + Truncate(responseText, 200), false, ex);
            }

            using (doc)
            {
                var root = doc.RootElement;
                JsonElement? array = null;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    array = root;
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    JsonElement data;
                    if (TryGetPropertyIgnoreCase(root, "data", out data) ||
                        TryGetPropertyIgnoreCase(root, "models", out data) ||
                        TryGetPropertyIgnoreCase(root, "result", out data))
                    {
                        if (data.ValueKind == JsonValueKind.Array)
                            array = data;
                    }
                }

                var models = new List<string>();
                if (array.HasValue)
                {
                    foreach (var token in array.Value.EnumerateArray())
                    {
                        string id = null;
                        if (token.ValueKind == JsonValueKind.String)
                        {
                            id = token.GetString();
                        }
                        else if (token.ValueKind == JsonValueKind.Object)
                        {
                            JsonElement idElement;
                            if (TryGetPropertyIgnoreCase(token, "id", out idElement) ||
                                TryGetPropertyIgnoreCase(token, "name", out idElement) ||
                                TryGetPropertyIgnoreCase(token, "model", out idElement))
                            {
                                if (idElement.ValueKind == JsonValueKind.String)
                                    id = idElement.GetString();
                            }
                        }

                        if (!string.IsNullOrWhiteSpace(id))
                            models.Add(id.Trim());
                    }
                }

                var result = models
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(m => m, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (result.Count == 0)
                    throw new TranslationException("未获取到可用模型列表。");
                return result;
            }
        }

        public async Task TranslateDocumentAsync(
            SubtitleDocument document,
            TranslationOptions options,
            Action<int, int> onProgress,
            CancellationToken cancellationToken,
            Action<string> log = null,
            Action<TokenUsage> onUsage = null,
            Action<IReadOnlyList<SubtitleCue>> onBatchCompleted = null)
        {
            if (document == null || document.Cues == null || document.Cues.Count == 0)
                return;

            var total = document.Cues.Count;
            var completed = 0;
            var usage = new TokenUsage();
            onProgress?.Invoke(0, total);

            var batches = new List<List<SubtitleCue>>();
            var batch = new List<SubtitleCue>();
            var batchChars = 0;

            foreach (var cue in document.Cues)
            {
                if (cue.IsCompleted)
                {
                    completed++;
                    continue;
                }
                // 纯符号/纯数字条目无需翻译
                if (!IsTranslatable(cue.Text))
                {
                    completed++;
                    continue;
                }

                var textLen = cue.Text.Length;
                if (batch.Count > 0 &&
                    (batch.Count >= options.BatchSize || batchChars + textLen > options.MaxCharsPerRequest))
                {
                    batches.Add(batch);
                    batch = new List<SubtitleCue>();
                    batchChars = 0;
                }

                batch.Add(cue);
                batchChars += textLen;
            }

            if (batch.Count > 0)
                batches.Add(batch);

            onProgress?.Invoke(completed, total);
            if (batches.Count == 0)
                return;

            var concurrency = options.Concurrency < 1 ? 3 : Math.Min(10, options.Concurrency);
            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            using (var semaphore = new SemaphoreSlim(concurrency, concurrency))
            {
                var tasks = new List<Task>(batches.Count);
                foreach (var currentBatch in batches)
                {
                    var workBatch = currentBatch;
                    tasks.Add(Task.Run(async () =>
                    {
                        await semaphore.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                        var batchCompleted = false;
                        try
                        {
                            await TranslateBatchWithRetryAsync(workBatch, options, linkedCts.Token, log, usage, onUsage).ConfigureAwait(false);
                            onBatchCompleted?.Invoke(workBatch);
                            batchCompleted = true;
                        }
                        catch
                        {
                            try { linkedCts.Cancel(); } catch { }
                            throw;
                        }
                        finally
                        {
                            semaphore.Release();
                            if (batchCompleted)
                            {
                                var done = Interlocked.Add(ref completed, workBatch.Count);
                                onProgress?.Invoke(done, total);
                            }
                        }
                    }, linkedCts.Token));
                }

                try
                {
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                catch
                {
                    if (cancellationToken.IsCancellationRequested)
                        throw new OperationCanceledException(cancellationToken);
                    var exception = tasks
                        .Where(t => t.IsFaulted && t.Exception != null)
                        .SelectMany(t => t.Exception.Flatten().InnerExceptions)
                        .FirstOrDefault(e => !(e is OperationCanceledException));
                    if (exception != null)
                        throw exception;
                    throw;
                }
            }
        }

        public static bool IsTranslatable(string text)
        {
            return !string.IsNullOrWhiteSpace(text) && LetterRegex.IsMatch(text);
        }

        private async Task TranslateBatchWithRetryAsync(List<SubtitleCue> batch, TranslationOptions options, CancellationToken ct, Action<string> log, TokenUsage usage, Action<TokenUsage> onUsage)
        {
            var remaining = batch.ToList();
            for (var round = 0; round < 3 && remaining.Count > 0; round++)
            {
                log?.Invoke("发送翻译请求：" + remaining.Count + " 条字幕，共 " + remaining.Sum(c => (c.Text ?? string.Empty).Length) + " 字符");
                Dictionary<int, string> result;
                try
                {
                    result = await RequestBatchTranslationAsync(remaining, options, ct, log, usage, onUsage).ConfigureAwait(false);
                }
                catch (TranslationException ex) when (ex is ContextOverflowException || ex is ResponseParseException)
                {
                    var isOverflow = ex is ContextOverflowException;
                    var reason = isOverflow ? "超出模型上下文限制" : "返回内容无法解析";
                    if (remaining.Count <= 1)
                    {
                        if (round < 2)
                        {
                            log?.Invoke("单条字幕" + reason + "，重试 (" + (round + 1) + "/3)：" + ex.Message);
                            continue;
                        }
                        log?.Invoke("单条字幕" + reason + "，保留原文：" + ex.Message);
                        return;
                    }

                    var mid = remaining.Count / 2;
                    log?.Invoke("请求" + reason + "，拆分为两批重试：" + remaining.Count + " 条 -> " + mid + " + " + (remaining.Count - mid));
                    await TranslateBatchWithRetryAsync(remaining.Take(mid).ToList(), options, ct, log, usage, onUsage).ConfigureAwait(false);
                    await TranslateBatchWithRetryAsync(remaining.Skip(mid).ToList(), options, ct, log, usage, onUsage).ConfigureAwait(false);
                    return;
                }
                var missing = new List<SubtitleCue>();
                foreach (var cue in remaining)
                {
                    string translated;
                    if (result.TryGetValue(cue.Id, out translated) && !string.IsNullOrWhiteSpace(translated))
                        cue.Text = translated.Trim();
                    else
                        missing.Add(cue);
                }

                if (missing.Count == 0)
                    return;

                if (round == 2)
                {
                    log?.Invoke("仍有 " + missing.Count + " 条字幕未获得译文，保留原文");
                    return;
                }

                // 只重试缺失的条目；若已失败两轮仍缺失，保留原文，避免整份字幕失败
                log?.Invoke("模型返回缺少 " + missing.Count + " 条字幕，正在重试");
                remaining = missing;
            }
        }

        private async Task<Dictionary<int, string>> RequestBatchTranslationAsync(
            List<SubtitleCue> cues,
            TranslationOptions options,
            CancellationToken ct,
            Action<string> log,
            TokenUsage usage,
            Action<TokenUsage> onUsage)
        {
            var targetName = GetLanguagePromptName(options.TargetLanguage);
            var systemPrompt =
                "You are a professional subtitle translator. Translate every subtitle line into " + targetName +
                " (" + options.TargetLanguage + "). Auto-detect the source language. " +
                "Keep meaning faithful, use a natural conversational tone suitable for spoken dialogue, and keep each line concise for on-screen reading. " +
                "Do not add a trailing period at the end of a translated line. " +
                "Translate each entry as a subtitle fragment: do not merge, split, reorder, omit, or complete incomplete sentences. " +
                "If a line is already in the target language, keep it unchanged. " +
                "Keep existing line breaks (use \\n inside JSON strings) and translate names and terms consistently. " +
                "The input is a JSON array of objects: {\"id\": number, \"text\": string}. " +
                "Return ONLY a valid JSON array of objects with the same \"id\" and the translated \"text\". " +
                "Escape quotes and backslashes properly so the JSON is valid. " +
                "Do not wrap the JSON in markdown code fences, do not add explanations, notes, or quotation marks.";

            if (!string.IsNullOrWhiteSpace(options.ExtraPrompt))
                systemPrompt += " Additional translation requirements (follow strictly): " + options.ExtraPrompt.Trim();

            var inputArray = new JsonArray();
            foreach (var cue in cues)
            {
                inputArray.Add(new JsonObject
                {
                    ["id"] = cue.Id,
                    ["text"] = cue.Text
                });
            }

            var messages = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = inputArray.ToJsonString(JsonOptions) }
            };

            var response = await SendChatAsync(options, messages, 0.2, 0, ct).ConfigureAwait(false);
            if (response.Usage != null)
            {
                lock (usage)
                {
                    usage.PromptTokens += response.Usage.PromptTokens;
                    usage.CompletionTokens += response.Usage.CompletionTokens;
                    usage.TotalTokens += response.Usage.TotalTokens;
                    onUsage?.Invoke(new TokenUsage
                    {
                        PromptTokens = usage.PromptTokens,
                        CompletionTokens = usage.CompletionTokens,
                        TotalTokens = usage.TotalTokens
                    });
                }
            }

            var content = response.Content;
            var parsed = ParseTranslationResponse(content);
            if (parsed.Count == 0)
            {
                log?.Invoke("模型返回内容无法解析" +
                    (string.IsNullOrEmpty(response.FinishReason) || string.Equals(response.FinishReason, "stop", StringComparison.OrdinalIgnoreCase) ? "" : "（finish_reason=" + response.FinishReason + "）") +
                    "，预览：" + Truncate(content, 300));
                throw new ResponseParseException("AI 返回的内容无法解析为字幕翻译结果。");
            }

            // 兼容模型返回纯字符串数组的情况：按顺序映射回本批次的 id
            if (parsed.Count == cues.Count &&
                cues.All(c => !parsed.ContainsKey(c.Id)) &&
                parsed.Keys.All(k => k >= 1 && k <= cues.Count))
            {
                var remapped = new Dictionary<int, string>();
                for (var i = 0; i < cues.Count; i++)
                    remapped[cues[i].Id] = parsed[i + 1];
                parsed = remapped;
            }

            log?.Invoke("模型已返回 " + parsed.Count + " 条译文（输入 " + (response.Usage != null ? response.Usage.PromptTokens : 0) +
                " / 输出 " + (response.Usage != null ? response.Usage.CompletionTokens : 0) + " tokens" +
                (string.IsNullOrEmpty(response.FinishReason) || string.Equals(response.FinishReason, "stop", StringComparison.OrdinalIgnoreCase) ? "" : "，finish_reason=" + response.FinishReason) + "）");
            return parsed;
        }

        private async Task<ChatCompletionResult> SendChatAsync(
            TranslationOptions options,
            JsonArray messages,
            double temperature,
            int maxTokens,
            CancellationToken ct)
        {
            var url = BuildChatCompletionsUrl(options.Endpoint);
            var payload = new JsonObject
            {
                ["model"] = options.Model,
                ["messages"] = messages.DeepClone(),
                ["temperature"] = temperature,
                ["stream"] = false
            };
            if (maxTokens > 0)
                payload["max_tokens"] = maxTokens;

            var body = payload.ToJsonString(JsonOptions);
            Exception lastError = null;

            for (var attempt = 0; attempt < 3; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Post, url))
                    {
                        if (!string.IsNullOrWhiteSpace(options.ApiKey))
                            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey.Trim());
                        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                        request.Content = new StringContent(body, Encoding.UTF8, "application/json");

                        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                        {
                            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, options.TimeoutSeconds)));
                            using (var response = await _httpClient.SendAsync(request, timeoutCts.Token).ConfigureAwait(false))
                            {
                                var responseText = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (response.IsSuccessStatusCode)
                                    return ParseChatResponse(responseText);

                                var status = (int)response.StatusCode;
                                var retryable = status == 429 || status >= 500;
                                var message = "AI 服务返回 HTTP " + status + ": " + Truncate(responseText, 400);
                                if (status == 413 || (status == 400 && IsContextOverflowBody(responseText)))
                                    throw new ContextOverflowException(message);
                                if (!retryable)
                                    throw new TranslationException(message);
                                lastError = new TranslationException(message, true)
                                {
                                    RetryAfter = status == 429 ? GetRetryAfter(response) : null
                                };
                            }
                        }
                    }
                }
                catch (TranslationException)
                {
                    throw;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = new TranslationException("请求 AI 服务失败: " + ex.Message, true, ex);
                }

                if (attempt < 2)
                {
                    var delay = (lastError as TranslationException)?.RetryAfter ?? TimeSpan.FromSeconds(2 * (attempt + 1));
                    if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
                    if (delay > TimeSpan.FromSeconds(60)) delay = TimeSpan.FromSeconds(60);
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
            }

            throw lastError ?? new TranslationException("请求 AI 服务失败。");
        }

        private class ChatCompletionResult
        {
            public string Content { get; set; }
            public string FinishReason { get; set; }
            public TokenUsage Usage { get; set; }
        }

        public static string ExtractMessageContent(string responseText)
        {
            return ParseChatResponse(responseText).Content;
        }

        private static ChatCompletionResult ParseChatResponse(string responseText)
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(responseText);
            }
            catch (Exception ex)
            {
                throw new TranslationException("AI 服务返回的不是合法 JSON: " + Truncate(responseText, 200), false, ex);
            }

            using (doc)
            {
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    throw new TranslationException("AI 服务响应格式不正确。");

                JsonElement errorElement;
                if (root.TryGetProperty("error", out errorElement) && errorElement.ValueKind != JsonValueKind.Null && errorElement.ValueKind != JsonValueKind.Undefined)
                {
                    string msg = null;
                    if (errorElement.ValueKind == JsonValueKind.Object)
                    {
                        JsonElement messageElement;
                        if (errorElement.TryGetProperty("message", out messageElement) && messageElement.ValueKind == JsonValueKind.String)
                            msg = messageElement.GetString();
                    }
                    if (string.IsNullOrEmpty(msg))
                        msg = errorElement.GetRawText();
                    throw new TranslationException("AI 服务返回错误: " + Truncate(msg, 400));
                }

                JsonElement choices;
                if (!root.TryGetProperty("choices", out choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
                    throw new TranslationException("AI 服务响应中缺少 choices[0].message.content。");

                JsonElement first = choices[0];
                JsonElement message, content;
                if (first.ValueKind != JsonValueKind.Object ||
                    !first.TryGetProperty("message", out message) ||
                    message.ValueKind != JsonValueKind.Object ||
                    !message.TryGetProperty("content", out content))
                    throw new TranslationException("AI 服务响应中缺少 choices[0].message.content。");

                string contentText;
                if (content.ValueKind == JsonValueKind.String)
                {
                    contentText = content.GetString();
                }
                else if (content.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var part in content.EnumerateArray())
                    {
                        if (part.ValueKind == JsonValueKind.Object)
                        {
                            JsonElement text;
                            if (part.TryGetProperty("text", out text) && text.ValueKind == JsonValueKind.String)
                                sb.Append(text.GetString());
                            else
                                sb.Append(part.GetRawText());
                        }
                        else if (part.ValueKind == JsonValueKind.String)
                        {
                            sb.Append(part.GetString());
                        }
                    }
                    contentText = sb.ToString();
                }
                else
                {
                    contentText = content.GetRawText();
                }

                var usage = new TokenUsage();
                JsonElement usageElement;
                if (root.TryGetProperty("usage", out usageElement) && usageElement.ValueKind == JsonValueKind.Object)
                {
                    usage.PromptTokens = GetUsageInt(usageElement, "prompt_tokens", "input_tokens");
                    usage.CompletionTokens = GetUsageInt(usageElement, "completion_tokens", "output_tokens");
                    usage.TotalTokens = GetUsageInt(usageElement, "total_tokens");
                    if (usage.TotalTokens == 0)
                        usage.TotalTokens = usage.PromptTokens + usage.CompletionTokens;
                }

                string finishReason = null;
                if (TryGetPropertyIgnoreCase(first, "finish_reason", out JsonElement finishEl) && finishEl.ValueKind == JsonValueKind.String)
                    finishReason = finishEl.GetString();

                return new ChatCompletionResult { Content = contentText, FinishReason = finishReason, Usage = usage };
            }
        }

        private static int GetUsageInt(JsonElement usage, params string[] names)
        {
            foreach (var name in names)
            {
                JsonElement value;
                if (TryGetPropertyIgnoreCase(usage, name, out value))
                {
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
                        return number;
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var longNumber))
                        return (int)Math.Min(int.MaxValue, longNumber);
                }
            }
            return 0;
        }

        public static Dictionary<int, string> ParseTranslationResponse(string content)
        {
            var result = new Dictionary<int, string>();
            if (string.IsNullOrWhiteSpace(content))
                return result;

            var cleaned = content.Trim();
            var fence = FencedBlockRegex.Match(cleaned);
            if (fence.Success)
                cleaned = fence.Groups[1].Value.Trim();

            var start = cleaned.IndexOf('[');
            var end = cleaned.LastIndexOf(']');
            if (start >= 0 && end > start)
            {
                var json = cleaned.Substring(start, end - start + 1);
                try
                {
                    using (var doc = JsonDocument.Parse(json))
                    {
                        if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        {
                            var position = 0;
                            foreach (var token in doc.RootElement.EnumerateArray())
                            {
                                position++;
                                if (token.ValueKind == JsonValueKind.Object)
                                {
                                    JsonElement idElement, textElement;
                                    int id;
                                    if (!TryGetPropertyIgnoreCase(token, "id", out idElement) &&
                                        !TryGetPropertyIgnoreCase(token, "index", out idElement))
                                        continue;
                                    if (!TryGetPropertyIgnoreCase(token, "text", out textElement) &&
                                        !TryGetPropertyIgnoreCase(token, "translation", out textElement) &&
                                        !TryGetPropertyIgnoreCase(token, "translated", out textElement))
                                        continue;
                                    if (!TryParseInt(idElement, out id))
                                        continue;
                                    var text = textElement.ValueKind == JsonValueKind.String
                                        ? textElement.GetString()
                                        : textElement.GetRawText();
                                    if (!string.IsNullOrWhiteSpace(text))
                                        result[id] = text;
                                }
                                else if (token.ValueKind == JsonValueKind.String)
                                {
                                    result[position] = token.GetString();
                                }
                            }
                            if (result.Count > 0)
                                return result;
                        }
                    }
                }
                catch (JsonException)
                {
                    // 尝试下面的容错解析
                }
            }

            // 容错：从截断或格式略有问题的 JSON 中提取完整的 {"id":...,"text":"..."} 条目
            var salvaged = SalvageTranslationObjects(cleaned);
            if (salvaged.Count > 0)
                return salvaged;

            // 兜底：解析 "id|||text" 或 "id<TAB>text" 格式
            foreach (Match m in PipeLineRegex.Matches(content))
            {
                int id;
                if (int.TryParse(m.Groups[1].Value, out id))
                {
                    var text = m.Groups[2].Value.Trim();
                    if (text.Length > 0)
                        result[id] = text;
                }
            }

            return result;
        }

        private static readonly Regex SalvageObjectRegex = new Regex(
            "\\{\\s*\"id\"\\s*:\\s*\"?(\\d+)\"?\\s*,\\s*\"(?:text|translation|translated)\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static Dictionary<int, string> SalvageTranslationObjects(string content)
        {
            var result = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(content))
                return result;
            try
            {
                foreach (Match match in SalvageObjectRegex.Matches(content))
                {
                    int id;
                    if (!int.TryParse(match.Groups[1].Value, out id))
                        continue;
                    var text = UnescapeJsonString(match.Groups[2].Value);
                    if (!string.IsNullOrWhiteSpace(text))
                        result[id] = text;
                }
            }
            catch
            {
                // 忽略单个条目的解析异常
            }
            return result;
        }

        private static string UnescapeJsonString(string value)
        {
            if (string.IsNullOrEmpty(value))
                return value ?? string.Empty;
            var sb = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c != '\\' || i + 1 >= value.Length)
                {
                    sb.Append(c);
                    continue;
                }
                var next = value[++i];
                switch (next)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 < value.Length)
                        {
                            var hex = value.Substring(i + 1, 4);
                            int code;
                            if (int.TryParse(hex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            else
                            {
                                sb.Append("\\u");
                            }
                        }
                        else
                        {
                            sb.Append("\\u");
                        }
                        break;
                    default:
                        sb.Append(next);
                        break;
                }
            }
            return sb.ToString();
        }

        private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                if (obj.TryGetProperty(name, out value))
                    return true;
                foreach (var prop in obj.EnumerateObject())
                {
                    if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = prop.Value;
                        return true;
                    }
                }
            }
            value = default(JsonElement);
            return false;
        }

        private static bool TryParseInt(JsonElement element, out int value)
        {
            if (element.ValueKind == JsonValueKind.Number)
                return element.TryGetInt32(out value);
            if (element.ValueKind == JsonValueKind.String)
                return int.TryParse(element.GetString(), out value);
            value = 0;
            return false;
        }

        private static bool IsContextOverflowBody(string body)
        {
            if (string.IsNullOrEmpty(body))
                return false;
            var lower = body.ToLowerInvariant();
            return lower.Contains("context") || lower.Contains("token") || lower.Contains("too long") ||
                lower.Contains("too large") || lower.Contains("maximum") || lower.Contains("exceed") ||
                lower.Contains("length") || lower.Contains("limit") || lower.Contains("413");
        }

        private static TimeSpan? GetRetryAfter(HttpResponseMessage response)
        {
            try
            {
                var retryAfter = response.Headers.RetryAfter;
                if (retryAfter != null)
                {
                    if (retryAfter.Delta.HasValue)
                        return retryAfter.Delta.Value;
                    if (retryAfter.Date.HasValue)
                    {
                        var delta = retryAfter.Date.Value - DateTimeOffset.UtcNow;
                        if (delta > TimeSpan.Zero)
                            return delta;
                    }
                }

                IEnumerable<string> values;
                if (response.Headers.TryGetValues("retry-after-ms", out values))
                {
                    var raw = values.FirstOrDefault();
                    double ms;
                    if (double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ms) && ms >= 0)
                        return TimeSpan.FromMilliseconds(ms);
                }
            }
            catch
            {
                // 忽略 Retry-After 解析错误，退回默认退避
            }
            return null;
        }

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
                return value ?? string.Empty;
            return value.Substring(0, maxLength) + "...";
        }
    }
}
