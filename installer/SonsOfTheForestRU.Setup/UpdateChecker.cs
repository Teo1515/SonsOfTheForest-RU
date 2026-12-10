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
        List<ComponentUpdateItem> Components);

    private static string ResolveOptionalEnvToken() => GitHubAuth.ResolveTokenSilent();

    private static HttpClient CreateClient(string token)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SonsOfTheForestRU-Setup/0.5.3");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrWhiteSpace(token))
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    public static async Task<UpdateCheckResult> CheckAsync(string gameDir, CancellationToken ct = default, bool allowSilentAuth = true)
    {
        HttpClient authHttp = null;
        HttpResponseMessage authResp = null;
        try
        {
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

            // Find components-manifest.json asset in release
            string manifestApiUrl = null;
            string manifestBrowserUrl = null;
            if (latest.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.TryGetProperty("name", out var an) ? an.GetString() : "";
                    if (string.Equals(name, "components-manifest.json", StringComparison.OrdinalIgnoreCase))
                    {
                        manifestApiUrl = a.TryGetProperty("url", out var au) ? au.GetString() : null;
                        manifestBrowserUrl = a.TryGetProperty("browser_download_url", out var bu) ? bu.GetString() : null;
                        break;
                    }
                }
            }

            var items = new List<ComponentUpdateItem>();
            if (!string.IsNullOrWhiteSpace(manifestApiUrl) || !string.IsNullOrWhiteSpace(manifestBrowserUrl))
            {
                string manifestJson = await FetchAssetTextAsync(http, manifestApiUrl, manifestBrowserUrl, token, ct);
                if (!string.IsNullOrWhiteSpace(manifestJson))
                {
                    using var mdoc = JsonDocument.Parse(manifestJson);
                    if (mdoc.RootElement.TryGetProperty("components", out var comps) && comps.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in comps.EnumerateObject())
                        {
                            var cid = prop.Name.ToLowerInvariant();
                            var ce = prop.Value;
                            string remVer = ce.TryGetProperty("version", out var rv) ? rv.GetString() : "0.0.0";
                            string dlUrl = ce.TryGetProperty("download_url", out var du) ? du.GetString() : "";
                            string sha = ce.TryGetProperty("sha256", out var sh) ? sh.GetString() : "";
                            string note = ce.TryGetProperty("note", out var nt) ? nt.GetString() : "";

                            var instRec = !string.IsNullOrWhiteSpace(gameDir) &&
                                          (Installer.AllUserComponents.Contains(cid) || cid == Installer.CompVisualCore)
                                ? Installer.ReadComponentRecord(gameDir, cid)
                                : null;
                            string instVer = instRec?.version;
                            bool upd = !string.IsNullOrWhiteSpace(instVer) && RedLoaderManager.CompareSemVer(remVer, instVer) > 0;
                            items.Add(new ComponentUpdateItem(cid, instVer, remVer, upd, !string.IsNullOrWhiteSpace(dlUrl), dlUrl, sha, note));
                        }
                    }
                }
            }

            int updatesCount = items.Count(i => i.UpdateAvailable);
            string summary = updatesCount > 0
                ? $"Доступны обновления в {tag} ({updatesCount} комп.): " +
                  string.Join(", ", items.Where(i => i.UpdateAvailable).Select(i => $"{Installer.ComponentDisplayTitle(i.ComponentId)} {i.InstalledVersion}→{i.RemoteVersion}"))
                : $"Актуальная версия на GitHub: {tag}" + (isPre ? " (Pre-release)" : "") + " · все установленные компоненты актуальны.";

            return new UpdateCheckResult(
                updatesCount > 0 ? CheckStatus.UpdatesAvailable : CheckStatus.UpToDate,
                tag, isPre, htmlUrl, summary, items);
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
