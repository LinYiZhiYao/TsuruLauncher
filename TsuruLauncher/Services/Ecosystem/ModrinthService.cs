using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TsuruLauncher.Models.Ecosystem;
using TsuruLauncher.Services;
using TsuruLauncher.Utilities;

namespace TsuruLauncher.Services.Ecosystem
{
    public class ModUpdateInfo
    {
        public string FilePath { get; init; } = string.Empty;
        public string CurrentFileName { get; init; } = string.Empty;
        public string CurrentSha1 { get; init; } = string.Empty;
        public string ProjectId { get; init; } = string.Empty;
        public string NewVersionId { get; init; } = string.Empty;
        public string NewVersionNumber { get; init; } = string.Empty;
        public string NewFileName { get; init; } = string.Empty;
        public string DownloadUrl { get; init; } = string.Empty;
        public long FileSize { get; init; }
        public string NewSha1 { get; init; } = string.Empty;
    }

    public class ModrinthService
    {
        public const string OfficialApiBaseUrl = "https://api.modrinth.com/v2/";
        public const string McimMirrorApiBaseUrl = "https://mod.mcimirror.top/modrinth/v2/";

        private static readonly Dictionary<string, (DateTime fetched, object? data)> _cache = new();
        private static readonly object _cacheLock = new();
        private static readonly TimeSpan _cacheDuration = TimeSpan.FromMinutes(3);
        private const int MaxCacheEntries = 200;

        private static readonly Dictionary<string, HttpClient> _clients = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object _clientLock = new();

        /// <summary>最近一次实际成功响应的节点，连续请求优先命中健康节点，避免每次都等超时。</summary>
        private static volatile string? _stickyHealthyBaseUrl;
        private static long _stickySetTicks;

        public static string? LastError { get; private set; }
        public static string ActiveEndpointLabel { get; private set; } = "Modrinth 官方";

        /// <summary>中文子类别标签 → Modrinth 标准 categories facet slug。</summary>
        private static readonly Dictionary<string, string> ChineseTagToCategorySlug = new(StringComparer.OrdinalIgnoreCase)
        {
            ["多人"] = "multiplayer",
            ["科技"] = "technology",
            ["冒险"] = "adventure",
            ["魔法"] = "magic",
            ["轻量"] = "lightweight",
            ["任务"] = "quests",
            ["水槽"] = "kitchen-sink",
            ["挑战"] = "challenging",
            ["优化"] = "optimization",
            ["战斗"] = "combat",
            ["建造"] = "decoration",
            ["世界生成"] = "worldgen",
            ["生物"] = "mobs",
            ["装备"] = "equipment",
            ["食物"] = "food",
            ["运输"] = "transportation",
            ["红石"] = "technology",
            ["装饰"] = "decoration",
            ["实用"] = "utility",
            ["库"] = "library",
            ["光影"] = "vanilla-like",
            ["真实"] = "realistic",
            ["卡通"] = "cartoon"
        };

        /// <summary>中文子类别标签 → 英文检索关键词（CurseForge 无对应 facet 时回退）。</summary>
        private static readonly Dictionary<string, string> ChineseTagToEnglish = new(StringComparer.OrdinalIgnoreCase)
        {
            ["多人"] = "multiplayer",
            ["科技"] = "tech",
            ["冒险"] = "adventure",
            ["魔法"] = "magic",
            ["轻量"] = "lightweight",
            ["任务"] = "quest",
            ["水槽"] = "kitchen sink",
            ["挑战"] = "hardcore",
            ["优化"] = "performance",
            ["战斗"] = "combat",
            ["建造"] = "building",
            ["世界生成"] = "worldgen",
            ["生物"] = "mobs",
            ["装备"] = "armor",
            ["食物"] = "food",
            ["运输"] = "transport",
            ["红石"] = "redstone",
            ["装饰"] = "decoration"
        };

        /// <summary>短版本号芯片（1.21 / 1.20 / 1.12 等）展开为 Modrinth OR-facet 列表，避免精确匹配 0 结果。</summary>
        private static readonly Dictionary<string, string[]> ShortVersionExpansions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1.21"] = new[] { "1.21", "1.21.1", "1.21.2", "1.21.3", "1.21.4", "1.21.5" },
            ["1.20"] = new[] { "1.20", "1.20.1", "1.20.2", "1.20.3", "1.20.4", "1.20.5", "1.20.6" },
            ["1.19"] = new[] { "1.19", "1.19.1", "1.19.2", "1.19.3", "1.19.4" },
            ["1.18"] = new[] { "1.18", "1.18.1", "1.18.2" },
            ["1.17"] = new[] { "1.17", "1.17.1" },
            ["1.16"] = new[] { "1.16", "1.16.1", "1.16.2", "1.16.3", "1.16.4", "1.16.5" },
            ["1.12"] = new[] { "1.12", "1.12.1", "1.12.2" }
        };

        public static string? MapChineseTagToModrinthCategory(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            return ChineseTagToCategorySlug.TryGetValue(tag.Trim(), out var slug) ? slug : null;
        }

        public static string MapChineseTagToEnglishKeyword(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return string.Empty;
            return ChineseTagToEnglish.TryGetValue(tag.Trim(), out var en) ? en : tag.Trim();
        }

        public static void ClearCache()
        {
            lock (_cacheLock) { _cache.Clear(); }
            _stickyHealthyBaseUrl = null;
        }

        private static string NormalizeBaseUrl(string? raw, string fallback)
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            string s = raw.Trim();
            if (!s.EndsWith("/", StringComparison.Ordinal)) s += "/";
            return Uri.TryCreate(s, UriKind.Absolute, out _) ? s : fallback;
        }

        private static List<string> GetCandidateBaseUrls()
        {
            string configured = OfficialApiBaseUrl;
            bool preferMirror = false;
            try
            {
                var settings = ConfigService.Instance?.Settings;
                if (settings != null)
                {
                    configured = NormalizeBaseUrl(settings.ModrinthApiBaseUrl, OfficialApiBaseUrl);
                    preferMirror = settings.PreferModrinthMirror;
                }
            }
            catch { }

            var list = new List<string>(3);

            void AddUnique(string url)
            {
                if (!list.Any(x => string.Equals(x, url, StringComparison.OrdinalIgnoreCase)))
                    list.Add(url);
            }

            // 如果最近 5 分钟内刚切到健康备用节点且与当前偏好不冲突，优先命中
            string? sticky = _stickyHealthyBaseUrl;
            if (!string.IsNullOrEmpty(sticky) && Environment.TickCount64 - Interlocked.Read(ref _stickySetTicks) < 300_000)
            {
                // 用户显式改了 PreferModrinthMirror 时，尊重偏好顺序
                bool stickyIsMirror = sticky.Contains("mcimirror", StringComparison.OrdinalIgnoreCase);
                if (stickyIsMirror == preferMirror || !string.Equals(configured, OfficialApiBaseUrl, StringComparison.OrdinalIgnoreCase))
                    AddUnique(sticky);
            }

            if (preferMirror)
            {
                AddUnique(McimMirrorApiBaseUrl);
                AddUnique(configured);
                AddUnique(OfficialApiBaseUrl);
            }
            else
            {
                AddUnique(configured);
                AddUnique(McimMirrorApiBaseUrl);
                AddUnique(OfficialApiBaseUrl);
            }

            return list;
        }

        private static HttpClient GetClientForBaseUrl(string baseUrl)
        {
            lock (_clientLock)
            {
                if (!_clients.TryGetValue(baseUrl, out var client))
                {
                    client = new HttpClient(new SocketsHttpHandler
                    {
                        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                        MaxConnectionsPerServer = 10,
                        EnableMultipleHttp2Connections = true,
                        ConnectTimeout = TimeSpan.FromSeconds(7),
                        AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate
                    })
                    {
                        BaseAddress = new Uri(baseUrl),
                        Timeout = TimeSpan.FromSeconds(14)
                    };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("TsuruLauncher/1.2 (+https://github.com/LinYiZhiYao/TsuruLauncher)");
                    _clients[baseUrl] = client;
                }
                return client;
            }
        }

        private static string LabelForBaseUrl(string baseUrl)
        {
            if (baseUrl.Contains("mcimirror", StringComparison.OrdinalIgnoreCase)) return "MCIM 国内镜像";
            if (baseUrl.Contains("api.modrinth.com", StringComparison.OrdinalIgnoreCase)) return "Modrinth 官方";
            return "自定义 Modrinth 镜像";
        }

        /// <summary>
        /// 按候选节点顺序发 GET，主节点超时/网络错误/5xx 时自动无感切换到国内 MCIM 镜像（或反向回退官方源）。
        /// </summary>
        private static async Task<string?> GetStringWithFallbackAsync(string relativeUrl, CancellationToken ct = default)
        {
            var candidates = GetCandidateBaseUrls();
            Exception? lastEx = null;
            string? lastStatus = null;

            foreach (var baseUrl in candidates)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var client = GetClientForBaseUrl(baseUrl);
                    using var response = await client.GetAsync(relativeUrl, ct).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        _stickyHealthyBaseUrl = baseUrl;
                        Interlocked.Exchange(ref _stickySetTicks, Environment.TickCount64);
                        ActiveEndpointLabel = LabelForBaseUrl(baseUrl);
                        LastError = null;
                        return body;
                    }

                    lastStatus = $"HTTP {(int)response.StatusCode}";
                    Logger.LogWarning($"[Modrinth] {LabelForBaseUrl(baseUrl)} 返回 {lastStatus}: {relativeUrl}");
                    // 4xx（非 429）说明参数或资源本身不存在，不再换节点白试
                    if ((int)response.StatusCode >= 400 && (int)response.StatusCode < 500 && (int)response.StatusCode != 429)
                        break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    Logger.LogWarning($"[Modrinth] {LabelForBaseUrl(baseUrl)} 请求失败 ({ex.GetType().Name}: {ex.Message})，尝试备用节点…");
                }
            }

            LastError = lastEx != null
                ? $"连接资源源失败：{lastEx.Message}"
                : (lastStatus != null ? $"资源源返回异常：{lastStatus}" : "无法连接到 Modrinth 与 MCIM 镜像");
            return null;
        }

        private static async Task<string?> PostJsonWithFallbackAsync(string relativeUrl, string jsonBody, CancellationToken ct = default)
        {
            var candidates = GetCandidateBaseUrls();
            Exception? lastEx = null;

            foreach (var baseUrl in candidates)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var client = GetClientForBaseUrl(baseUrl);
                    using var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
                    using var response = await client.PostAsync(relativeUrl, content, ct).ConfigureAwait(false);
                    if (response.IsSuccessStatusCode)
                    {
                        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                        _stickyHealthyBaseUrl = baseUrl;
                        Interlocked.Exchange(ref _stickySetTicks, Environment.TickCount64);
                        ActiveEndpointLabel = LabelForBaseUrl(baseUrl);
                        LastError = null;
                        return body;
                    }
                    if ((int)response.StatusCode >= 400 && (int)response.StatusCode < 500 && (int)response.StatusCode != 429)
                        break;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastEx = ex;
                    Logger.LogWarning($"[Modrinth] POST {LabelForBaseUrl(baseUrl)} 失败 ({ex.Message})，尝试备用节点…");
                }
            }

            if (lastEx != null) LastError = $"请求失败：{lastEx.Message}";
            return null;
        }

        private static T? GetFromCache<T>(string key) where T : class
        {
            lock (_cacheLock)
            {
                if (_cache.TryGetValue(key, out var entry) && DateTime.Now - entry.fetched < _cacheDuration)
                    return entry.data as T;
                _cache.Remove(key);
                return null;
            }
        }

        private static void SetCache(string key, object? data)
        {
            lock (_cacheLock)
            {
                if (_cache.Count >= MaxCacheEntries)
                {
                    var now = DateTime.Now;
                    var expired = _cache.Where(kv => now - kv.Value.fetched >= _cacheDuration).Select(kv => kv.Key).ToList();
                    foreach (var k in expired) _cache.Remove(k);

                    if (_cache.Count >= MaxCacheEntries)
                    {
                        var oldest = _cache.OrderBy(kv => kv.Value.fetched).Take(MaxCacheEntries / 4).Select(kv => kv.Key).ToList();
                        foreach (var k in oldest) _cache.Remove(k);
                    }
                }
                _cache[key] = (DateTime.Now, data);
            }
        }

        public async Task<List<ModProject>> SearchProjectsAsync(
            string query,
            int limit = 20,
            string sort = "relevance",
            string? projectType = null,
            int offset = 0,
            string? gameVersion = null,
            string? categoryTag = null,
            string? environment = null,
            CancellationToken ct = default)
        {
            string cleanQuery = (query ?? string.Empty).Trim();
            string? categorySlug = MapChineseTagToModrinthCategory(categoryTag);
            // 如果传入的是未知非中文自定义标签，退回拼进 query
            if (!string.IsNullOrWhiteSpace(categoryTag) && categorySlug == null)
            {
                string extra = MapChineseTagToEnglishKeyword(categoryTag);
                cleanQuery = string.IsNullOrEmpty(cleanQuery) ? extra : $"{cleanQuery} {extra}";
            }

            var cacheKey = $"search_{cleanQuery}_{limit}_{sort}_{projectType}_{offset}_{gameVersion}_{categorySlug}_{environment}";
            var cached = GetFromCache<List<ModProject>>(cacheKey);
            if (cached != null) return cached;

            try
            {
                var url = $"search?query={Uri.EscapeDataString(cleanQuery)}&limit={limit}&index={Uri.EscapeDataString(sort)}&offset={Math.Max(0, offset)}";

                var facets = new List<string>();
                if (!string.IsNullOrWhiteSpace(projectType))
                    facets.Add($"[\"project_type:{projectType}\"]");

                if (!string.IsNullOrWhiteSpace(gameVersion))
                {
                    string gv = gameVersion.Trim();
                    if (ShortVersionExpansions.TryGetValue(gv, out var expanded))
                    {
                        var orGroup = string.Join(",", expanded.Select(v => $"\"versions:{v}\""));
                        facets.Add($"[{orGroup}]");
                    }
                    else
                    {
                        facets.Add($"[\"versions:{gv}\"]");
                    }
                }

                if (!string.IsNullOrWhiteSpace(categorySlug))
                    facets.Add($"[\"categories:{categorySlug}\"]");

                if (string.Equals(environment, "客户端", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(environment, "client", StringComparison.OrdinalIgnoreCase))
                {
                    facets.Add("[\"client_side:required\",\"client_side:optional\"]");
                }
                else if (string.Equals(environment, "服务端", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(environment, "server", StringComparison.OrdinalIgnoreCase))
                {
                    facets.Add("[\"server_side:required\",\"server_side:optional\"]");
                }

                if (facets.Count > 0)
                {
                    string facetsJson = "[" + string.Join(",", facets) + "]";
                    url += "&facets=" + Uri.EscapeDataString(facetsJson);
                }

                string? jsonStr = await GetStringWithFallbackAsync(url, ct).ConfigureAwait(false);
                if (string.IsNullOrEmpty(jsonStr))
                    return new List<ModProject>();

                var json = JObject.Parse(jsonStr);
                var projects = new List<ModProject>();
                var hits = json["hits"];
                if (hits != null)
                {
                    foreach (var hit in hits)
                    {
                        var rawType = hit["project_type"]?.ToString() ?? "mod";
                        projects.Add(new ModProject
                        {
                            Id = hit["project_id"]?.ToString() ?? "",
                            Name = hit["title"]?.ToString() ?? "",
                            Summary = hit["description"]?.ToString() ?? "",
                            IconUrl = hit["icon_url"]?.ToString() ?? "https://cdn.modrinth.com/assets/logo.png",
                            Author = hit["author"]?.ToString() ?? "",
                            Downloads = (long)(hit["downloads"] ?? 0),
                            Platform = ProjectPlatform.Modrinth,
                            Type = ParseProjectType(rawType),
                            WebUrl = $"https://modrinth.com/{rawType}/{hit["slug"] ?? hit["project_id"]}"
                        });
                    }
                }

                // 仅在网络成功且有返回（或确实合法 0 结果）时缓存，绝不缓存网络异常导致的空列表
                if (LastError == null)
                    SetCache(cacheKey, projects);
                return projects;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LastError = $"解析资源数据失败：{ex.Message}";
                Logger.LogWarning($"[Modrinth] SearchProjectsAsync 异常: {ex.Message}");
                return new List<ModProject>();
            }
        }

        private static ProjectType ParseProjectType(string raw) => raw switch
        {
            "mod" => ProjectType.Mod,
            "modpack" => ProjectType.Modpack,
            "resourcepack" => ProjectType.ResourcePack,
            "shader" => ProjectType.Shader,
            "datapack" => ProjectType.DataPack,
            _ => ProjectType.Mod
        };

        public Task<List<ModProject>> GetTrendingAsync(int limit = 10, string? projectType = null, string? gameVersion = null, string? environment = null, CancellationToken ct = default)
            => SearchProjectsAsync("", limit, "downloads", projectType, 0, gameVersion, null, environment, ct);

        public Task<List<ModProject>> GetNewestAsync(int limit = 10, string? projectType = null, string? gameVersion = null, string? environment = null, CancellationToken ct = default)
            => SearchProjectsAsync("", limit, "newest", projectType, 0, gameVersion, null, environment, ct);

        public async Task<List<ModFile>> GetVersionsAsync(string projectId, string? gameVersion = null, string? loader = null)
        {
            var filters = new List<string>();
            if (!string.IsNullOrEmpty(gameVersion)) filters.Add($"game_versions={Uri.EscapeDataString($"[\"{gameVersion}\"]")}");
            if (!string.IsNullOrEmpty(loader)) filters.Add($"loaders={Uri.EscapeDataString($"[\"{loader}\"]")}");

            var cacheKey = $"versions_{projectId}_{gameVersion}_{loader}";
            var cached = GetFromCache<List<ModFile>>(cacheKey);
            if (cached != null) return cached;

            try
            {
                // Modrinth /v2/project/{id}/version 一次性返回完整版本数组（不支持 limit/offset 分页）；
                // 之前循环 8 次导致每次打开资源详情都重复下载 8 遍全量 JSON、拖慢 8 倍且版本表重复 8 份！
                var query = $"project/{Uri.EscapeDataString(projectId)}/version";
                if (filters.Any()) query += "?" + string.Join("&", filters);

                string? jsonStr = await GetStringWithFallbackAsync(query).ConfigureAwait(false);
                var files = new List<ModFile>();
                if (!string.IsNullOrEmpty(jsonStr))
                {
                    var jsonArray = JArray.Parse(jsonStr);
                    var seenIds = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var v in jsonArray)
                    {
                        try
                        {
                            string vid = v["id"]?.ToString() ?? "";
                            if (!string.IsNullOrEmpty(vid) && !seenIds.Add(vid)) continue;
                            var primaryFile = SafeGetPrimaryFile(v);
                            if (primaryFile != null)
                            {
                                files.Add(new ModFile
                                {
                                    FileId = vid,
                                    FileName = primaryFile["filename"]?.ToString() ?? "",
                                    DownloadUrl = primaryFile["url"]?.ToString() ?? "",
                                    Size = (long)(primaryFile["size"] ?? 0),
                                    ReleaseDate = v["date_published"]?.ToString() ?? "",
                                    VersionType = v["version_type"]?.ToString() ?? "release",
                                    GameVersions = SafeJsonArray<string>(v, "game_versions"),
                                    Loaders = SafeJsonArray<string>(v, "loaders"),
                                    Downloads = (long)(v["downloads"] ?? 0),
                                    Dependencies = SafeDependencies(v)
                                });
                            }
                        }
                        catch { }
                    }
                }

                if (files.Count > 0 || LastError == null)
                    SetCache(cacheKey, files);
                return files;
            }
            catch
            {
                return new List<ModFile>();
            }
        }

        public async Task<ModFile?> GetVersionByHashAsync(string hash, string algorithm = "sha1")
        {
            try
            {
                string? jsonStr = await GetStringWithFallbackAsync($"version_file/{hash}?algorithm={algorithm}").ConfigureAwait(false);
                if (string.IsNullOrEmpty(jsonStr)) return null;

                var v = JObject.Parse(jsonStr);
                var primaryFile = v["files"]?.FirstOrDefault(f => (bool?)f["primary"] == true) ?? v["files"]?.FirstOrDefault();
                if (primaryFile == null) return null;

                return new ModFile
                {
                    FileId = v["id"]?.ToString() ?? "",
                    ProjectId = v["project_id"]?.ToString() ?? "",
                    FileName = primaryFile["filename"]?.ToString() ?? "",
                    DownloadUrl = primaryFile["url"]?.ToString() ?? "",
                    Size = (long)(primaryFile["size"] ?? 0),
                    Hashes = new Dictionary<string, string>
                    {
                        { "sha1", primaryFile["hashes"]?["sha1"]?.ToString() ?? "" },
                        { "sha512", primaryFile["hashes"]?["sha512"]?.ToString() ?? "" }
                    }
                };
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 批量检查本地 Mod 更新：POST /v2/version_files/update（按 SHA-1 哈希一次查整个 mods 文件夹）。
        /// </summary>
        public async Task<List<ModUpdateInfo>> CheckModUpdatesBatchAsync(
            Dictionary<string, string> sha1ToFilePath,
            string? loader,
            string? gameVersion,
            CancellationToken ct = default)
        {
            var updates = new List<ModUpdateInfo>();
            if (sha1ToFilePath == null || sha1ToFilePath.Count == 0) return updates;

            var payload = new Dictionary<string, object>
            {
                ["hashes"] = sha1ToFilePath.Keys.ToArray(),
                ["algorithm"] = "sha1",
                ["loaders"] = string.IsNullOrWhiteSpace(loader)
                    ? new[] { "fabric", "forge", "neoforge", "quilt" }
                    : new[] { loader.Trim().ToLowerInvariant() },
                ["game_versions"] = string.IsNullOrWhiteSpace(gameVersion)
                    ? Array.Empty<string>()
                    : new[] { gameVersion.Trim() }
            };

            string body = JsonConvert.SerializeObject(payload);
            string? respStr = await PostJsonWithFallbackAsync("version_files/update", body, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(respStr)) return updates;

            try
            {
                var root = JObject.Parse(respStr);
                foreach (var prop in root.Properties())
                {
                    string oldSha1 = prop.Name;
                    if (!sha1ToFilePath.TryGetValue(oldSha1, out var localPath)) continue;

                    var v = prop.Value;
                    var primaryFile = SafeGetPrimaryFile(v);
                    if (primaryFile == null) continue;

                    string newSha1 = primaryFile["hashes"]?["sha1"]?.ToString() ?? string.Empty;
                    if (string.Equals(oldSha1, newSha1, StringComparison.OrdinalIgnoreCase)) continue;

                    string downloadUrl = primaryFile["url"]?.ToString() ?? string.Empty;
                    string newFileName = primaryFile["filename"]?.ToString() ?? string.Empty;
                    if (string.IsNullOrEmpty(downloadUrl) || string.IsNullOrEmpty(newFileName)) continue;

                    updates.Add(new ModUpdateInfo
                    {
                        FilePath = localPath,
                        CurrentFileName = System.IO.Path.GetFileName(localPath),
                        CurrentSha1 = oldSha1,
                        ProjectId = v["project_id"]?.ToString() ?? string.Empty,
                        NewVersionId = v["id"]?.ToString() ?? string.Empty,
                        NewVersionNumber = v["version_number"]?.ToString() ?? v["name"]?.ToString() ?? "新版",
                        NewFileName = newFileName,
                        DownloadUrl = downloadUrl,
                        FileSize = (long)(primaryFile["size"] ?? 0),
                        NewSha1 = newSha1
                    });
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning($"[Modrinth] 解析批量 Mod 更新失败: {ex.Message}");
            }

            return updates;
        }

        public async Task<ResourceDetail?> GetProjectDetailAsync(string projectId)
        {
            var cacheKey = $"detail_{projectId}";
            var cached = GetFromCache<ResourceDetail>(cacheKey);
            if (cached != null) return cached;

            try
            {
                string? jsonStr = await GetStringWithFallbackAsync($"project/{projectId}").ConfigureAwait(false);
                if (string.IsNullOrEmpty(jsonStr)) return null;

                var json = JObject.Parse(jsonStr);
                var rawType = json["project_type"]?.ToString() ?? "mod";
                var publishedStr = json["published"]?.ToString();
                var updatedStr = json["updated"]?.ToString();

                var detail = new ResourceDetail
                {
                    Id = json["id"]?.ToString() ?? "",
                    Name = json["title"]?.ToString() ?? "",
                    Summary = json["description"]?.ToString() ?? "",
                    Description = StripMarkdown(json["body"]?.ToString() ?? ""),
                    IconUrl = json["icon_url"]?.ToString() ?? "https://cdn.modrinth.com/assets/logo.png",
                    Author = SafeNavigateString(json, new[] { "team", "members", "[0]", "user", "username" }) ?? string.Empty,
                    Downloads = (long)(json["downloads"] ?? 0),
                    Followers = (int)(json["followers"] ?? 0),
                    DateCreated = ParseModrinthDate(publishedStr),
                    DateModified = ParseModrinthDate(updatedStr),
                    License = NonEmpty(SafeNavigateString(json, new[] { "license", "name" }))
                           ?? NonEmpty(SafeNavigateString(json, new[] { "license", "id" }))
                           ?? "Unknown",
                    Platform = ProjectPlatform.Modrinth,
                    Type = ParseProjectType(rawType),
                    WebUrl = $"https://modrinth.com/{rawType}/{json["slug"] ?? projectId}",
                    Categories = SafeJsonArray<string>(json, "categories"),
                    GameVersions = SafeJsonArray<string>(json, "game_versions"),
                    Loaders = SafeJsonArray<string>(json, "loaders"),
                    GalleryImages = SafeGalleryImages(json),
                    SourceUrl = json["source_url"]?.ToString() ?? string.Empty,
                    IssuesUrl = json["issues_url"]?.ToString() ?? string.Empty,
                    WikiUrl = json["wiki_url"]?.ToString() ?? string.Empty,
                    DiscordUrl = json["discord_url"]?.ToString() ?? string.Empty,
                    DonationUrl = json["donation_urls"] is JArray don && don.Count > 0
                                  ? don[0]?["url"]?.ToString() ?? string.Empty : string.Empty
                };

                detail.IsClientSideOnly = json["client_side"]?.ToString() == "required";
                detail.IsServerSideOnly = json["server_side"]?.ToString() == "required";

                try
                {
                    string teamId = json["team"]?.ToString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(teamId))
                    {
                        string? teamJson = await GetStringWithFallbackAsync($"team/{teamId}/members").ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(teamJson))
                        {
                            var arr = JArray.Parse(teamJson);
                            var list = new List<ResourceAuthor>();
                            foreach (var m in arr)
                            {
                                list.Add(new ResourceAuthor
                                {
                                    Name = m["user"]?["username"]?.ToString() ?? string.Empty,
                                    AvatarUrl = m["user"]?["avatar_url"]?.ToString() ?? string.Empty,
                                    Role = m["role"]?.ToString() ?? string.Empty,
                                    IsOrganization = string.Equals(m["role"]?.ToString(), "Organization", StringComparison.OrdinalIgnoreCase),
                                    Url = "https://modrinth.com/user/" + (m["user"]?["username"]?.ToString() ?? string.Empty)
                                });
                            }
                            detail.Authors = list;

                            if (string.IsNullOrWhiteSpace(detail.Author))
                            {
                                var lead = list.FirstOrDefault(a => a.Role.Contains("Lead", StringComparison.OrdinalIgnoreCase))
                                           ?? list.FirstOrDefault(a => a.Role.Contains("Owner", StringComparison.OrdinalIgnoreCase))
                                           ?? list.FirstOrDefault();
                                if (lead != null) detail.Author = lead.Name;
                            }
                        }
                    }
                }
                catch { }

                SetCache(cacheKey, detail);
                return detail;
            }
            catch
            {
                return null;
            }
        }

        private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

        private static string? SafeNavigateString(JToken root, string[] path)
        {
            try
            {
                JToken? current = root;
                foreach (var key in path)
                {
                    if (current == null) return null;
                    if (key.StartsWith("[") && key.EndsWith("]"))
                    {
                        int idx = int.Parse(key.Trim('[', ']'));
                        if (current is JArray arr && idx < arr.Count)
                            current = arr[idx];
                        else
                            return null;
                    }
                    else
                    {
                        current = current[key];
                    }
                }
                return current?.ToString();
            }
            catch
            {
                return null;
            }
        }

        private static List<T> SafeJsonArray<T>(JToken root, string key) where T : class
        {
            try
            {
                var token = root[key];
                if (token == null) return new List<T>();
                return token.ToObject<List<T>>() ?? new List<T>();
            }
            catch
            {
                return new List<T>();
            }
        }

        private static List<GalleryImage> SafeGalleryImages(JToken json)
        {
            try
            {
                var gallery = json["gallery"];
                if (gallery == null || !gallery.Any()) return new List<GalleryImage>();

                var urls = new List<GalleryImage>();
                foreach (var item in gallery)
                {
                    try
                    {
                        var url = item["url"]?.ToString();
                        if (!string.IsNullOrEmpty(url))
                            urls.Add(new GalleryImage { Url = url! });
                    }
                    catch { }
                }
                return urls;
            }
            catch
            {
                return new List<GalleryImage>();
            }
        }

        private static JToken? SafeGetPrimaryFile(JToken version)
        {
            try
            {
                var files = version["files"];
                if (files == null || !files.Any()) return null;

                foreach (var f in files)
                {
                    if ((bool?)f["primary"] == true) return f;
                }
                return files.FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        private static List<ModDependency> SafeDependencies(JToken version)
        {
            try
            {
                var deps = version["dependencies"];
                if (deps == null || !deps.Any()) return new List<ModDependency>();

                var result = new List<ModDependency>();
                foreach (var d in deps)
                {
                    result.Add(new ModDependency
                    {
                        ProjectId = d["project_id"]?.ToString() ?? string.Empty,
                        VersionId = d["version_id"]?.ToString() ?? string.Empty,
                        FileName = d["file_name"]?.ToString() ?? string.Empty,
                        DependencyType = d["dependency_type"]?.ToString() ?? "required"
                    });
                }
                return result;
            }
            catch
            {
                return new List<ModDependency>();
            }
        }

        private DateTime ParseModrinthDate(string? dateStr)
        {
            if (string.IsNullOrEmpty(dateStr)) return DateTime.Now;

            string[] formats = {
                "yyyy-MM-ddTHH:mm:ss.fffZ",
                "yyyy-MM-ddTHH:mm:ssZ",
                "yyyy-MM-ddTHH:mm:ss.fffffffZ",
                "yyyy-MM-dd'T'HH:mm:ss.fffK",
                "yyyy-MM-dd HH:mm:ss",
                "yyyy-MM-dd"
            };

            foreach (var fmt in formats)
            {
                if (DateTime.TryParseExact(dateStr, fmt, null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var result))
                    return result;
            }

            if (DateTime.TryParse(dateStr, out var fallback)) return fallback;
            return DateTime.Now;
        }

        private string StripMarkdown(string markdown)
        {
            if (string.IsNullOrEmpty(markdown)) return "";

            var text = System.Text.RegularExpressions.Regex.Replace(markdown, @"!\[.*?\]\(.*?\)", "");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\[([^\]]+)\]\([^)]+\)", "$1");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"#{1,6}\s*", "");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\*\*(.+?)\*\*", "$1");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\*(.+?)\*", "$1");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"`(.+?)`", "$1");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"~~(.+?)~~", "$1");
            text = System.Text.RegularExpressions.Regex.Replace(text, @"^>\s?", "", System.Text.RegularExpressions.RegexOptions.Multiline);
            text = System.Text.RegularExpressions.Regex.Replace(text, @"^[-*+]\s+", "- ", System.Text.RegularExpressions.RegexOptions.Multiline);
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\n{3,}", "\n\n");

            return text.Trim();
        }

        public async Task<List<ModFile>> GetFilteredVersionsAsync(string projectId, string? gameVersion = null, string? loader = null)
        {
            var allVersions = await GetVersionsAsync(projectId);

            if (!string.IsNullOrEmpty(gameVersion))
            {
                allVersions = allVersions.Where(v => v.GameVersions.Contains(gameVersion) || v.GameVersions.Count == 0).ToList();
            }

            if (!string.IsNullOrEmpty(loader))
            {
                allVersions = allVersions.Where(v => v.Loaders.Contains(loader, StringComparer.OrdinalIgnoreCase) || v.Loaders.Count == 0).ToList();
            }

            return allVersions.OrderByDescending(v => v.ReleaseDate).ToList();
        }
    }
}
