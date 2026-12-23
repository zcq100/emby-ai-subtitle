using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Emby.AiSubtitle.Subtitles;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Emby.AiSubtitle.Tests
{
    public class SubtitleTranslatorTests
    {
        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, int, HttpResponseMessage> _responder;
            private int _count;

            public FakeHandler(Func<HttpRequestMessage, string, int, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            public List<string> RequestBodies { get; } = new List<string>();
            public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : null;
                RequestBodies.Add(body);
                Requests.Add(request);
                var index = _count++;
                return _responder(request, body, index);
            }
        }

        private sealed class AsyncHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, Task<HttpResponseMessage>> _responder;

            public AsyncHandler(Func<HttpRequestMessage, string, Task<HttpResponseMessage>> responder)
            {
                _responder = responder;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : null;
                return await _responder(request, body).ConfigureAwait(false);
            }
        }

        private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }

        private static string ChatResponse(string content)
        {
            var root = new JsonObject
            {
                ["choices"] = new JsonArray
                {
                    new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content } }
                }
            };
            return root.ToJsonString();
        }

        [Fact]
        public void BuildChatCompletionsUrl_HandlesBaseAndFullUrl()
        {
            Assert.Equal("https://api.openai.com/v1/chat/completions", SubtitleTranslator.BuildChatCompletionsUrl("https://api.openai.com/v1"));
            Assert.Equal("https://api.openai.com/v1/chat/completions", SubtitleTranslator.BuildChatCompletionsUrl("https://api.openai.com/v1/"));
            Assert.Equal("http://local:11434/v1/chat/completions", SubtitleTranslator.BuildChatCompletionsUrl("http://local:11434/v1/chat/completions"));
            Assert.Equal("https://example.com/v1/chat/completions", SubtitleTranslator.BuildChatCompletionsUrl("example.com/v1"));
        }

        [Fact]
        public void ParseTranslationResponse_SalvagesTruncatedJson()
        {
            var content = "[{\"id\":1,\"text\":\"你好\"},{\"id\":2,\"text\":\"世界\"},{\"id\":3,\"text\":\"截断";
            var parsed = SubtitleTranslator.ParseTranslationResponse(content);

            Assert.Equal("你好", parsed[1]);
            Assert.Equal("世界", parsed[2]);
            Assert.False(parsed.ContainsKey(3));
        }

        [Fact]
        public void ParseTranslationResponse_SalvagesRawNewlineInString()
        {
            var content = "[{\"id\":1,\"text\":\"第一行\n第二行\"},{\"id\":2,\"text\":\"ok\"}]";
            var parsed = SubtitleTranslator.ParseTranslationResponse(content);

            Assert.Equal("第一行\n第二行", parsed[1]);
            Assert.Equal("ok", parsed[2]);
        }

        [Fact]
        public async Task TranslateDocument_SplitsBatchOnUnparseableResponse()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                if (input.Count > 1)
                    return JsonResponse(ChatResponse("this is not valid json"));
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" + item["id"].GetValue<int>() });
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument();
            for (var i = 1; i <= 4; i++)
                doc.Cues.Add(new SubtitleCue { Id = i, Timing = "00:00:01,000 --> 00:00:02,000", Text = "line" + i });

            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN",
                BatchSize = 4
            }, null, CancellationToken.None);

            Assert.Equal("T1", doc.Cues[0].Text);
            Assert.Equal("T4", doc.Cues[3].Text);
            Assert.Equal(7, handler.Requests.Count);
        }

        [Fact]
        public async Task TranslateDocument_SingleUnparseableKeepsOriginal()
        {
            var handler = new FakeHandler((req, body, index) => JsonResponse(ChatResponse("garbage response")));
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument
            {
                Cues = { new SubtitleCue { Id = 1, Timing = "00:00:01,000 --> 00:00:02,000", Text = "hello" } }
            };

            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN"
            }, null, CancellationToken.None);

            Assert.Equal("hello", doc.Cues[0].Text);
            Assert.Equal(3, handler.Requests.Count);
        }

        [Fact]
        public void BuildModelsUrl_HandlesBaseAndFullUrl()
        {
            Assert.Equal("https://api.openai.com/v1/models", SubtitleTranslator.BuildModelsUrl("https://api.openai.com/v1"));
            Assert.Equal("https://api.openai.com/v1/models", SubtitleTranslator.BuildModelsUrl("https://api.openai.com/v1/chat/completions"));
            Assert.Equal("http://local:11434/v1/models", SubtitleTranslator.BuildModelsUrl("http://local:11434/v1/"));
        }

        [Fact]
        public void ParseModelsResponse_HandlesOpenAiAndOllamaFormats()
        {
            var openai = "{\"data\":[{\"id\":\"gpt-4o-mini\"},{\"id\":\"gpt-4o\"}],\"object\":\"list\"}";
            var models = SubtitleTranslator.ParseModelsResponse(openai);
            Assert.Equal(new[] { "gpt-4o", "gpt-4o-mini" }, models);

            var ollama = "{\"models\":[{\"name\":\"qwen2.5:7b\"},{\"name\":\"llama3:8b\"}]}";
            var models2 = SubtitleTranslator.ParseModelsResponse(ollama);
            Assert.Equal(new[] { "llama3:8b", "qwen2.5:7b" }, models2);
        }

        [Fact]
        public async Task ListModelsAsync_SendsAuthAndFallsBackToV1ModelsOn404()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                if (index == 0)
                    return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("not found") };
                return JsonResponse("{\"data\":[{\"id\":\"deepseek-chat\"}]}");
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var models = await translator.ListModelsAsync(new TranslationOptions
            {
                Endpoint = "https://api.deepseek.com",
                ApiKey = "sk-x"
            }, CancellationToken.None);

            Assert.Equal(new[] { "deepseek-chat" }, models);
            Assert.Equal("https://api.deepseek.com/models", handler.Requests[0].RequestUri.ToString());
            Assert.Equal("https://api.deepseek.com/v1/models", handler.Requests[1].RequestUri.ToString());
            Assert.Equal("Bearer", handler.Requests[0].Headers.Authorization.Scheme);
        }

        [Fact]
        public void ParseTranslationResponse_HandlesFencesAndFallback()
        {
            var json = "```json\n[{\"id\":1,\"text\":\"你好\"},{\"id\":2,\"text\":\"世界\"}]\n```";
            var parsed = SubtitleTranslator.ParseTranslationResponse(json);
            Assert.Equal("你好", parsed[1]);
            Assert.Equal("世界", parsed[2]);

            var fallback = "1|||第一行\n2|||第二行";
            var parsed2 = SubtitleTranslator.ParseTranslationResponse(fallback);
            Assert.Equal("第一行", parsed2[1]);
            Assert.Equal("第二行", parsed2[2]);
        }

        [Fact]
        public async Task TranslateDocument_SendsAuthAndParsesResponse()
        {
            HttpRequestMessage capturedRequest = null;
            string capturedBody = null;
            var handler = new FakeHandler((req, body, index) =>
            {
                capturedRequest = req;
                capturedBody = body;
                var userMsg = JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>();
                var input = JsonNode.Parse(userMsg).AsArray();
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "译:" + item["text"].GetValue<string>() });
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });

            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument
            {
                Cues =
                {
                    new SubtitleCue { Id = 1, Timing = "00:00:01,000 --> 00:00:02,000", Text = "Hello" },
                    new SubtitleCue { Id = 2, Timing = "00:00:02,000 --> 00:00:03,000", Text = "♪ ♪" },
                    new SubtitleCue { Id = 3, Timing = "00:00:03,000 --> 00:00:04,000", Text = "World" }
                }
            };
            var options = new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                ApiKey = "sk-test",
                Model = "test-model",
                TargetLanguage = "zh-CN",
                BatchSize = 10
            };

            int lastDone = 0, lastTotal = 0;
            await translator.TranslateDocumentAsync(doc, options, (done, total) => { lastDone = done; lastTotal = total; }, CancellationToken.None);

            Assert.Equal("译:Hello", doc.Cues[0].Text);
            Assert.Equal("♪ ♪", doc.Cues[1].Text);
            Assert.Equal("译:World", doc.Cues[2].Text);
            Assert.Equal(3, lastDone);
            Assert.Equal(3, lastTotal);
            Assert.Equal("https://api.example.com/v1/chat/completions", capturedRequest.RequestUri.ToString());
            Assert.Equal("Bearer", capturedRequest.Headers.Authorization.Scheme);
            Assert.Equal("sk-test", capturedRequest.Headers.Authorization.Parameter);
            Assert.Contains("\"model\":\"test-model\"", capturedBody);
            Assert.Contains("Simplified Chinese", capturedBody);
        }

        [Fact]
        public async Task TranslateDocument_AccumulatesTokenUsage()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" + item["text"].GetValue<string>() });
                var root = new JsonObject
                {
                    ["choices"] = new JsonArray
                    {
                        new JsonObject { ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = output.ToJsonString() } }
                    },
                    ["usage"] = new JsonObject
                    {
                        ["prompt_tokens"] = 10,
                        ["completion_tokens"] = 5,
                        ["total_tokens"] = 15
                    }
                };
                return JsonResponse(root.ToJsonString());
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument();
            for (var i = 1; i <= 3; i++)
                doc.Cues.Add(new SubtitleCue { Id = i, Timing = "00:00:01,000 --> 00:00:02,000", Text = "line" + i });

            TokenUsage last = null;
            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN",
                BatchSize = 2
            }, null, CancellationToken.None, null, u => last = u);

            Assert.Equal(2, handler.Requests.Count);
            Assert.NotNull(last);
            Assert.Equal(20, last.PromptTokens);
            Assert.Equal(10, last.CompletionTokens);
            Assert.Equal(30, last.TotalTokens);
        }

        [Fact]
        public async Task TranslateDocument_BatchesBySize()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" + item["text"].GetValue<string>() });
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument();
            for (var i = 1; i <= 5; i++)
                doc.Cues.Add(new SubtitleCue { Id = i, Timing = "00:00:01,000 --> 00:00:02,000", Text = "line" + i });

            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "en",
                BatchSize = 2
            }, null, CancellationToken.None);

            Assert.Equal(3, handler.Requests.Count);
            Assert.Equal("Tline1", doc.Cues[0].Text);
            Assert.Equal("Tline5", doc.Cues[4].Text);
        }

        [Fact]
        public async Task TranslateDocument_RetriesMissingIds()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                var output = new JsonArray();
                foreach (var item in input)
                {
                    if (index == 0 && item["id"].GetValue<int>() == 2) continue; // 第一次故意漏掉 id 2
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" + item["id"].GetValue<int>() });
                }
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument
            {
                Cues =
                {
                    new SubtitleCue { Id = 1, Timing = "00:00:01,000 --> 00:00:02,000", Text = "a" },
                    new SubtitleCue { Id = 2, Timing = "00:00:02,000 --> 00:00:03,000", Text = "b" }
                }
            };

            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN",
                BatchSize = 10
            }, null, CancellationToken.None);

            Assert.Equal(2, handler.Requests.Count);
            Assert.Equal("T1", doc.Cues[0].Text);
            Assert.Equal("T2", doc.Cues[1].Text);
        }

        [Fact]
        public async Task TranslateDocument_SplitsBatchOnContextOverflow()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                if (input.Count > 1)
                    return JsonResponse("{\"error\":{\"message\":\"This model's maximum context length is exceeded\"}}", HttpStatusCode.BadRequest);
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" + item["text"].GetValue<string>() });
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument();
            for (var i = 1; i <= 4; i++)
                doc.Cues.Add(new SubtitleCue { Id = i, Timing = "00:00:01,000 --> 00:00:02,000", Text = "line" + i });

            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN",
                BatchSize = 4
            }, null, CancellationToken.None);

            Assert.Equal("Tline1", doc.Cues[0].Text);
            Assert.Equal("Tline4", doc.Cues[3].Text);
            Assert.Equal(7, handler.Requests.Count);
        }

        [Fact]
        public async Task TranslateDocument_RespectsRetryAfterHeader()
        {
            var handler = new FakeHandler((req, body, index) =>
            {
                if (index == 0)
                {
                    var resp = JsonResponse("{\"error\":{\"message\":\"rate limited\"}}", (HttpStatusCode)429);
                    resp.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                    return resp;
                }
                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" });
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument
            {
                Cues = { new SubtitleCue { Id = 1, Timing = "00:00:01,000 --> 00:00:02,000", Text = "hello" } }
            };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN"
            }, null, CancellationToken.None);
            sw.Stop();

            Assert.Equal("T", doc.Cues[0].Text);
            Assert.Equal(2, handler.Requests.Count);
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1.5));
        }

        [Fact]
        public async Task TranslateDocument_RunsUpToFiveBatchesConcurrentlyByDefault()
        {
            int current = 0, maxConcurrent = 0;
            var handler = new AsyncHandler(async (req, body) =>
            {
                var now = Interlocked.Increment(ref current);
                int prev;
                do
                {
                    prev = maxConcurrent;
                } while (now > prev && Interlocked.CompareExchange(ref maxConcurrent, now, prev) != prev);

                await Task.Delay(120).ConfigureAwait(false);

                var input = JsonNode.Parse(JsonNode.Parse(body)["messages"][1]["content"].GetValue<string>()).AsArray();
                var output = new JsonArray();
                foreach (var item in input)
                    output.Add(new JsonObject { ["id"] = item["id"].GetValue<int>(), ["text"] = "T" + item["id"].GetValue<int>() });
                Interlocked.Decrement(ref current);
                return JsonResponse(ChatResponse(output.ToJsonString()));
            });

            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument();
            for (var i = 1; i <= 6; i++)
                doc.Cues.Add(new SubtitleCue { Id = i, Timing = "00:00:01,000 --> 00:00:02,000", Text = "line" + i });

            var lastDone = 0;
            await translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN",
                BatchSize = 1
            }, (done, total) => { lastDone = done; }, CancellationToken.None);

            Assert.Equal(5, maxConcurrent);
            Assert.Equal(6, lastDone);
            Assert.Equal("T1", doc.Cues[0].Text);
            Assert.Equal("T6", doc.Cues[5].Text);
        }

        [Fact]
        public async Task TranslateDocument_NonRetryableHttpErrorThrows()
        {
            var handler = new FakeHandler((req, body, index) => JsonResponse("{\"error\":{\"message\":\"invalid api key\"}}", HttpStatusCode.Unauthorized));
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument
            {
                Cues = { new SubtitleCue { Id = 1, Timing = "00:00:01,000 --> 00:00:02,000", Text = "hello" } }
            };

            var ex = await Assert.ThrowsAsync<TranslationException>(() => translator.TranslateDocumentAsync(doc, new TranslationOptions
            {
                Endpoint = "https://api.example.com/v1",
                Model = "m",
                TargetLanguage = "zh-CN"
            }, null, CancellationToken.None));

            Assert.Contains("401", ex.Message);
            Assert.Single(handler.Requests);
        }

        [Fact]
        public async Task TranslateDocument_CancellationStopsInFlightRequest()
        {
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (var cts = new CancellationTokenSource())
            {
            var handler = new AsyncHandler(async (req, body) =>
            {
                started.TrySetResult(true);
                while (!cts.IsCancellationRequested) await Task.Delay(10).ConfigureAwait(false);
                throw new OperationCanceledException(cts.Token);
            });
            var translator = new SubtitleTranslator(new HttpClient(handler));
            var doc = new SubtitleDocument { Cues = new List<SubtitleCue> { new SubtitleCue { Id = 1, Text = "hello", Timing = "00:00:00,000 --> 00:00:01,000" } } };
                var task = translator.TranslateDocumentAsync(doc, new TranslationOptions { BatchSize = 1, Concurrency = 1, TimeoutSeconds = 30 }, null, cts.Token);
                await started.Task;
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            }
        }

    }
}
