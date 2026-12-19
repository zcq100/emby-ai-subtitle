using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.IO;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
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

        public static async Task<UpdateInstallResponse> InstallLatestAsync(string currentVersion, string pluginAssemblyPath, ILogger logger, CancellationToken cancellationToken)
        {
            var result = new UpdateInstallResponse { Success = false, CurrentVersion = currentVersion };

            try
            {
                // 获取最新 Release 及其附件信息
                string tagName = null, zipUrl = null, digest = null;
                using (var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl))
                {
                    request.Headers.UserAgent.ParseAdd("Emby.AiSubtitle/" + currentVersion);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                    using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));
                        using (var httpResponse = await Client.SendAsync(request, timeoutCts.Token).ConfigureAwait(false))
                        {
                            var text = await httpResponse.Content.ReadAsStringAsync().ConfigureAwait(false);
                            if (!httpResponse.IsSuccessStatusCode)
                            {
                                result.Error = "获取最新版本失败 HTTP " + (int)httpResponse.StatusCode;
                                return result;
                            }
                            using (var doc = JsonDocument.Parse(text))
                            {
                                var root = doc.RootElement;
                                JsonElement el;
                                if (root.TryGetProperty("tag_name", out el) && el.ValueKind == JsonValueKind.String)
                                    tagName = el.GetString();
                                if (root.TryGetProperty("assets", out el) && el.ValueKind == JsonValueKind.Array)
                                {
                                    string fallbackUrl = null, fallbackDigest = null;
                                    foreach (var asset in el.EnumerateArray())
                                    {
                                        if (asset.ValueKind != JsonValueKind.Object) continue;
                                        JsonElement nameEl, urlEl, digestEl;
                                        if (!asset.TryGetProperty("name", out nameEl) || nameEl.ValueKind != JsonValueKind.String) continue;
                                        if (!asset.TryGetProperty("browser_download_url", out urlEl) || urlEl.ValueKind != JsonValueKind.String) continue;
                                        var name = nameEl.GetString() ?? string.Empty;
                                        var url = urlEl.GetString();
                                        var assetDigest = asset.TryGetProperty("digest", out digestEl) && digestEl.ValueKind == JsonValueKind.String ? digestEl.GetString() : null;
                                        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                                        if (name.IndexOf("Emby.AiSubtitle", StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            zipUrl = url;
                                            digest = assetDigest;
                                            break;
                                        }
                                        if (fallbackUrl == null)
                                        {
                                            fallbackUrl = url;
                                            fallbackDigest = assetDigest;
                                        }
                                    }
                                    if (zipUrl == null)
                                    {
                                        zipUrl = fallbackUrl;
                                        digest = fallbackDigest;
                                    }
                                }
                            }
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(zipUrl))
                {
                    result.Error = "最新 Release 中没有可用的插件压缩包";
                    return result;
                }

                var latestVersion = NormalizeVersion(tagName);
                result.LatestVersion = string.IsNullOrEmpty(latestVersion) ? tagName : latestVersion;
                if (!IsNewerVersion(tagName, currentVersion))
                {
                    result.Success = true;
                    result.Updated = false;
                    result.RestartRequired = false;
                    result.Message = "已是最新版本";
                    return result;
                }

                if (string.IsNullOrWhiteSpace(pluginAssemblyPath))
                {
                    result.Error = "无法定位当前插件文件路径";
                    return result;
                }

                // 下载附件
                byte[] zipBytes;
                using (var request = new HttpRequestMessage(HttpMethod.Get, zipUrl))
                {
                    request.Headers.UserAgent.ParseAdd("Emby.AiSubtitle/" + currentVersion);
                    using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        timeoutCts.CancelAfter(TimeSpan.FromSeconds(90));
                        using (var httpResponse = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token).ConfigureAwait(false))
                        {
                            if (!httpResponse.IsSuccessStatusCode)
                            {
                                result.Error = "下载更新包失败 HTTP " + (int)httpResponse.StatusCode;
                                return result;
                            }
                            zipBytes = await httpResponse.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                        }
                    }
                }

                if (zipBytes == null || zipBytes.Length == 0)
                {
                    result.Error = "下载的更新包为空";
                    return result;
                }

                // 校验 SHA256（如 Release 提供 digest）
                if (!string.IsNullOrWhiteSpace(digest))
                {
                    var expected = digest.Trim();
                    var colon = expected.IndexOf(':');
                    if (colon >= 0)
                        expected = expected.Substring(colon + 1);
                    expected = expected.ToLowerInvariant();
                    string actual;
                    using (var sha = SHA256.Create())
                    {
                        var hash = sha.ComputeHash(zipBytes);
                        actual = BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
                    }
                    if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    {
                        result.Error = "更新包校验失败（SHA256 不匹配）";
                        return result;
                    }
                }

                // 从 zip 中提取 Emby.AiSubtitle.dll
                byte[] dllBytes = null;
                using (var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
                {
                    ZipArchiveEntry dllEntry = null;
                    foreach (var entry in archive.Entries)
                    {
                        var fileName = Path.GetFileName(entry.FullName);
                        if (string.Equals(fileName, "Emby.AiSubtitle.dll", StringComparison.OrdinalIgnoreCase))
                        {
                            dllEntry = entry;
                            break;
                        }
                    }
                    if (dllEntry == null)
                    {
                        result.Error = "更新包中未找到 Emby.AiSubtitle.dll";
                        return result;
                    }
                    using (var entryStream = dllEntry.Open())
                    using (var ms = new MemoryStream())
                    {
                        await entryStream.CopyToAsync(ms).ConfigureAwait(false);
                        dllBytes = ms.ToArray();
                    }
                }

                if (dllBytes == null || dllBytes.Length == 0)
                {
                    result.Error = "更新包中的插件文件为空";
                    return result;
                }

                var pluginPath = Path.GetFullPath(pluginAssemblyPath);
                var directory = Path.GetDirectoryName(pluginPath);
                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    result.Error = "插件目录不存在";
                    return result;
                }

                var tempDll = Path.Combine(directory, "Emby.AiSubtitle.dll.update");
                File.WriteAllBytes(tempDll, dllBytes);

                // SQLite 版本还需要随插件更新托管程序集和原生库，不能只替换主 DLL。
                var dependencyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "Microsoft.Data.Sqlite.dll", "SQLitePCLRaw.core.dll", "SQLitePCLRaw.batteries_v2.dll",
                    "SQLitePCLRaw.provider.e_sqlite3.dll", "libe_sqlite3.so", "e_sqlite3.dll"
                };
                var dependencyUpdates = new List<Tuple<string, string>>();
                using (var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
                {
                    foreach (var entry in archive.Entries)
                    {
                        var name = Path.GetFileName(entry.FullName);
                        if (!dependencyNames.Contains(name) || string.IsNullOrEmpty(name)) continue;
                        var updatePath = Path.Combine(directory, name + ".update");
                        using (var input = entry.Open()) using (var output = File.Create(updatePath))
                            await input.CopyToAsync(output).ConfigureAwait(false);
                        dependencyUpdates.Add(Tuple.Create(updatePath, Path.Combine(directory, name)));
                    }
                }

                try
                {
                    // 验证下载的 DLL 确实是本插件，且版本不低于最新版本
                    var assemblyName = AssemblyName.GetAssemblyName(tempDll);
                    if (!string.Equals(assemblyName.Name, "Emby.AiSubtitle", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("更新包中的程序集名称不正确");
                    if (assemblyName.Version != null)
                    {
                        var latestParsed = Version.Parse(NormalizeVersion(tagName));
                        if (assemblyName.Version < latestParsed)
                            throw new InvalidDataException("更新包中的插件版本与最新版本不一致");
                    }

                    // 替换前备份旧文件；Linux 下删除后再移动可安全替换已加载的 DLL
                    var backupPath = pluginPath + ".bak";
                    var hadOldFile = File.Exists(pluginPath);
                    if (hadOldFile)
                    {
                        try
                        {
                            if (File.Exists(backupPath)) File.Delete(backupPath);
                            File.Copy(pluginPath, backupPath, true);
                        }
                        catch
                        {
                            // 备份失败不影响后续替换
                        }
                    }

                    try
                    {
                        if (hadOldFile)
                            File.Delete(pluginPath);
                        File.Move(tempDll, pluginPath);
                        foreach (var dependency in dependencyUpdates)
                        {
                            if (File.Exists(dependency.Item2)) File.Delete(dependency.Item2);
                            File.Move(dependency.Item1, dependency.Item2);
                        }
                        try { if (File.Exists(backupPath)) File.Delete(backupPath); } catch { }
                    }
                    catch
                    {
                        // 替换失败时尝试恢复原文件
                        try
                        {
                            if (!File.Exists(pluginPath) && File.Exists(backupPath))
                                File.Move(backupPath, pluginPath);
                        }
                        catch { }
                        throw;
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
                {
                    try { if (File.Exists(tempDll)) File.Delete(tempDll); } catch { }
                    result.Error = "替换插件文件失败（可能被占用或没有写权限），请手动下载更新: " + ex.Message;
                    return result;
                }

                result.Success = true;
                result.Updated = true;
                result.RestartRequired = true;
                result.Message = "更新完成，请重启 Emby Server 使新版本生效";
                return result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger?.Warn("AI Subtitle: 自更新失败: " + ex.Message);
                result.Error = "更新失败: " + ex.Message;
                return result;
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
