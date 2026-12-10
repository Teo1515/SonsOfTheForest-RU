using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Streaming component downloader with:
///   - Real-time progress (%, MB downloaded/total, live MB/s speed, ETA)
///   - Clean cancellation via CancellationToken (deletes partial temp files)
///   - Automatic retry & re-download on network drops or SHA-256 corruption (up to 3 attempts)
///   - Official GitHub domain allowlist and zero embedded secrets (reads optional env token at runtime)
/// </summary>
public static class ComponentDownloader
{
    public const int MaxAttempts = 3;

    public record DownloadProgress(
        string ComponentTitle,
        long DownloadedBytes,
        long TotalBytes,
        double Percent,
        double SpeedMBps,
        int Attempt,
        int MaxAttempts,
        string StatusText);

    private static string ResolveOptionalEnvToken() => GitHubAuth.ResolveTokenSilent();

    public static bool IsOfficialGitHubHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        return host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".github.com", StringComparison.OrdinalIgnoreCase) ||
               host.Equals("githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsGitHubAuthHost(string host) =>
        !string.IsNullOrWhiteSpace(host) &&
        (host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
         host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase));

    public static bool IsAllowedDownloadUri(Uri uri, bool allowLocalhostForTests = false)
    {
        if (uri == null) return false;
#if DEBUG || ALLOW_TEST_FLAGS
        if (allowLocalhostForTests &&
            uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            (uri.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }
#endif
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) return false;
        return IsOfficialGitHubHost(uri.Host);
    }

    /// <summary>
    /// Downloads a component archive to destinationPath, verifying SHA-256 with automatic retry on corruption or network failure.
    /// </summary>
    public static async Task<string> DownloadFileWithRetryAsync(
        string url,
        string expectedSha256,
        string destinationPath,
        string componentTitle,
        IProgress<DownloadProgress> progress,
        CancellationToken ct,
        bool allowLocalhostForTests = false)
    {
        var uri = new Uri(url);
        if (!IsAllowedDownloadUri(uri, allowLocalhostForTests))
            throw new InvalidOperationException("Загрузка разрешена только с официального домена GitHub: " + uri.Host);

        var token = ResolveOptionalEnvToken();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath)));
        Exception lastError = null;

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var partPath = destinationPath + $".part{attempt}";
            try
            {
                if (File.Exists(partPath)) File.Delete(partPath);

                progress?.Report(new DownloadProgress(
                    componentTitle, 0, 0, 0, 0, attempt, MaxAttempts,
                    attempt == 1 ? $"Подключение ({uri.Host})..." : $"Повторная загрузка (попытка {attempt}/{MaxAttempts})..."));

                // Manual redirect handling: validate EVERY redirect target BEFORE following & never leak Bearer token to CDN hosts
                using var handler = new HttpClientHandler { AllowAutoRedirect = false };
                using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("SonsOfTheForestRU-Setup/0.5.4");

                HttpResponseMessage resp = null;
                Uri currentUri = uri;
                for (int hops = 0; hops < 6; hops++)
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, currentUri);
                    if (!string.IsNullOrWhiteSpace(token) && IsGitHubAuthHost(currentUri.Host))
                        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    if (currentUri.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase))
                        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));

                    resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                    int code = (int)resp.StatusCode;
                    if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location != null)
                    {
                        var nextUri = resp.Headers.Location.IsAbsoluteUri
                            ? resp.Headers.Location
                            : new Uri(currentUri, resp.Headers.Location);
                        resp.Dispose();
                        resp = null;
                        if (!IsAllowedDownloadUri(nextUri, allowLocalhostForTests))
                            throw new InvalidOperationException("Заблокировано перенаправление на сторонний домен: " + nextUri.Host);
                        currentUri = nextUri;
                        continue;
                    }
                    break;
                }
                if (resp == null)
                    throw new InvalidOperationException("Слишком много перенаправлений при загрузке с GitHub.");

                using var activeResp = resp;
                if (activeResp.StatusCode == HttpStatusCode.NotFound || activeResp.StatusCode == HttpStatusCode.Unauthorized || activeResp.StatusCode == HttpStatusCode.Forbidden)
                {
                    throw new InvalidOperationException(
                        "Нет доступа к файлу релиза (приватный репозиторий — выполните вход в GitHub или используйте локальный пакет).");
                }
                if (!activeResp.IsSuccessStatusCode)
                    throw new HttpRequestException($"Сервер GitHub вернул ошибку HTTP {(int)activeResp.StatusCode} при загрузке {componentTitle}.");

                long totalBytes = activeResp.Content.Headers.ContentLength ?? -1;
                await using (var net = await activeResp.Content.ReadAsStreamAsync(ct))
                await using (var fs = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    var buffer = new byte[81920];
                    long downloaded = 0;
                    long windowBytes = 0;
                    var sw = Stopwatch.StartNew();
                    var lastTick = TimeSpan.Zero;
                    double smoothedSpeed = 0;
                    int read;

                    while ((read = await net.ReadAsync(buffer, ct)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                        downloaded += read;
                        windowBytes += read;

                        var elapsed = sw.Elapsed - lastTick;
                        if (elapsed.TotalMilliseconds >= 100 || (totalBytes > 0 && downloaded >= totalBytes))
                        {
                            double sec = Math.Max(elapsed.TotalSeconds, 0.001);
                            double instMBps = (windowBytes / 1048576.0) / sec;
                            smoothedSpeed = smoothedSpeed <= 0 ? instMBps : (smoothedSpeed * 0.6 + instMBps * 0.4);
                            windowBytes = 0;
                            lastTick = sw.Elapsed;

                            double pct = totalBytes > 0 ? Math.Clamp(downloaded * 100.0 / totalBytes, 0, 99.0) : 0;
                            string sizeText = totalBytes > 0
                                ? $"{downloaded / 1048576.0:F2} / {totalBytes / 1048576.0:F2} МБ · {smoothedSpeed:F1} МБ/с"
                                : $"{downloaded / 1048576.0:F2} МБ · {smoothedSpeed:F1} МБ/с";
                            progress?.Report(new DownloadProgress(componentTitle, downloaded, Math.Max(totalBytes, 0), pct, smoothedSpeed, attempt, MaxAttempts, sizeText));
                        }
                    }

                    if (totalBytes > 0 && downloaded != totalBytes)
                        throw new IOException($"Загрузка оборвалась: получено {downloaded} из {totalBytes} байт.");
                    if (downloaded == 0)
                        throw new IOException("Скачанный файл пуст.");
                }

                // Mandatory SHA-256 verification before accepting the file
                progress?.Report(new DownloadProgress(componentTitle, totalBytes > 0 ? totalBytes : 0, totalBytes > 0 ? totalBytes : 0, 99.5, 0, attempt, MaxAttempts, "Проверка контрольной суммы SHA-256..."));
                var actualSha = Installer.Sha(partPath);
                if (!string.IsNullOrWhiteSpace(expectedSha256) &&
                    !string.Equals(actualSha, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(partPath);
                    throw new InvalidDataException($"Файл повреждён (SHA-256 не совпал: получено {actualSha[..12]}..., ожидалось {expectedSha256.Trim()[..12]}...).");
                }

                if (File.Exists(destinationPath)) File.Delete(destinationPath);
                File.Move(partPath, destinationPath);
                progress?.Report(new DownloadProgress(componentTitle, totalBytes > 0 ? totalBytes : 0, totalBytes > 0 ? totalBytes : 0, 100.0, 0, attempt, MaxAttempts, "Загрузка и проверка SHA-256 завершены"));
                return actualSha;
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                // Do not retry auth/security errors
                if (ex is InvalidOperationException) throw;
                if (attempt < MaxAttempts)
                {
                    string safeMsg = GitHubAuth.ScrubSecrets(FormatFriendlyNetworkError(ex));
                    progress?.Report(new DownloadProgress(
                        componentTitle, 0, 0, 0, 0, attempt, MaxAttempts,
                        $"Ошибка ({safeMsg}) — повтор через {attempt} с..."));
                    await Task.Delay(TimeSpan.FromMilliseconds(800 * attempt), ct);
                }
            }
        }

        throw new InvalidOperationException($"Не удалось скачать {componentTitle} после {MaxAttempts} попыток: {GitHubAuth.ScrubSecrets(FormatFriendlyNetworkError(lastError))}", lastError);
    }

    private static string FormatFriendlyNetworkError(Exception ex) => ex switch
    {
        HttpRequestException => "Нет подключения к интернету или сервер GitHub временно недоступен.",
        TaskCanceledException => "Превышено время ожидания ответа от сервера GitHub.",
        _ => ex?.Message ?? "неизвестная сетевая ошибка"
    };

    /// <summary>
    /// Safely extracts a verified component zip archive into destinationDir with zip-slip & zip-bomb protection.
    /// </summary>
    public static void ExtractZipSafely(string zipPath, string destinationDir, CancellationToken ct)
    {
        const long MaxTotalUncompressedBytes = 4L * 1024 * 1024 * 1024; // 4 GiB safety cap
        const int MaxEntries = 10_000;

        Directory.CreateDirectory(destinationDir);
        var fullBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destinationDir)) + Path.DirectorySeparatorChar;
        using var arc = ZipFile.OpenRead(zipPath);
        if (arc.Entries.Count > MaxEntries)
            throw new InvalidOperationException($"Архив содержит слишком много файлов ({arc.Entries.Count}).");

        long totalExtracted = 0;
        foreach (var entry in arc.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var norm = entry.FullName.Replace('\\', '/');
            if (norm.StartsWith("/") || norm.Contains("../") || norm.Equals("..") || Path.IsPathRooted(norm))
                throw new InvalidOperationException("Небезопасный путь в архиве: " + entry.FullName);

            var rel = norm.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (string.IsNullOrEmpty(rel)) continue;
            var dst = Path.GetFullPath(Path.Combine(destinationDir, rel));
            if (!dst.StartsWith(fullBase, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Небезопасный путь в архиве: " + entry.FullName);

            if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
                Directory.CreateDirectory(dst);
            else
            {
                totalExtracted += entry.Length;
                if (totalExtracted > MaxTotalUncompressedBytes)
                    throw new InvalidOperationException("Превышен безопасный лимит распаковки архива (защита от zip-бомбы).");
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                entry.ExtractToFile(dst, true);
            }
        }
    }
}
