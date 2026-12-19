using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Logging;

namespace Emby.AiSubtitle.Services
{
    public static class UpdateChecker
    {
        public const string RepoUrl = "https://github.com/zcq100/emby-ai-subtitle";
        public const string ReleasesPageUrl = "https://github.com/zcq100/emby-ai-subtitle/releases";
        public const string LatestReleaseApiUrl = "https://api.github.com/repos/zcq100/emby-ai-subtitle/releases/latest";

        private static readonly HttpClient Client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        public static string GetCurrentVersion()
        {
            var version = typeof(UpdateChecker).Assembly.GetName().Version;
            if (version == null)
                return "0.0.0";
            return version.Revision > 0 ? version.ToString(4) : version.ToString(3);
        }

        public static string NormalizeVersion(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return "0.0.0";
            var text = value.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(1);
            var dash = text.IndexOf('-');
            if (dash >= 0)
                text = text.Substring(0, dash);
            var plus = text.IndexOf('+');
            if (plus >= 0)
                text = text.Substring(0, plus);
            return text;
        }

        public static bool IsNewerVersion(string latest, string current)
        {
            Version latestVersion, currentVersion;
            if (!Version.TryParse(NormalizeVersion(latest), out latestVersion) ||
                !Version.TryParse(NormalizeVersion(current), out currentVersion))
                return false;
            return latestVersion > currentVersion;
        }

        public static async Task<CheckUpdateResponse> CheckAsync(string currentVersion, ILogger logger, CancellationToken cancellationToken)
        {
            var response = new CheckUpdateResponse
            {
                Success = false,
                CurrentVersion = currentVersion,
                ReleaseUrl = ReleasesPageUrl
            };

            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl))
                {
                    request.Headers.UserAgent.ParseAdd("Emby.AiSubtitle/" + currentVersion);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

                    using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                        using (var httpResponse = await Client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false))
                        {
                            var text = await httpResponse.Content.ReadAsStringAsync().ConfigureAwait(false);
                            if (!httpResponse.IsSuccessStatusCode)
                            {
                                response.Error = "检查更新失败 HTTP " + (int)httpResponse.StatusCode;
                                return response;
                            }

                            using (var doc = JsonDocument.Parse(text))
                            {
                                var root = doc.RootElement;
                                string tagName = null, htmlUrl = null, body = null, publishedAt = null;
                                JsonElement element;
                                if (root.TryGetProperty("tag_name", out element) && element.ValueKind == JsonValueKind.String)
                                    tagName = element.GetString();
                                if (root.TryGetProperty("html_url", out element) && element.ValueKind == JsonValueKind.String)
                                    htmlUrl = element.GetString();
                                if (root.TryGetProperty("body", out element) && element.ValueKind == JsonValueKind.String)
                                    body = element.GetString();
                                if (root.TryGetProperty("published_at", out element) && element.ValueKind == JsonValueKind.String)
                                    publishedAt = element.GetString();

                                var latest = NormalizeVersion(tagName);
                                response.LatestVersion = string.IsNullOrEmpty(latest) ? tagName : latest;
                                response.ReleaseUrl = string.IsNullOrWhiteSpace(htmlUrl) ? ReleasesPageUrl : htmlUrl;
                                response.ReleaseNotes = body;
                                response.PublishedAt = publishedAt;
                                response.HasUpdate = !string.IsNullOrEmpty(tagName) && IsNewerVersion(tagName, currentVersion);
                                response.Success = true;
                                return response;
                            }
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger?.Warn("AI Subtitle: 检查更新失败: " + ex.Message);
                response.Error = "检查更新失败: " + ex.Message;
                return response;
            }
        }
    }
}
