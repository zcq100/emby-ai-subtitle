using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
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
        public const string ReleasesApiUrl = "https://api.github.com/repos/zcq100/emby-ai-subtitle/releases?per_page=30";

        private static readonly HttpClient Client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        private class ReleaseEntry
        {
            public string Tag { get; set; }
            public string Version { get; set; }
            public Version ParsedVersion { get; set; }
            public string HtmlUrl { get; set; }
            public string Body { get; set; }
            public string PublishedAt { get; set; }
            public bool Draft { get; set; }
            public bool Prerelease { get; set; }
        }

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

            Version currentParsed;
            if (!Version.TryParse(NormalizeVersion(currentVersion), out currentParsed))
                currentParsed = new Version(0, 0, 0);

            try
            {
                var releases = await FetchReleasesAsync(cancellationToken).ConfigureAwait(false);
                if (releases == null || releases.Count == 0)
                {
                    // 回退到 latest 接口
                    return await CheckLatestAsync(currentVersion, logger, cancellationToken).ConfigureAwait(false);
                }

                var stable = releases
                    .Where(r => !r.Draft && !r.Prerelease && r.ParsedVersion != null)
                    .OrderByDescending(r => r.ParsedVersion)
                    .ToList();
                var latest = stable.FirstOrDefault() ?? releases.FirstOrDefault();
                if (latest == null || string.IsNullOrWhiteSpace(latest.Tag))
                {
                    response.Error = "未获取到 Release 版本信息";
                    return response;
                }

                response.LatestVersion = string.IsNullOrEmpty(latest.Version) ? latest.Tag : latest.Version;
                response.ReleaseUrl = string.IsNullOrWhiteSpace(latest.HtmlUrl) ? ReleasesPageUrl : latest.HtmlUrl;
                response.PublishedAt = latest.PublishedAt;
                response.HasUpdate = latest.ParsedVersion != null
                    ? latest.ParsedVersion > currentParsed
                    : IsNewerVersion(latest.Tag, currentVersion);

                if (response.HasUpdate)
                {
                    var newer = stable
                        .Where(r => r.ParsedVersion != null && r.ParsedVersion > currentParsed && r.ParsedVersion <= latest.ParsedVersion)
                        .OrderByDescending(r => r.ParsedVersion)
                        .ToList();
                    if (newer.Count == 0)
                        newer.Add(latest);

                    var sb = new StringBuilder();
                    foreach (var release in newer)
                    {
                        if (sb.Length > 0)
                            sb.AppendLine().AppendLine();
                        sb.AppendLine("## " + release.Tag);
                        var body = (release.Body ?? string.Empty).Trim();
                        if (body.Length > 0)
                            sb.Append(body);
                        else
                            sb.Append("（无更新说明）");
                    }
                    response.ReleaseNotes = sb.ToString();
                }

                response.Success = true;
                return response;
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

        private static async Task<List<ReleaseEntry>> FetchReleasesAsync(CancellationToken cancellationToken)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApiUrl))
            {
                request.Headers.UserAgent.ParseAdd("Emby.AiSubtitle/" + GetCurrentVersion());
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

                using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
                    using (var httpResponse = await Client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false))
                    {
                        if (!httpResponse.IsSuccessStatusCode)
                            return null;
                        var text = await httpResponse.Content.ReadAsStringAsync().ConfigureAwait(false);
                        using (var doc = JsonDocument.Parse(text))
                        {
                            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                                return null;
                            var list = new List<ReleaseEntry>();
                            foreach (var item in doc.RootElement.EnumerateArray())
                            {
                                if (item.ValueKind != JsonValueKind.Object)
                                    continue;
                                var entry = new ReleaseEntry();
                                JsonElement el;
                                if (item.TryGetProperty("tag_name", out el) && el.ValueKind == JsonValueKind.String)
                                    entry.Tag = el.GetString();
                                if (item.TryGetProperty("html_url", out el) && el.ValueKind == JsonValueKind.String)
                                    entry.HtmlUrl = el.GetString();
                                if (item.TryGetProperty("body", out el) && el.ValueKind == JsonValueKind.String)
                                    entry.Body = el.GetString();
                                if (item.TryGetProperty("published_at", out el) && el.ValueKind == JsonValueKind.String)
                                    entry.PublishedAt = el.GetString();
                                if (item.TryGetProperty("draft", out el) && el.ValueKind == JsonValueKind.True)
                                    entry.Draft = true;
                                if (item.TryGetProperty("prerelease", out el) && el.ValueKind == JsonValueKind.True)
                                    entry.Prerelease = true;
                                entry.Version = NormalizeVersion(entry.Tag);
                                Version parsed;
                                if (Version.TryParse(entry.Version, out parsed))
                                    entry.ParsedVersion = parsed;
                                if (!string.IsNullOrWhiteSpace(entry.Tag))
                                    list.Add(entry);
                            }
                            return list;
                        }
                    }
                }
            }
        }

        private static async Task<CheckUpdateResponse> CheckLatestAsync(string currentVersion, ILogger logger, CancellationToken cancellationToken)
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
