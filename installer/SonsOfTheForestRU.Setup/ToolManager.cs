using System.IO;
using System.IO.Compression;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Automatically manages external CLI tools required for local DDS & WebM generation
/// inside %LocalAppData%\SonsOfTheForestRU\tools\ so users NEVER have to install Python, texconv, or FFmpeg manually.
///   - texconv.exe: Microsoft DirectXTex (MIT License), official GitHub Release with pinned SHA-256
///   - ffmpeg.exe:  BtbN FFmpeg-Builds win64-lgpl (LGPL 2.1+), downloaded on-demand & invoked externally
/// </summary>
public static class ToolManager
{
    public const string TexconvUrl = "https://github.com/microsoft/DirectXTex/releases/download/may2026/texconv.exe";
    public const string TexconvSha256 = "dcfdec10244e02cf5037fba089c55fb7e1326b1c8181742d77d15fa5cb5eef06";
    public const string FfmpegLgplZipUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/ffmpeg-master-latest-win64-lgpl.zip";

    public static string ToolsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SonsOfTheForestRU", "tools");

    public static string CacheRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SonsOfTheForestRU", "cache");

    public static async Task<string> EnsureTexconvAsync(
        IProgress<ComponentDownloader.DownloadProgress> progress,
        CancellationToken ct,
        string localOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(localOverride) && File.Exists(localOverride))
            return localOverride;

        Directory.CreateDirectory(ToolsRoot);
        var dst = Path.Combine(ToolsRoot, "texconv.exe");
        if (File.Exists(dst) && string.Equals(Installer.Sha(dst), TexconvSha256, StringComparison.OrdinalIgnoreCase))
            return dst;

        await ComponentDownloader.DownloadFileWithRetryAsync(
            TexconvUrl, TexconvSha256, dst, "DirectXTex texconv.exe (MIT)", progress, ct);
        return dst;
    }

    public static async Task<string> EnsureFfmpegAsync(
        IProgress<ComponentDownloader.DownloadProgress> progress,
        CancellationToken ct,
        string localOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(localOverride) && File.Exists(localOverride))
            return localOverride;

        Directory.CreateDirectory(ToolsRoot);
        var dst = Path.Combine(ToolsRoot, "ffmpeg.exe");
        if (IsValidPeExecutable(dst, 10_000_000))
            return dst;
        if (File.Exists(dst))
        {
            try { File.Delete(dst); } catch { }
        }

        // Check system PATH before downloading ~170 MB archive
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var cand = Path.Combine(dir.Trim(), "ffmpeg.exe");
            if (IsValidPeExecutable(cand, 1_000_000)) return cand;
        }

        var tmpZip = Path.Combine(ToolsRoot, "ffmpeg_lgpl_download.zip");
        try
        {
            string expectedZipSha = await TryFetchBtbNSha256Async("ffmpeg-master-latest-win64-lgpl.zip", ct);
            await ComponentDownloader.DownloadFileWithRetryAsync(
                FfmpegLgplZipUrl, expectedZipSha, tmpZip, "FFmpeg LGPL (win64)", progress, ct);

            progress?.Report(new ComponentDownloader.DownloadProgress(
                "FFmpeg LGPL", 0, 0, 99, 0, 1, 1, "Извлечение ffmpeg.exe из архива..."));

            using var arc = ZipFile.OpenRead(tmpZip);
            var entry = arc.Entries.FirstOrDefault(e =>
                e.FullName.EndsWith("/bin/ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
                e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                throw new InvalidOperationException("В архиве FFmpeg не найден bin/ffmpeg.exe.");

            var tmpExe = dst + ".tmp";
            entry.ExtractToFile(tmpExe, true);
            if (File.Exists(dst)) File.Delete(dst);
            File.Move(tmpExe, dst);
            return dst;
        }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
        }
    }

    private static bool IsValidPeExecutable(string path, long minBytes)
    {
        if (!File.Exists(path)) return false;
        try
        {
            if (new FileInfo(path).Length < minBytes) return false;
            using var fs = File.OpenRead(path);
            Span<byte> mz = stackalloc byte[2];
            return fs.Read(mz) == 2 && mz[0] == (byte)'M' && mz[1] == (byte)'Z';
        }
        catch { return false; }
    }

    private static async Task<string> TryFetchBtbNSha256Async(string archiveName, CancellationToken ct)
    {
        try
        {
            using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("SonsOfTheForestRU-Setup/0.5.4");
            var txt = await http.GetStringAsync("https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/checksums.sha256", ct);
            foreach (var raw in txt.Split('\n'))
            {
                var line = raw.Trim();
                if (line.EndsWith(archiveName, StringComparison.OrdinalIgnoreCase))
                {
                    var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && parts[0].Length == 64)
                        return parts[0].ToLowerInvariant();
                }
            }
        }
        catch { }
        return null;
    }
}
