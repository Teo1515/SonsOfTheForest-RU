using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Checks GitHub Releases for newer modular component versions (voice, textures, videos, visual_core)
/// without embedding any GitHub tokens or secrets in the executable.
/// Gracefully handles private repositories (reads optional runtime token from SOTF_RU_GH_TOKEN / GITHUB_TOKEN).
/// </summary>
public static class UpdateChecker
{
    public const string RepoOwner = "Teo1515";
    public const string RepoName = "SonsOfTheForest-RU";
    public const string ReleasesApiUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases?per_page=10";
    public const string ReleasesWebUrl = $"https://github.com/{RepoOwner}/{RepoName}/releases";

    public enum CheckStatus
    {
        UpToDate,
        UpdatesAvailable,
        PrivateRepoAuthRequired,
        NoReleasesYet,
        Error
    }

    public record ComponentUpdateItem(
        string ComponentId,
        string InstalledVersion,
        string RemoteVersion,
        bool UpdateAvailable,
        bool HasDownloadableAsset,
        string AssetDownloadUrl,
        string AssetSha256,
        string Note);

    public record UpdateCheckResult(
        CheckStatus Status,
        string ReleaseTag,
        bool IsPrerelease,
        string ReleaseUrl,
        string Message,
        List<ComponentUpdateItem> Components,
        Installer.PackageInfo OnlinePackage = null);

    private static string ResolveOptionalEnvToken() => GitHubAuth.ResolveTokenSilent();

    private static HttpClient CreateClient(string token)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SonsOfTheForestRU-Setup/0.6.0-beta.1");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrWhiteSpace(token))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    public static async Task<UpdateCheckResult> CheckAsync(
        string gameDir,
        CancellationToken ct = default,
        bool allowSilentAuth = true,
        string manifestUrlOverride = null,
        bool allowLocalhostForTests = false)
    {
        HttpClient authHttp = null;
        HttpResponseMessage authResp = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(manifestUrlOverride))
            {
#if DEBUG || ALLOW_TEST_FLAGS
                var ovUri = new Uri(manifestUrlOverride);
                bool isLocal = allowLocalhostForTests &&
                    ovUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                    (ovUri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                     ovUri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));
                bool isOfficialRepo = ovUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
                    (ovUri.AbsoluteUri.StartsWith("https://github.com/Teo1515/SonsOfTheForest-RU/", StringComparison.OrdinalIgnoreCase) ||
                     ovUri.AbsoluteUri.StartsWith("https://api.github.com/repos/Teo1515/SonsOfTheForest-RU/", StringComparison.OrdinalIgnoreCase));
                if (!isLocal && !isOfficialRepo)
                    throw new InvalidOperationException("Недопустимый URL манифеста: " + ovUri.Host);
                using var mHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
                string mJson = await mHttp.GetStringAsync(ovUri, ct);
                var (mItems, mPkg) = ParseManifest(mJson, gameDir, new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase), null);
                return new UpdateCheckResult(CheckStatus.UpToDate, mPkg?.Version ?? "0.6.0-beta.1", true, ReleasesWebUrl,
                    "Онлайн-манифест загружен.", mItems, mPkg);
#else
                throw new InvalidOperationException("Параметр --manifest-url отключён в публичной сборке.");
#endif
            }
            // Tier 1: Try zero-auth first (seamless for future public release!)
            using var anonHttp = CreateClient(null);
            using var anonResp = await anonHttp.GetAsync(ReleasesApiUrl, ct);

            HttpClient activeHttp = anonHttp;
            HttpResponseMessage resp = anonResp;
            string token = null;

            if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                // Tier 2: Private repo -> silently resolve Windows DPAPI / Git Credential Manager / gh / env token
                token = allowSilentAuth ? GitHubAuth.ResolveTokenSilent() : null;
                if (!string.IsNullOrWhiteSpace(token))
                {
                    authHttp = CreateClient(token);
                    authResp = await authHttp.GetAsync(ReleasesApiUrl, ct);
                    activeHttp = authHttp;
                    resp = authResp;
                }
            }

            if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
            {
                return new UpdateCheckResult(
                    CheckStatus.PrivateRepoAuthRequired,
                    null, false, ReleasesWebUrl,
                    "Репозиторий приватный — нажмите «Войти в GitHub» для загрузки обновлений (после публикации вход не потребуется).",
                    new List<ComponentUpdateItem>());
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    CheckStatus.Error, null, false, ReleasesWebUrl,
                    $"Ошибка GitHub API (HTTP {(int)resp.StatusCode}).",
                    new List<ComponentUpdateItem>());
            }

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var http = activeHttp;
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                return new UpdateCheckResult(
                    CheckStatus.NoReleasesYet, null, false, ReleasesWebUrl,
                    "Опубликованных релизов пока нет.",
                    new List<ComponentUpdateItem>());
            }

            // Pick latest non-draft release (supports both Release and Pre-release)
            JsonElement? latestOpt = null;
            foreach (var rel in doc.RootElement.EnumerateArray())
            {
                bool isDraft = rel.TryGetProperty("draft", out var d) && d.GetBoolean();
                if (!isDraft)
                {
                    latestOpt = rel;
                    break;
                }
            }

            if (latestOpt == null)
            {
                return new UpdateCheckResult(
                    CheckStatus.NoReleasesYet, null, false, ReleasesWebUrl,
                    "Доступных релизов пока нет (только черновики).",
                    new List<ComponentUpdateItem>());
            }

            var latest = latestOpt.Value;
            string tag = latest.TryGetProperty("tag_name", out var tn) ? tn.GetString() : "0.0.0";
            bool isPre = latest.TryGetProperty("prerelease", out var pr) && pr.GetBoolean();
            string htmlUrl = latest.TryGetProperty("html_url", out var hu) ? hu.GetString() : ReleasesWebUrl;

            // Find components-manifest.json and index all release assets by filename
            string manifestApiUrl = null;
            string manifestBrowserUrl = null;
            var releaseAssets = new Dictionary<string, (string apiUrl, string browserUrl)>(StringComparer.OrdinalIgnoreCase);
            if (latest.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var an) ? an.GetString() : "";
                    var au = a.TryGetProperty("url", out var aup) ? aup.GetString() : null;
                    var bu = a.TryGetProperty("browser_download_url", out var bup) ? bup.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(name))
                        releaseAssets[name] = (au, bu);
                    if (string.Equals(name, "components-manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        manifestApiUrl = au;
                        manifestBrowserUrl = bu;
                    }
                }
            }

            var items = new List<ComponentUpdateItem>();
            Installer.PackageInfo onlinePkg = null;
            if (!string.IsNullOrWhiteSpace(manifestApiUrl) || !string.IsNullOrWhiteSpace(manifestBrowserUrl))
            {
                string manifestJson = await FetchAssetTextAsync(http, manifestApiUrl, manifestBrowserUrl, token, ct);
                if (!string.IsNullOrWhiteSpace(manifestJson))
                    (items, onlinePkg) = ParseManifest(manifestJson, gameDir, releaseAssets, token);
            }

            int updatesCount = items.Count(i => i.UpdateAvailable);
            string summary = updatesCount > 0
                ? $"Доступны обновления в {tag} ({updatesCount} комп.): " +
                  string.Join(", ", items.Where(i => i.UpdateAvailable).Select(i => $"{Installer.ComponentDisplayTitle(i.ComponentId)} {i.InstalledVersion}→{i.RemoteVersion}"))
                : $"Актуальная версия на GitHub: {tag}" + (isPre ? " (Pre-release)" : "") + " · все установленные компоненты актуальны.";

            return new UpdateCheckResult(
                updatesCount > 0 ? CheckStatus.UpdatesAvailable : CheckStatus.UpToDate,
                tag, isPre, htmlUrl, summary, items, onlinePkg);
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult(
                CheckStatus.Error, null, false, ReleasesWebUrl,
                "Нет подключения к интернету или GitHub временно недоступен.",
                new List<ComponentUpdateItem>());
        }
        catch (TaskCanceledException)
        {
            return new UpdateCheckResult(
                CheckStatus.Error, null, false, ReleasesWebUrl,
                "Превышено время ожидания ответа от GitHub.",
                new List<ComponentUpdateItem>());
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                CheckStatus.Error, null, false, ReleasesWebUrl,
                "Не удалось проверить обновления: " + GitHubAuth.ScrubSecrets(ex.Message),
                new List<ComponentUpdateItem>());
        }
        finally
        {
            authResp?.Dispose();
            authHttp?.Dispose();
        }
    }

    private static (List<ComponentUpdateItem> items, Installer.PackageInfo pkg) ParseManifest(
        string manifestJson,
        string gameDir,
        Dictionary<string, (string apiUrl, string browserUrl)> releaseAssets,
        string token)
    {
        var items = new List<ComponentUpdateItem>();
        var pkgComps = new Dictionary<string, Installer.ComponentPackageInfo>(StringComparer.OrdinalIgnoreCase);
        Installer.ComponentPackageInfo visualCore = null;
        string relTag = "0.6.0";
        long totalBytes = 0;

        using var mdoc = JsonDocument.Parse(manifestJson);
        if (mdoc.RootElement.TryGetProperty("release_tag", out var rt))
            relTag = rt.GetString()?.TrimStart('v') ?? relTag;

        if (mdoc.RootElement.TryGetProperty("components", out var comps) && comps.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in comps.EnumerateObject())
            {
                var cid = prop.Name.ToLowerInvariant();
                var ce = prop.Value;
                string remVer = ce.TryGetProperty("version", out var rv) ? rv.GetString() : "0.0.0";
                string title = ce.TryGetProperty("title", out var ctEl) ? ctEl.GetString() : Installer.ComponentDisplayTitle(cid);
                string dlUrl = ce.TryGetProperty("download_url", out var du) ? du.GetString() : "";
                string assetName = ce.TryGetProperty("asset", out var ae) ? ae.GetString() : "";
                string sha = ce.TryGetProperty("sha256", out var sh) ? sh.GetString() : "";
                string note = ce.TryGetProperty("note", out var nt) ? nt.GetString() : "";
                long sizeBytes = ce.TryGetProperty("size_bytes", out var sb) && sb.TryGetInt64(out var sbl) ? sbl : 0;
                int filesCnt = ce.TryGetProperty("count", out var cntEl) && cntEl.TryGetInt32(out var cntVal) ? cntVal : 0;

                if (string.IsNullOrWhiteSpace(dlUrl) && !string.IsNullOrWhiteSpace(assetName) &&
                    releaseAssets.TryGetValue(assetName, out var urls))
                {
                    dlUrl = (!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(urls.apiUrl))
                        ? urls.apiUrl
                        : (urls.browserUrl ?? urls.apiUrl ?? "");
                }

                var instRec = !string.IsNullOrWhiteSpace(gameDir) &&
                              (Installer.AllUserComponents.Contains(cid) || cid == Installer.CompVisualCore)
                    ? Installer.ReadComponentRecord(gameDir, cid)
                    : null;
                string instVer = instRec?.version;
                bool isInstalledFullVoice = cid == Installer.CompVoice && instRec?.files != null &&
                    instRec.files.Any(f => f.path.Replace('\\', '/').Equals("SonsOfTheForestRU/voicepack.json", StringComparison.OrdinalIgnoreCase));
                bool isRemoteLoaderOnly = cid == Installer.CompVoice &&
                    ((ce.TryGetProperty("loader_only", out var lo) && lo.ValueKind == JsonValueKind.True) ||
                     (ce.TryGetProperty("events", out var ev) && ev.TryGetInt32(out var evCnt) && evCnt == 0));
                bool upd = !string.IsNullOrWhiteSpace(instVer) &&
                           RedLoaderManager.CompareSemVer(remVer, instVer) > 0 &&
                           !(isInstalledFullVoice && isRemoteLoaderOnly);
                bool hasDl = !string.IsNullOrWhiteSpace(dlUrl);
                items.Add(new ComponentUpdateItem(cid, instVer, remVer, upd, hasDl, dlUrl, sha, note));

                var cInfo = new Installer.ComponentPackageInfo(
                    cid, title, note, remVer, null, null, filesCnt, sizeBytes, 0, false, dlUrl, sha);
                if (cid == Installer.CompVisualCore)
                    visualCore = cInfo;
                else if (Installer.AllUserComponents.Contains(cid))
                {
                    pkgComps[cid] = cInfo;
                    if (hasDl) totalBytes += sizeBytes;
                }
            }
        }

        var pkg = pkgComps.Values.Any(c => !string.IsNullOrWhiteSpace(c.DownloadUrl))
            ? new Installer.PackageInfo(relTag, RedLoaderManager.RecommendedVersion, 0, pkgComps.Values.Sum(c => c.FilesCount), totalBytes, 2, pkgComps, visualCore)
            : null;
        return (items, pkg);
    }

    private static async Task<string> FetchAssetTextAsync(HttpClient http, string apiUrl, string browserUrl, string token, CancellationToken ct)
    {
        // For private repos, GitHub requires downloading release assets via API url + Accept: application/octet-stream
        var target = (!string.IsNullOrWhiteSpace(token) && !string.IsNullOrWhiteSpace(apiUrl)) ? apiUrl : (browserUrl ?? apiUrl);
        if (string.IsNullOrWhiteSpace(target)) return null;

        var uri = new Uri(target);
        if (!ComponentDownloader.IsAllowedDownloadUri(uri))
            return null;

        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        if (!string.IsNullOrWhiteSpace(token) && target == apiUrl && ComponentDownloader.IsGitHubAuthHost(uri.Host))
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        return await resp.Content.ReadAsStringAsync(ct);
    }
}
