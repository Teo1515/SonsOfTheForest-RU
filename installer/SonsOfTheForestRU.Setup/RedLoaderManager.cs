using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Safe detection, official GitHub download, SHA-256 integrity verification, staged installation,
/// and transactional rollback for RedLoader (never auto-updates an existing installation and never touches existing mods).
/// </summary>
public static class RedLoaderManager
{
    public const string OfficialRepoUrl = "https://github.com/ToniMacaroni/RedLoader";
    public const string OfficialReleasesUrl = "https://github.com/ToniMacaroni/RedLoader/releases/tag/0.8.6";
    public const string RecommendedVersion = "0.8.6";
    public const string OfficialDownloadUrl = "https://github.com/ToniMacaroni/RedLoader/releases/download/0.8.6/Redloader.zip";
    public const long ExpectedArchiveSize = 36770854L;
    public const string ExpectedArchiveSha256 = "1429bee2fe6a5b1b82bb06a447762b09e9faf077138966fbfe65c687123fd4eb";

    private static readonly string[] RequiredArchiveEntries =
    {
        "_Redloader/info.json",
        "_Redloader/net6/RedLoader.dll",
        "version.dll",
        "doorstop_config.ini"
    };

    public enum Status
    {
        Missing,
        Compatible,
        PresentUnverified,
        Incompatible
    }

    public record InspectionResult(Status Status, string InstalledVersion, string RequiredVersion, string Summary)
    {
        public bool IsReady => Status is Status.Compatible or Status.PresentUnverified;
        public bool CanAutoInstall => Status == Status.Missing;
    }

    public record ProgressInfo(int StageIndex, string StageTitle, double Percent, string DetailText);

    public static InspectionResult Inspect(string gameDir, string requiredVersion = RecommendedVersion)
    {
        var req = string.IsNullOrWhiteSpace(requiredVersion) ? RecommendedVersion : requiredVersion.Trim();
        if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
            return new InspectionResult(Status.Missing, null, req, "Не установлен");

        var rlDir = Path.Combine(gameDir, "_Redloader");
        if (!Directory.Exists(rlDir))
            return new InspectionResult(Status.Missing, null, req, "Не установлен");

        var detected = ReadInstalledVersion(rlDir);
        if (string.IsNullOrWhiteSpace(detected))
            return new InspectionResult(Status.PresentUnverified, null, req, "Обнаружен (_Redloader)");

        if (CompareSemVer(detected, req) >= 0)
            return new InspectionResult(Status.Compatible, detected, req, $"v{detected} (совместим)");

        return new InspectionResult(Status.Incompatible, detected, req, $"v{detected} (нужна {req}+)");
    }

    public static string ReadInstalledVersion(string redLoaderDir)
    {
        // 1. Primary source: _Redloader/info.json -> {"version":"0.8.6"}
        var infoPath = Path.Combine(redLoaderDir, "info.json");
        if (File.Exists(infoPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(infoPath));
                if (doc.RootElement.TryGetProperty("version", out var v))
                {
                    var s = v.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(s)) return NormalizeSemVer(s);
                }
            }
            catch { }
        }

        // 2. Fallback: FileVersionInfo of _Redloader/net6/RedLoader.dll
        var dllPath = Path.Combine(redLoaderDir, "net6", "RedLoader.dll");
        if (File.Exists(dllPath))
        {
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(dllPath);
                var raw = !string.IsNullOrWhiteSpace(fvi.ProductVersion) ? fvi.ProductVersion : fvi.FileVersion;
                if (!string.IsNullOrWhiteSpace(raw)) return NormalizeSemVer(raw);
            }
            catch { }
        }

        return null;
    }

    private static string NormalizeSemVer(string raw)
    {
        var clean = raw.Split('+', '-')[0].Trim().TrimStart('v', 'V');
        var parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 3) return $"{parts[0]}.{parts[1]}.{parts[2]}";
        if (parts.Length == 2) return $"{parts[0]}.{parts[1]}.0";
        return clean;
    }

    public static int CompareSemVer(string a, string b)
    {
        static int[] Parse(string s)
        {
            var p = NormalizeSemVer(s ?? "0.0.0").Split('.');
            return new[]
            {
                p.Length > 0 && int.TryParse(p[0], out var x0) ? x0 : 0,
                p.Length > 1 && int.TryParse(p[1], out var x1) ? x1 : 0,
                p.Length > 2 && int.TryParse(p[2], out var x2) ? x2 : 0
            };
        }
        var va = Parse(a);
        var vb = Parse(b);
        for (int i = 0; i < 3; i++)
        {
            if (va[i] != vb[i]) return va[i].CompareTo(vb[i]);
        }
        return 0;
    }

    /// <summary>
    /// Downloads official RedLoader 0.8.6 from GitHub (or reads local archive when testing),
    /// verifies SHA-256 and archive structure, stages and installs into gameDir with full rollback on error.
    /// </summary>
    public static async Task<InspectionResult> InstallAsync(
        string gameDir,
        string requiredVersion,
        IProgress<ProgressInfo> progress,
        CancellationToken ct,
        string localArchiveOverride = null,
        string expectedSha256Override = null)
    {
        if (!Installer.HasGameExe(gameDir))
            throw new InvalidOperationException("Папка игры не найдена (отсутствует SonsOfTheForest.exe).");
        if (Installer.IsGameRunning())
            throw new InvalidOperationException("Закройте Sons of the Forest перед установкой RedLoader.");

        var current = Inspect(gameDir, requiredVersion);
        if (current.Status != Status.Missing)
            throw new InvalidOperationException("RedLoader уже установлен в этой папке. Автоматическое обновление отключено для сохранности ваших модов.");

        var workDir = Path.Combine(Path.GetTempPath(), "sotf_redloader_" + Guid.NewGuid().ToString("N")[..8]);
        var zipPath = Path.Combine(workDir, "Redloader.zip");
        var stageDir = Path.Combine(workDir, "stage");
        var backupDir = Path.Combine(workDir, "rollback_backup");

        var createdFiles = new List<string>();
        var createdDirs = new List<string>();
        var backedUpFiles = new List<(string dest, string backup)>();

        try
        {
            Directory.CreateDirectory(workDir);

            // STAGE 0: Download from official GitHub release (or copy local override for offline tests)
            if (!string.IsNullOrWhiteSpace(localArchiveOverride))
            {
                if (!File.Exists(localArchiveOverride))
                    throw new FileNotFoundException("Указанный локальный архив RedLoader не найден: " + localArchiveOverride);
                progress?.Report(new ProgressInfo(0, "Подготовка архива RedLoader", 25, Path.GetFileName(localArchiveOverride)));
                File.Copy(localArchiveOverride, zipPath, true);
                progress?.Report(new ProgressInfo(0, "Архив подготовлен", 52, $"{new FileInfo(zipPath).Length / 1048576.0:F1} МБ"));
            }
            else
            {
                await DownloadOfficialArchiveAsync(zipPath, progress, ct);
            }

            ct.ThrowIfCancellationRequested();

            // STAGE 1: SHA-256 & archive structure verification
            progress?.Report(new ProgressInfo(1, "Проверка целостности SHA-256", 58, "Вычисление хеша Redloader.zip..."));
            string expectedHash = expectedSha256Override ?? ExpectedArchiveSha256;
            string actualHash = ComputeSha256(zipPath);

            if (!string.IsNullOrEmpty(expectedHash) &&
                !string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Контрольная сумма SHA-256 архива RedLoader не совпадает.\nОжидалось: {expectedHash[..16]}...\nПолучено: {actualHash[..16]}...");
            }

            progress?.Report(new ProgressInfo(1, "Проверка структуры архива", 66, "Проверка обязательных компонентов RedLoader..."));
            ValidateArchiveSafetyAndEntries(zipPath);

            ct.ThrowIfCancellationRequested();

            // STAGE 2: Stage extraction + transactional copy into game folder
            Directory.CreateDirectory(stageDir);
            Directory.CreateDirectory(backupDir);
            progress?.Report(new ProgressInfo(2, "Распаковка архива во временную папку", 72, "Подготовка файлов к безопасной установке..."));
            ExtractArchiveSafely(zipPath, stageDir, ct);

            var stagedFiles = Directory.EnumerateFiles(stageDir, "*", SearchOption.AllDirectories).ToList();
            int total = Math.Max(stagedFiles.Count, 1);

            for (int i = 0; i < stagedFiles.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var src = stagedFiles[i];
                var rel = Path.GetRelativePath(stageDir, src);
                var dst = Path.Combine(gameDir, rel);

                // Never overwrite any existing user files inside Mods/ or UserData/
                if (rel.StartsWith("Mods" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                    rel.StartsWith("UserData" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    if (File.Exists(dst)) continue;
                }

                // Track newly created directories for clean rollback
                EnsureDirectoryTracked(Path.GetDirectoryName(dst), gameDir, createdDirs);

                if (File.Exists(dst))
                {
                    var bkp = Path.Combine(backupDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(bkp));
                    File.Copy(dst, bkp, true);
                    backedUpFiles.Add((dst, bkp));
                }
                else
                {
                    createdFiles.Add(dst);
                }

                File.Copy(src, dst, true);

                if (i % 5 == 0 || i == stagedFiles.Count - 1)
                {
                    double pct = 74.0 + (i + 1.0) / total * 20.0;
                    progress?.Report(new ProgressInfo(2, "Установка RedLoader в папку игры", pct, rel));
                }
            }

            // Ensure Mods directory exists (without touching existing content)
            var modsDir = Path.Combine(gameDir, "Mods");
            if (!Directory.Exists(modsDir))
            {
                Directory.CreateDirectory(modsDir);
                createdDirs.Add(modsDir);
            }

            // STAGE 3: Post-install verification
            progress?.Report(new ProgressInfo(3, "Проверка установленного RedLoader", 97, "Проверка _Redloader, version.dll и doorstop_config.ini..."));
            var verified = Inspect(gameDir, requiredVersion);
            if (!verified.IsReady ||
                !File.Exists(Path.Combine(gameDir, "version.dll")) ||
                !File.Exists(Path.Combine(gameDir, "doorstop_config.ini")) ||
                !File.Exists(Path.Combine(gameDir, "_Redloader", "net6", "RedLoader.dll")))
            {
                throw new InvalidOperationException("Повторная проверка после установки RedLoader не пройдена: отсутствуют обязательные файлы.");
            }

            progress?.Report(new ProgressInfo(3, "RedLoader успешно установлен", 100, $"Установлена версия {verified.InstalledVersion ?? RecommendedVersion}"));
            return verified;
        }
        catch
        {
            Rollback(createdFiles, createdDirs, backedUpFiles);
            throw;
        }
        finally
        {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); }
            catch { }
        }
    }

    private static async Task DownloadOfficialArchiveAsync(string destinationPath, IProgress<ProgressInfo> progress, CancellationToken ct)
    {
        progress?.Report(new ProgressInfo(0, "Подключение к официальному GitHub RedLoader", 3, "github.com/ToniMacaroni/RedLoader"));

        using var handler = new HttpClientHandler { AllowAutoRedirect = true };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SonsOfTheForestRU-Setup/0.4.0");

        using var resp = await http.GetAsync(OfficialDownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Не удалось скачать RedLoader с GitHub (HTTP {(int)resp.StatusCode}). Проверьте подключение к интернету.");

        // Ensure final redirected host is still an official GitHub domain
        var finalHost = resp.RequestMessage?.RequestUri?.Host ?? "";
        if (!ComponentDownloader.IsOfficialGitHubHost(finalHost))
        {
            throw new InvalidOperationException("Неожиданное перенаправление вне официального домена GitHub: " + finalHost);
        }

        long totalBytes = resp.Content.Headers.ContentLength ?? ExpectedArchiveSize;
        await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
        await using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

        var buffer = new byte[81920];
        long downloaded = 0;
        int read;
        var lastReport = DateTime.MinValue;

        while ((read = await netStream.ReadAsync(buffer, ct)) > 0)
        {
            await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
            downloaded += read;

            var now = DateTime.UtcNow;
            if ((now - lastReport).TotalMilliseconds >= 80 || downloaded >= totalBytes)
            {
                lastReport = now;
                double ratio = totalBytes > 0 ? Math.Clamp(downloaded / (double)totalBytes, 0, 1) : 0;
                double pct = 5.0 + ratio * 48.0;
                progress?.Report(new ProgressInfo(
                    0,
                    "Скачивание RedLoader 0.8.6 с GitHub",
                    pct,
                    $"{downloaded / 1048576.0:F1} / {totalBytes / 1048576.0:F1} МБ"));
            }
        }

        if (downloaded == 0)
            throw new InvalidOperationException("Скачанный архив RedLoader пуст. Повторите попытку позже.");
    }

    private static void ValidateArchiveSafetyAndEntries(string zipPath)
    {
        using var arc = ZipFile.OpenRead(zipPath);
        var entryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in arc.Entries)
        {
            var norm = entry.FullName.Replace('\\', '/');
            if (norm.StartsWith("/") || norm.Contains("../") || norm.Equals(".."))
                throw new InvalidOperationException("Обнаружен небезопасный путь в архиве RedLoader: " + entry.FullName);
            entryNames.Add(norm);
        }

        foreach (var req in RequiredArchiveEntries)
        {
            if (!entryNames.Contains(req))
                throw new InvalidOperationException($"Архив RedLoader повреждён или неполон: отсутствует {req}.");
        }
    }

    private static void ExtractArchiveSafely(string zipPath, string stageDir, CancellationToken ct)
    {
        var fullStage = Path.TrimEndingDirectorySeparator(Path.GetFullPath(stageDir)) + Path.DirectorySeparatorChar;
        using var arc = ZipFile.OpenRead(zipPath);
        foreach (var entry in arc.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar);
            if (string.IsNullOrEmpty(rel)) continue;

            var dst = Path.GetFullPath(Path.Combine(stageDir, rel));
            if (!dst.StartsWith(fullStage, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Попытка выхода за пределы каталога при распаковке: " + entry.FullName);

            if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\"))
            {
                Directory.CreateDirectory(dst);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            entry.ExtractToFile(dst, true);
        }
    }

    private static void EnsureDirectoryTracked(string dirPath, string gameRoot, List<string> createdDirs)
    {
        if (string.IsNullOrEmpty(dirPath) || Directory.Exists(dirPath)) return;
        var rootFull = Path.GetFullPath(gameRoot).TrimEnd(Path.DirectorySeparatorChar);
        var toCreate = new Stack<string>();
        var cur = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar);
        while (!string.IsNullOrEmpty(cur) &&
               !string.Equals(cur, rootFull, StringComparison.OrdinalIgnoreCase) &&
               !Directory.Exists(cur))
        {
            toCreate.Push(cur);
            cur = Path.GetDirectoryName(cur)?.TrimEnd(Path.DirectorySeparatorChar);
        }
        while (toCreate.Count > 0)
        {
            var d = toCreate.Pop();
            Directory.CreateDirectory(d);
            createdDirs.Add(d);
        }
    }

    private static void Rollback(
        List<string> createdFiles,
        List<string> createdDirs,
        List<(string dest, string backup)> backedUpFiles)
    {
        foreach (var f in createdFiles)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
        foreach (var (dest, bkp) in backedUpFiles)
        {
            try
            {
                if (File.Exists(bkp))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(bkp, dest, true);
                }
            }
            catch { }
        }
        foreach (var d in createdDirs.OrderByDescending(x => x.Length))
        {
            try
            {
                if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
                    Directory.Delete(d);
            }
            catch { }
        }
    }

    private static string ComputeSha256(string filePath)
    {
        using var s = File.OpenRead(filePath);
        using var h = SHA256.Create();
        return Convert.ToHexString(h.ComputeHash(s)).ToLowerInvariant();
    }
}
