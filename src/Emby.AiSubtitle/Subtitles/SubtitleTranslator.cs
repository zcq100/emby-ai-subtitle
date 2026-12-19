using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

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
            var messages = new JArray
            {
                new JObject { ["role"] = "user", ["content"] = "Connectivity test. Reply with OK." }
            };
            var content = await SendChatAsync(options, messages, 0, 16, cancellationToken).ConfigureAwait(false);
            return content;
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
            JToken root;
            try
            {
                root = JToken.Parse((responseText ?? string.Empty).Trim());
            }
            catch (Exception ex)
            {
                throw new TranslationException("模型列表响应不是合法 JSON: " + Truncate(responseText, 200), false, ex);
            }

            var array = root as JArray;
            if (array == null && root is JObject obj)
            {
                var data = obj["data"] ?? obj["models"] ?? obj["result"];
                array = data as JArray;
            }

            var models = new List<string>();
            if (array != null)
            {
                foreach (var token in array)
                {
                    string id = null;
                    if (token.Type == JTokenType.String)
                    {
                        id = token.ToString();
                    }
                    else if (token is JObject item)
                    {
                        var idToken = item["id"] ?? item["name"] ?? item["model"];
                        if (idToken != null && idToken.Type == JTokenType.String)
                            id = idToken.ToString();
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

        public async Task TranslateDocumentAsync(
            SubtitleDocument document,
            TranslationOptions options,
            Action<int, int> onProgress,
            CancellationToken cancellationToken)
        {
            if (document == null || document.Cues == null || document.Cues.Count == 0)
                return;

            var total = document.Cues.Count;
            var completed = 0;
            onProgress?.Invoke(0, total);

            var batch = new List<SubtitleCue>();
            var batchChars = 0;

            foreach (var cue in document.Cues)
            {
                // 纯符号/纯数字条目无需翻译
                if (!IsTranslatable(cue.Text))
                {
                    completed++;
                    onProgress?.Invoke(completed, total);
                    continue;
                }

                var textLen = cue.Text.Length;
                if (batch.Count > 0 &&
                    (batch.Count >= options.BatchSize || batchChars + textLen > options.MaxCharsPerRequest))
                {
                    await TranslateBatchWithRetryAsync(batch, options, cancellationToken).ConfigureAwait(false);
                    completed += batch.Count;
                    onProgress?.Invoke(completed, total);
                    batch = new List<SubtitleCue>();
                    batchChars = 0;
                }

                batch.Add(cue);
                batchChars += textLen;
            }

            if (batch.Count > 0)
            {
                await TranslateBatchWithRetryAsync(batch, options, cancellationToken).ConfigureAwait(false);
                completed += batch.Count;
                onProgress?.Invoke(completed, total);
            }
        }

        public static bool IsTranslatable(string text)
        {
            return !string.IsNullOrWhiteSpace(text) && LetterRegex.IsMatch(text);
        }

        private async Task TranslateBatchWithRetryAsync(List<SubtitleCue> batch, TranslationOptions options, CancellationToken ct)
        {
            var remaining = batch.ToList();
            for (var round = 0; round < 3 && remaining.Count > 0; round++)
            {
                var result = await RequestBatchTranslationAsync(remaining, options, ct).ConfigureAwait(false);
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

                // 只重试缺失的条目；若已失败两轮仍缺失，保留原文，避免整份字幕失败
                if (round == 2)
                    return;
                remaining = missing;
            }
        }

        private async Task<Dictionary<int, string>> RequestBatchTranslationAsync(
            List<SubtitleCue> cues,
            TranslationOptions options,
            CancellationToken ct)
        {
            var targetName = GetLanguagePromptName(options.TargetLanguage);
            var systemPrompt =
                "You are a professional subtitle translator. Translate every subtitle line into " + targetName +
                " (" + options.TargetLanguage + "). " +
                "Keep meaning faithful, natural, and concise for on-screen reading. " +
                "The input is a JSON array of objects: {\"id\": number, \"text\": string}. " +
                "Return ONLY a valid JSON array of objects with the same \"id\" and the translated \"text\". " +
                "Do not wrap the JSON in markdown code fences, do not add explanations, do not merge, split, or omit entries. " +
                "Use \\n inside text for line breaks.";

            if (!string.IsNullOrWhiteSpace(options.ExtraPrompt))
                systemPrompt += " Additional requirements: " + options.ExtraPrompt.Trim();

            var inputArray = new JArray();
            foreach (var cue in cues)
            {
                inputArray.Add(new JObject
                {
                    ["id"] = cue.Id,
                    ["text"] = cue.Text
                });
            }

            var messages = new JArray
            {
                new JObject { ["role"] = "system", ["content"] = systemPrompt },
                new JObject { ["role"] = "user", ["content"] = inputArray.ToString(Formatting.None) }
            };

            var content = await SendChatAsync(options, messages, 0.2, 0, ct).ConfigureAwait(false);
            var parsed = ParseTranslationResponse(content);
            if (parsed.Count == 0)
                throw new TranslationException("AI 返回的内容无法解析为字幕翻译结果。");

            return parsed;
        }

        private async Task<string> SendChatAsync(
            TranslationOptions options,
            JArray messages,
            double temperature,
            int maxTokens,
            CancellationToken ct)
        {
            var url = BuildChatCompletionsUrl(options.Endpoint);
            var payload = new JObject
            {
                ["model"] = options.Model,
                ["messages"] = messages,
                ["temperature"] = temperature,
                ["stream"] = false
            };
            if (maxTokens > 0)
                payload["max_tokens"] = maxTokens;

            var body = payload.ToString(Formatting.None);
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
                                    return ExtractMessageContent(responseText);

                                var status = (int)response.StatusCode;
                                var retryable = status == 429 || status >= 500;
                                var message = "AI 服务返回 HTTP " + status + ": " + Truncate(responseText, 400);
                                if (!retryable)
                                    throw new TranslationException(message);
                                lastError = new TranslationException(message, true);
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
                    await Task.Delay(TimeSpan.FromSeconds(2 * (attempt + 1)), ct).ConfigureAwait(false);
            }

            throw lastError ?? new TranslationException("请求 AI 服务失败。");
        }

        public static string ExtractMessageContent(string responseText)
        {
            JObject root;
            try
            {
                root = JObject.Parse(responseText);
            }
            catch (Exception ex)
            {
                throw new TranslationException("AI 服务返回的不是合法 JSON: " + Truncate(responseText, 200), false, ex);
            }

            var error = root["error"];
            if (error != null)
            {
                var msg = error["message"]?.ToString() ?? error.ToString();
                throw new TranslationException("AI 服务返回错误: " + Truncate(msg, 400));
            }

            var content = root.SelectToken("choices[0].message.content");
            if (content == null)
                throw new TranslationException("AI 服务响应中缺少 choices[0].message.content。");

            if (content.Type == JTokenType.String)
                return content.ToString();

            // 兼容部分服务把 content 返回为分段数组
            if (content is JArray arr)
                return string.Concat(arr.Select(x => x["text"]?.ToString() ?? x.ToString()));

            return content.ToString();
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
                    var array = JArray.Parse(json);
                    var position = 0;
                    foreach (var token in array)
                    {
                        position++;
                        if (token is JObject obj)
                        {
                            var idToken = obj["id"] ?? obj["Id"] ?? obj["index"];
                            var textToken = obj["text"] ?? obj["Text"] ?? obj["translation"] ?? obj["translated"];
                            if (idToken == null || textToken == null) continue;
                            int id;
                            if (!int.TryParse(idToken.ToString(), out id)) continue;
                            var text = textToken.Type == JTokenType.String ? textToken.ToString() : textToken.ToString(Formatting.None);
                            if (!string.IsNullOrWhiteSpace(text))
                                result[id] = text;
                        }
                        else if (token.Type == JTokenType.String)
                        {
                            result[position] = token.ToString();
                        }
                    }
                    if (result.Count > 0)
                        return result;
                }
                catch (JsonException)
                {
                    // 尝试下面的行格式解析
                }
            }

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

        private static string Truncate(string value, int maxLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
                return value ?? string.Empty;
            return value.Substring(0, maxLength) + "...";
        }
    }
}
