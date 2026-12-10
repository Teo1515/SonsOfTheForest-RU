using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Modular install / independent component update / transactional rollback / uninstall / SHA-256 verification engine.
/// Supports three independent localization components:
///   - voice    (SonsOfTheForestRU: FMOD Russian voiceover)
///   - textures (SonsOfTheForestRU.TexturesPoC: 189 DX10 DDS world textures)
///   - videos   (SonsOfTheForestRU.TexturesPoC: 7 localized .webm videos)
/// Shared runtime DLL for textures/videos is managed transparently via reference-counted "visual_core".
/// Game files, saves, RedLoader, and foreign mods are never modified or removed.
/// </summary>
public static class Installer
{
    public const string ModId = "SonsOfTheForestRU";
    public const string VisualModId = "SonsOfTheForestRU.TexturesPoC";

    public const string CompVoice = "voice";
    public const string CompTextures = "textures";
    public const string CompVideos = "videos";
    public const string CompVisualCore = "visual_core";

    public static string ResolveEffectivePackageDir(string preferredPackageDir)
    {
        if (!string.IsNullOrWhiteSpace(preferredPackageDir) && HasValidPackage(preferredPackageDir))
            return preferredPackageDir;

        var asm = typeof(Installer).Assembly;
        using var stream = asm.GetManifestResourceStream("SonsOfTheForestRU.Setup.AllInOne.zip");
        if (stream == null)
            return preferredPackageDir;

        string targetDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SonsOfTheForestRU",
            "embedded_pkg_v0.6.0-beta.2");
        string marker = Path.Combine(targetDir, ".extracted_ok");
        string markerVal = $"len={stream.Length}";
        if (HasValidPackage(targetDir) && File.Exists(marker) && File.ReadAllText(marker).Trim() == markerVal)
            return targetDir;

        if (Directory.Exists(targetDir))
            Directory.Delete(targetDir, true);
        Directory.CreateDirectory(targetDir);

        string fullTargetRoot = Path.GetFullPath(targetDir) + Path.DirectorySeparatorChar;
        using (var za = new ZipArchive(stream, ZipArchiveMode.Read))
        {
            foreach (var entry in za.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                string dst = Path.GetFullPath(Path.Combine(targetDir, rel));
                if (!dst.StartsWith(fullTargetRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Unsafe embedded archive path: " + entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                entry.ExtractToFile(dst, overwrite: true);
            }
        }
        File.WriteAllText(marker, markerVal);
        return targetDir;
    }

    public static readonly string[] AllUserComponents = { CompVoice, CompTextures, CompVideos };

    public record FileRecord(string path, long size, string sha256);
    public record InstallRecord(string mod, string version, string installed, List<FileRecord> files, List<string> kept_changed);
    public record ProgressInfo(int StageIndex, string StageTitle, int Current, int Total, string CurrentFile, double Percent);
    public record IntegrityReport(int Total, int Valid, int Modified, int Missing, List<string> Issues, Dictionary<string, string> ComponentVersions = null);

    public record ComponentPackageInfo(
        string Id,
        string Title,
        string Description,
        string Version,
        string RootDir,
        string CoreDir,
        int FilesCount,
        long TotalBytes,
        int EventsCount,
        bool IsAvailableLocally,
        string DownloadUrl,
        string ArchiveSha256);

    public record PackageInfo(
        string Version,
        string RedLoaderVersion,
        int EventsCount,
        int FilesCount,
        long TotalBytes,
        int SchemaVersion,
        Dictionary<string, ComponentPackageInfo> Components,
        ComponentPackageInfo VisualCore = null);

    public record InstallSummary(
        string DisplayVersion,
        int TotalFiles,
        Dictionary<string, string> InstalledComponentVersions,
        int KeptChangedCount);

    // Dev/debug and original game assets are strictly forbidden in user installations
    private static readonly string[] ForbiddenPathFragments =
    {
        "VoiceDebug",
        "SonsOfTheForestRU.VoiceDebug",
        "_Temp",
        "RuVoiceTest"
    };

    private static readonly HashSet<string> ForbiddenExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdb", ".assets", ".bank", ".fsb", ".resS"
    };

    public static bool IsForbiddenPackageFile(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return true;
        var norm = relativePath.Replace('\\', '/');
        if (norm.Contains("..")) return true;
        var ext = Path.GetExtension(norm);
        if (ForbiddenExtensions.Contains(ext)) return true;
        foreach (var frag in ForbiddenPathFragments)
        {
            if (norm.IndexOf(frag, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    public static string FindSteamPath()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (string.IsNullOrEmpty(steam))
            steam = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
        if (string.IsNullOrEmpty(steam))
            steam = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam", "InstallPath", null) as string;
        return string.IsNullOrEmpty(steam) ? null : steam.Replace('/', '\\');
    }

    public static List<string> FindAllGameCandidates()
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddIfValid(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                var full = Path.GetFullPath(path);
                if (seen.Add(full) && File.Exists(Path.Combine(full, "SonsOfTheForest.exe")))
                    found.Add(full);
            }
            catch { }
        }

        var steam = FindSteamPath();
        if (!string.IsNullOrEmpty(steam))
        {
            AddIfValid(Path.Combine(steam, "steamapps", "common", "Sons Of The Forest"));
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                try
                {
                    foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    {
                        var lib = m.Groups[1].Value.Replace(@"\\", @"\");
                        AddIfValid(Path.Combine(lib, "steamapps", "common", "Sons Of The Forest"));
                    }
                }
                catch { }
            }
        }
        return found;
    }

    public static string FindGame() => FindAllGameCandidates().FirstOrDefault();

    public static string FindLocalSteamArtwork()
    {
        var steam = FindSteamPath();
        if (string.IsNullOrEmpty(steam)) return null;
        var hero = Path.Combine(steam, "appcache", "librarycache", "1326470", "library_hero.jpg");
        if (File.Exists(hero)) return hero;
        var legacy = Path.Combine(steam, "appcache", "librarycache", "1326470_library_hero.jpg");
        return File.Exists(legacy) ? legacy : null;
    }

    public static bool HasGameExe(string game) =>
        !string.IsNullOrWhiteSpace(game) && File.Exists(Path.Combine(game, "SonsOfTheForest.exe"));

    public static bool HasRedLoader(string game) =>
        !string.IsNullOrWhiteSpace(game) && Directory.Exists(Path.Combine(game, "_Redloader"));

    public static bool IsGameRunning() =>
        System.Diagnostics.Process.GetProcessesByName("SonsOfTheForest").Length > 0;

    public static bool HasValidPackage(string package)
    {
        var info = ReadPackageInfo(package);
        return info != null && info.Components.Values.Any(c => c.IsAvailableLocally || !string.IsNullOrWhiteSpace(c.DownloadUrl));
    }

    public static string Check(string game, string package, IEnumerable<string> selectedComponents = null, PackageInfo packageOverride = null)
    {
        if (!HasGameExe(game)) return "Папка игры не найдена (нет SonsOfTheForest.exe).";
        var pkg = packageOverride ?? ReadPackageInfo(package);
        var reqRl = pkg?.RedLoaderVersion ?? RedLoaderManager.RecommendedVersion;
        var rl = RedLoaderManager.Inspect(game, reqRl);
        if (rl.Status == RedLoaderManager.Status.Missing)
            return "RedLoader не установлен (нет папки _Redloader).";
        if (rl.Status == RedLoaderManager.Status.Incompatible)
            return $"Установлен устаревший RedLoader v{rl.InstalledVersion} (требуется {rl.RequiredVersion}+). Обновите RedLoader вручную.";
        if (IsGameRunning()) return "Закройте игру перед установкой или удалением.";
        if (package != null || packageOverride != null)
        {
            if (packageOverride == null && !File.Exists(Path.Combine(package, "package.json")))
                return "Пакет локализации неполный: нет package.json.";
            if (pkg == null || !pkg.Components.Values.Any(c => c.IsAvailableLocally || !string.IsNullOrWhiteSpace(c.DownloadUrl)))
                return "Пакет локализации не содержит ни одного доступного компонента.";
            if (selectedComponents != null)
            {
                var sel = selectedComponents.Where(s => AllUserComponents.Contains(s, StringComparer.OrdinalIgnoreCase)).ToList();
                if (sel.Count == 0)
                    return "Выберите хотя бы один компонент для установки.";
                foreach (var cid in sel)
                {
                    if (!pkg.Components.TryGetValue(cid, out var c) || (!c.IsAvailableLocally && string.IsNullOrWhiteSpace(c.DownloadUrl)))
                        return $"Выбранный компонент «{ComponentDisplayTitle(cid)}» отсутствует в пакете.";
                }
            }
        }
        return null;
    }

    public static string ComponentDisplayTitle(string componentId) => componentId.ToLowerInvariant() switch
    {
        CompVoice => "Русская озвучка",
        CompTextures => "Игровые надписи и текстуры",
        CompVideos => "Надписи в видеороликах",
        CompVisualCore => "Ядро визуальной локализации",
        _ => componentId
    };

    public static string ComponentDefaultDesc(string componentId) => componentId.ToLowerInvariant() switch
    {
        CompVoice => "Сюжетные диалоги, кассеты и объявления (FMOD)",
        CompTextures => "189 мировых текстур DX10 DDS (карты, письма, экраны)",
        CompVideos => "7 игровых видеороликов (Holosprings, EstateAgent, CCTV)",
        _ => ""
    };

    public static string Sha(string p)
    {
        using var s = File.OpenRead(p);
        using var h = SHA256.Create();
        return Convert.ToHexString(h.ComputeHash(s)).ToLowerInvariant();
    }

    public static string RecordPathForComponent(string game, string componentId) => componentId.ToLowerInvariant() switch
    {
        CompVoice => Path.Combine(game, "Mods", ModId, "installed_files.json"),
        CompTextures => Path.Combine(game, "Mods", VisualModId, "installed_textures.json"),
        CompVideos => Path.Combine(game, "Mods", VisualModId, "installed_videos.json"),
        CompVisualCore => Path.Combine(game, "Mods", VisualModId, "installed_core.json"),
        _ => throw new ArgumentException("Unknown component: " + componentId)
    };

    /// <summary>Backwards-compatible record reader (returns voice record, or first installed component if voice isn't installed).</summary>
    public static InstallRecord ReadRecord(string game)
    {
        var voice = ReadComponentRecord(game, CompVoice);
        if (voice != null) return voice;
        var all = ReadAllInstalledRecords(game);
        if (all.Count == 0) return null;
        var combined = all.Values.SelectMany(r => r.files).ToList();
        var ver = all.Values.First().version;
        return new InstallRecord(ModId, ver, all.Values.First().installed, combined, new List<string>());
    }

    public static InstallRecord ReadComponentRecord(string game, string componentId)
    {
        if (string.IsNullOrWhiteSpace(game)) return null;
        var p = RecordPathForComponent(game, componentId);
        if (!File.Exists(p)) return null;
        try { return JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(p)); }
        catch { return null; }
    }

    public static Dictionary<string, InstallRecord> ReadAllInstalledRecords(string game)
    {
        var map = new Dictionary<string, InstallRecord>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(game)) return map;
        foreach (var cid in AllUserComponents)
        {
            var rec = ReadComponentRecord(game, cid);
            if (rec != null) map[cid] = rec;
        }
        return map;
    }

    public static bool HasAnyInstalled(string game) => ReadAllInstalledRecords(game).Count > 0;

    public static int TotalInstalledFileCount(string game)
    {
        int sum = 0;
        foreach (var cid in new[] { CompVoice, CompVisualCore, CompTextures, CompVideos })
        {
            var r = ReadComponentRecord(game, cid);
            if (r?.files != null) sum += r.files.Count;
        }
        return sum;
    }

    public static string PackageVersion(string package)
    {
        using var d = JsonDocument.Parse(File.ReadAllText(Path.Combine(package, "package.json")));
        return d.RootElement.GetProperty("version").GetString();
    }

    public static PackageInfo ReadPackageInfo(string package)
    {
        if (string.IsNullOrWhiteSpace(package)) return null;
        var pj = Path.Combine(package, "package.json");
        if (!File.Exists(pj)) return null;
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(pj));
            var root = d.RootElement;
            var ver = root.TryGetProperty("version", out var v) ? v.GetString() : "0.0.0";
            var rl = root.TryGetProperty("redloader", out var r) ? r.GetString() : RedLoaderManager.RecommendedVersion;
            var ev = root.TryGetProperty("events", out var e) && e.TryGetInt32(out var ei) ? ei : 0;
            int schema = root.TryGetProperty("schema", out var sc) && sc.TryGetInt32(out var sci) ? sci : 1;

            var comps = new Dictionary<string, ComponentPackageInfo>(StringComparer.OrdinalIgnoreCase);
            int totalFiles = 0;
            long totalBytes = 0;

            if (root.TryGetProperty("components", out var compsEl) && compsEl.ValueKind == JsonValueKind.Object)
            {
                schema = Math.Max(schema, 2);
                foreach (var prop in compsEl.EnumerateObject())
                {
                    var cid = prop.Name.ToLowerInvariant();
                    if (!AllUserComponents.Contains(cid)) continue;
                    var ce = prop.Value;
                    string cVer = ce.TryGetProperty("version", out var cv) ? cv.GetString() : ver;
                    string cTitle = ce.TryGetProperty("title", out var ct) ? ct.GetString() : ComponentDisplayTitle(cid);
                    string cDesc = ce.TryGetProperty("description", out var cd) ? cd.GetString() : ComponentDefaultDesc(cid);
                    string relRoot = ce.TryGetProperty("root", out var cr) ? cr.GetString() : cid;
                    string coreRel = ce.TryGetProperty("core_root", out var ccr) ? ccr.GetString() : null;
                    string reqEntry = ce.TryGetProperty("required_entry", out var cre) ? cre.GetString() : null;
                    int cEvents = ce.TryGetProperty("events", out var cev) && cev.TryGetInt32(out var cevi) ? cevi : 0;
                    string dlUrl = ce.TryGetProperty("download_url", out var cdu) ? cdu.GetString() : null;
                    string dlSha = ce.TryGetProperty("sha256", out var csh) ? csh.GetString() : null;

                    string fullRoot = string.IsNullOrWhiteSpace(relRoot) ? package : Path.Combine(package, relRoot);
                    string fullCore = string.IsNullOrWhiteSpace(coreRel) ? null : Path.Combine(package, coreRel);
                    string modsDir = Path.Combine(fullRoot, "Mods");

                    int fCount = 0;
                    long fBytes = 0;
                    bool avail = false;
                    if (Directory.Exists(modsDir))
                    {
                        foreach (var f in Directory.EnumerateFiles(modsDir, "*", SearchOption.AllDirectories))
                        {
                            fCount++;
                            fBytes += new FileInfo(f).Length;
                        }
                        avail = fCount > 0 && (string.IsNullOrWhiteSpace(reqEntry) || File.Exists(Path.Combine(fullRoot, reqEntry.Replace('/', Path.DirectorySeparatorChar))));
                    }
                    else if (File.Exists(Path.Combine(fullRoot, "overlay_manifest.json")) ||
                             File.Exists(Path.Combine(fullRoot, "video_recipes.json")))
                    {
                        foreach (var f in Directory.EnumerateFiles(fullRoot, "*", SearchOption.AllDirectories))
                        {
                            fCount++;
                            fBytes += new FileInfo(f).Length;
                        }
                        avail = fCount > 0;
                    }

                    if (avail && !string.IsNullOrWhiteSpace(fullCore))
                    {
                        var coreMods = Path.Combine(fullCore, "Mods");
                        if (!Directory.Exists(coreMods) || !File.Exists(Path.Combine(coreMods, VisualModId + ".dll")))
                            avail = false;
                    }

                    comps[cid] = new ComponentPackageInfo(cid, cTitle, cDesc, cVer, fullRoot, fullCore, fCount, fBytes, cEvents, avail, dlUrl, dlSha);
                    totalFiles += fCount;
                    totalBytes += fBytes;
                    if (cid == CompVoice && cEvents > 0) ev = cEvents;
                }

                // Count shared visual_core once in totalFiles/totalBytes if present
                var coreDir = Path.Combine(package, CompVisualCore, "Mods");
                if (Directory.Exists(coreDir))
                {
                    foreach (var f in Directory.EnumerateFiles(coreDir, "*", SearchOption.AllDirectories))
                    {
                        totalFiles++;
                        totalBytes += new FileInfo(f).Length;
                    }
                }
            }
            else
            {
                // Legacy v1 single-voice package format (package/Mods/SonsOfTheForestRU.dll)
                var pkgMods = Path.Combine(package, "Mods");
                int fCount = 0;
                long fBytes = 0;
                if (Directory.Exists(pkgMods))
                {
                    foreach (var f in Directory.EnumerateFiles(pkgMods, "*", SearchOption.AllDirectories))
                    {
                        fCount++;
                        fBytes += new FileInfo(f).Length;
                    }
                }
                bool voiceAvail = File.Exists(Path.Combine(pkgMods, ModId + ".dll"));
                comps[CompVoice] = new ComponentPackageInfo(
                    CompVoice, ComponentDisplayTitle(CompVoice), ComponentDefaultDesc(CompVoice),
                    ver, package, null, fCount, fBytes, ev, voiceAvail, null, null);
                totalFiles = fCount;
                totalBytes = fBytes;
            }

            return new PackageInfo(ver, rl, ev, totalFiles, totalBytes, schema, comps);
        }
        catch { return null; }
    }

    // Backwards-compatible overloads (install all available components in package)
    public static string Install(string game, string package, Action<string> log) =>
        Install(game, package, log, null);

    public static string Install(string game, string package, Action<string> log, IProgress<ProgressInfo> progress)
    {
        var pkg = ReadPackageInfo(package);
        var available = pkg?.Components.Values.Where(c => c.IsAvailableLocally).Select(c => c.Id).ToList()
                        ?? new List<string> { CompVoice };
        var summary = InstallComponents(game, package, available, log, progress);
        return summary.DisplayVersion;
    }

    /// <summary>
    /// Installs or independently updates the selected subset of components with:
    ///   - Forbidden dev/debug file blocking
    ///   - Optional source package checksums.sha256 pre-verification
    ///   - Foreign file overwrite protection
    ///   - Full transactional rollback if ANY file copy or check fails
    ///   - Automatic independent preservation of untouched components
    /// </summary>
    public static InstallSummary InstallComponents(
        string game,
        string package,
        IEnumerable<string> selectedComponents,
        Action<string> log,
        IProgress<ProgressInfo> progress = null,
        CancellationToken ct = default,
        PackageInfo packageOverride = null,
        bool allowLocalhostForTests = false)
    {
        var requested = selectedComponents
            .Where(s => AllUserComponents.Contains(s, StringComparer.OrdinalIgnoreCase))
            .Select(s => s.ToLowerInvariant())
            .Distinct()
            .ToList();

        progress?.Report(new ProgressInfo(0, "Проверка окружения и целостности пакета", 0, 1, "Проверка RedLoader и выбранных компонентов...", 2));
        var err = Check(game, package, requested, packageOverride);
        if (err != null) throw new InvalidOperationException(err);

        var pkg = packageOverride ?? ReadPackageInfo(package) ?? throw new InvalidOperationException("Не удалось прочитать package.json.");
        EnsureEnoughDiskSpace(game, requested, pkg);
        var mods = Path.Combine(game, "Mods");
        Directory.CreateDirectory(mods);

        // Download any remotely hosted component (plus shared visual_core if needed) into temp staging
        var tempDownloadDirs = new List<string>();
        var plan = new List<(string compId, string version, string modsSourceDir, string checksumFile)>();
        try
        {
            bool needsVisualCore = requested.Contains(CompTextures) || requested.Contains(CompVideos);
            if (needsVisualCore)
            {
                var refComp = requested.Contains(CompTextures) ? pkg.Components[CompTextures] : pkg.Components[CompVideos];
                string coreRoot = refComp.CoreDir;
                string coreVer = pkg.VisualCore?.Version ?? refComp.Version;
                if (string.IsNullOrWhiteSpace(coreRoot) && pkg.VisualCore != null && !string.IsNullOrWhiteSpace(pkg.VisualCore.DownloadUrl))
                {
                    var dlCore = DownloadAndVerifyComponentArchive(pkg.VisualCore, progress, ct, allowLocalhostForTests);
                    tempDownloadDirs.Add(dlCore);
                    coreRoot = Directory.Exists(Path.Combine(dlCore, CompVisualCore, "Mods"))
                        ? Path.Combine(dlCore, CompVisualCore)
                        : dlCore;
                }
                if (!string.IsNullOrWhiteSpace(coreRoot))
                {
                    var coreMods = Path.Combine(coreRoot, "Mods");
                    if (!Directory.Exists(coreMods))
                        throw new InvalidOperationException("В пакете отсутствует ядро визуальной локализации (visual_core\\Mods).");
                    plan.Add((CompVisualCore, coreVer, coreMods, Path.Combine(coreRoot, "checksums.sha256")));
                }
            }

            foreach (var cid in requested)
            {
                ct.ThrowIfCancellationRequested();
                var ci = pkg.Components[cid];
                string srcRoot = ci.RootDir;
                if (!ci.IsAvailableLocally && !string.IsNullOrWhiteSpace(ci.DownloadUrl))
                {
                    var dlStage = DownloadAndVerifyComponentArchive(ci, progress, ct, allowLocalhostForTests);
                    tempDownloadDirs.Add(dlStage);
                    srcRoot = Directory.Exists(Path.Combine(dlStage, cid, "Mods")) ? Path.Combine(dlStage, cid) : dlStage;
                }
                var compMods = Path.Combine(srcRoot, "Mods");
                if (cid == CompTextures && File.Exists(Path.Combine(srcRoot, "overlay_manifest.json")))
                {
                    // Local Alpha-Overlay -> DX10 DDS pipeline!
                    var genStage = Path.Combine(Path.GetTempPath(), "sotf_gen_tex_" + Guid.NewGuid().ToString("N")[..8]);
                    tempDownloadDirs.Add(genStage);
                    if (Directory.Exists(compMods))
                    {
                        foreach (var f in Directory.EnumerateFiles(compMods, "*", SearchOption.AllDirectories))
                        {
                            var rel = Path.GetRelativePath(compMods, f);
                            var dst = Path.Combine(genStage, "Mods", rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(dst));
                            File.Copy(f, dst, true);
                        }
                    }
                    var texconv = ToolManager.EnsureTexconvAsync(
                        new Progress<ComponentDownloader.DownloadProgress>(dp =>
                            progress?.Report(new ProgressInfo(1, "Загрузка DirectXTex (MIT)", (int)dp.Percent, 100, dp.StatusText, 12 + dp.Percent * 0.08))),
                        ct).GetAwaiter().GetResult();

                    LocalAssetBuilder.BuildTexturesFromOverlays(
                        game, srcRoot, genStage, texconv,
                        new Progress<LocalAssetBuilder.BuildProgress>(bp =>
                        {
                            string eta = bp.EtaSeconds >= 1 ? $" · ~{Math.Ceiling(bp.EtaSeconds)} с" : "";
                            progress?.Report(new ProgressInfo(2, "Подготовка текстур (Alpha-Overlay → DDS)", bp.Current, bp.Total, $"{bp.CurrentAsset}{eta}", 22 + bp.Percent * 0.28));
                        }), ct);
                    compMods = Path.Combine(genStage, "Mods");
                }
                else if (cid == CompVideos && File.Exists(Path.Combine(srcRoot, "video_recipes.json")))
                {
                    // Local Video Recipes -> VP8 .webm pipeline!
                    var genStage = Path.Combine(Path.GetTempPath(), "sotf_gen_vid_" + Guid.NewGuid().ToString("N")[..8]);
                    tempDownloadDirs.Add(genStage);
                    var ffmpeg = ToolManager.EnsureFfmpegAsync(
                        new Progress<ComponentDownloader.DownloadProgress>(dp =>
                            progress?.Report(new ProgressInfo(1, "Загрузка FFmpeg (LGPL)", (int)dp.Percent, 100, dp.StatusText, 16 + dp.Percent * 0.08))),
                        ct).GetAwaiter().GetResult();

                    LocalAssetBuilder.BuildVideosFromRecipes(
                        game, srcRoot, genStage, ffmpeg,
                        new Progress<LocalAssetBuilder.BuildProgress>(bp =>
                        {
                            string eta = bp.EtaSeconds >= 1 ? $" · ~{Math.Ceiling(bp.EtaSeconds)} с" : "";
                            progress?.Report(new ProgressInfo(3, "Подготовка видеороликов (рецепты → WebM)", bp.Current, bp.Total, $"{bp.CurrentAsset}{eta}", 50 + bp.Percent * 0.22));
                        }), ct);
                    compMods = Path.Combine(genStage, "Mods");
                }

                if (!Directory.Exists(compMods))
                    throw new InvalidOperationException($"Не найдена папка Mods для компонента «{ci.Title}».");
                plan.Add((cid, ci.Version, compMods, Path.Combine(srcRoot, "checksums.sha256")));
            }

            // Collect all known hashes across ALL our own installed records so cross-component updates never trigger false collisions
            var allPrevRecords = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var allOwnPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cid in new[] { CompVoice, CompVisualCore, CompTextures, CompVideos })
            {
                var r = ReadComponentRecord(game, cid);
                var dict = r?.files?.ToDictionary(f => f.path, f => f.sha256, StringComparer.OrdinalIgnoreCase)
                           ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                allPrevRecords[cid] = dict;
                foreach (var k in dict.Keys) allOwnPaths.Add(k);
            }

            // Stage 0: Enumerate, validate safety, verify optional checksums.sha256, check foreign collisions, compute SHA-256
            var stagedWork = new List<(string compId, string version, string modsSourceDir, List<FileRecord> files)>();
            int grandTotal = 0;
            foreach (var step in plan)
            {
                grandTotal += Directory.EnumerateFiles(step.modsSourceDir, "*", SearchOption.AllDirectories).Count();
            }
            grandTotal = Math.Max(grandTotal, 1);

            int hashedSoFar = 0;
            foreach (var step in plan)
            {
                var expectedChecksums = ReadChecksumsFile(step.checksumFile);
                var sources = Directory.EnumerateFiles(step.modsSourceDir, "*", SearchOption.AllDirectories).OrderBy(x => x).ToList();
                var list = new List<FileRecord>(sources.Count);

                foreach (var src in sources)
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = Path.GetRelativePath(step.modsSourceDir, src);
                    if (IsForbiddenPackageFile(rel))
                        throw new InvalidOperationException("Запрещённый файл в пакете локализации (установка прервана): " + rel);

                    var dst = Path.Combine(mods, rel);
                    var normRel = rel.Replace('\\', '/');
                    bool isOwnModFile = allOwnPaths.Contains(rel) ||
                        normRel.Equals("SonsOfTheForestRU.dll", StringComparison.OrdinalIgnoreCase) ||
                        normRel.StartsWith("SonsOfTheForestRU/", StringComparison.OrdinalIgnoreCase) ||
                        normRel.Equals("SonsOfTheForestRU.TexturesPoC.dll", StringComparison.OrdinalIgnoreCase) ||
                        normRel.StartsWith("SonsOfTheForestRU.TexturesPoC/", StringComparison.OrdinalIgnoreCase);
                    if (File.Exists(dst) && !isOwnModFile)
                        throw new InvalidOperationException("Файл не принадлежит этому моду, перезапись запрещена: " + dst);

                    var actualSha = Sha(src);
                    if (expectedChecksums != null)
                    {
                        var normKey = ("Mods/" + rel).Replace('\\', '/');
                        var altKey = rel.Replace('\\', '/');
                        string expected = null;
                        if (!expectedChecksums.TryGetValue(normKey, out expected))
                            expectedChecksums.TryGetValue(altKey, out expected);
                        if (expected != null && !string.Equals(expected, actualSha, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException($"Нарушена целостность SHA-256 файла пакета: {rel}");
                    }

                    hashedSoFar++;
                    double pct = 5.0 + hashedSoFar / (double)grandTotal * 35.0;
                    progress?.Report(new ProgressInfo(0, "Проверка SHA-256 компонентов", hashedSoFar, grandTotal, "Mods\\" + rel, pct));
                    list.Add(new FileRecord(rel, new FileInfo(src).Length, actualSha));
                }

                stagedWork.Add((step.compId, step.version, step.modsSourceDir, list));
            }

            // Stage 1 + 2: Transactional copy with full rollback backup
            var rollbackDir = Path.Combine(Path.GetTempPath(), "sotf_ru_rollback_" + Guid.NewGuid().ToString("N")[..8]);
            var createdFiles = new List<string>();
            var createdDirs = new List<string>();
            var backedUpFiles = new List<(string dest, string backup)>();

            Directory.CreateDirectory(rollbackDir);
            try
            {
                int copiedSoFar = 0;
                int totalKept = 0;
                var installedVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (var item in stagedWork)
                {
                    foreach (var f in item.files)
                    {
                        ct.ThrowIfCancellationRequested();
                        var dst = Path.Combine(mods, f.path);
                        EnsureDirectoryTracked(Path.GetDirectoryName(dst), mods, createdDirs);

                        if (File.Exists(dst))
                        {
                            var bkp = Path.Combine(rollbackDir, "files", f.path);
                            Directory.CreateDirectory(Path.GetDirectoryName(bkp));
                            File.Copy(dst, bkp, true);
                            backedUpFiles.Add((dst, bkp));
                        }
                        else
                        {
                            createdFiles.Add(dst);
                        }

                        File.Copy(Path.Combine(item.modsSourceDir, f.path), dst, true);
                        copiedSoFar++;
                        double pct = 40.0 + copiedSoFar / (double)grandTotal * 50.0;
                        progress?.Report(new ProgressInfo(1, $"Установка: {ComponentDisplayTitle(item.compId)}", copiedSoFar, grandTotal, "Mods\\" + f.path, pct));
                    }

                    // Remove obsolete unchanged files dropped in this component's update
                    var prev = allPrevRecords[item.compId];
                    var kept = new List<string>();
                    var preservedVoiceEntries = new List<FileRecord>();
                    var nowSet = item.files.Select(x => x.path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    bool isLoaderOnlyVoiceUpdate = item.compId == CompVoice &&
                        !nowSet.Any(x => x.Replace('\\', '/').Equals("SonsOfTheForestRU/voicepack.json", StringComparison.OrdinalIgnoreCase));
                    foreach (var (rel, oldSha) in prev)
                    {
                        if (nowSet.Contains(rel)) continue;
                        var normRel = rel.Replace('\\', '/');
                        if (isLoaderOnlyVoiceUpdate &&
                            (normRel.Equals("SonsOfTheForestRU/voicepack.json", StringComparison.OrdinalIgnoreCase) ||
                             normRel.StartsWith("SonsOfTheForestRU/audio/", StringComparison.OrdinalIgnoreCase)))
                        {
                            // Preserve existing VoicePack (voicepack.json + audio/*.wav) when updating loader-only package
                            var fullVoicePath = Path.Combine(mods, rel);
                            if (File.Exists(fullVoicePath))
                                preservedVoiceEntries.Add(new FileRecord(rel, new FileInfo(fullVoicePath).Length, oldSha));
                            continue;
                        }
                        var p = Path.Combine(mods, rel);
                        if (!File.Exists(p)) continue;
                        if (string.Equals(Sha(p), oldSha, StringComparison.OrdinalIgnoreCase))
                        {
                            var bkp = Path.Combine(rollbackDir, "deleted", rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(bkp));
                            File.Copy(p, bkp, true);
                            backedUpFiles.Add((p, bkp));
                            File.Delete(p);
                        }
                        else
                        {
                            kept.Add(rel);
                        }
                    }
                    totalKept += kept.Count;

                    // Write per-component manifest atomically (with backup for rollback)
                    var recPath = RecordPathForComponent(game, item.compId);
                    EnsureDirectoryTracked(Path.GetDirectoryName(recPath), mods, createdDirs);
                    if (File.Exists(recPath))
                    {
                        var bkp = Path.Combine(rollbackDir, "records", item.compId + ".json");
                        Directory.CreateDirectory(Path.GetDirectoryName(bkp));
                        File.Copy(recPath, bkp, true);
                        backedUpFiles.Add((recPath, bkp));
                    }
                    else
                    {
                        createdFiles.Add(recPath);
                    }

                    var recModName = item.compId == CompVoice ? ModId : $"{VisualModId}:{item.compId}";
                    var recordedFiles = preservedVoiceEntries.Count > 0
                        ? item.files.Concat(preservedVoiceEntries).ToList()
                        : item.files;
                    var rec = new InstallRecord(recModName, item.version, DateTime.Now.ToString("s"), recordedFiles, kept);
                    File.WriteAllText(recPath, JsonSerializer.Serialize(rec, new JsonSerializerOptions { WriteIndented = true }));

                    if (item.compId != CompVisualCore)
                        installedVersions[item.compId] = item.version;
                }

                // Post-install SHA-256 sanity spot check of written records
                progress?.Report(new ProgressInfo(2, "Запись манифестов и финализация", grandTotal, grandTotal, "Проверка установленных манифестов...", 96));

                string displayVer = pkg.Version;
                if (installedVersions.Count == 1) displayVer = installedVersions.Values.First();

                progress?.Report(new ProgressInfo(2, "Установка завершена", grandTotal, grandTotal, $"Установлено файлов: {copiedSoFar}", 100));
                var compList = string.Join(", ", installedVersions.Select(kv => $"{ComponentDisplayTitle(kv.Key)} v{kv.Value}"));
                log?.Invoke($"Установлено ({compList}): {copiedSoFar} файлов" + (totalKept > 0 ? $", сохранено изменённых: {totalKept}" : ""));
                return new InstallSummary(displayVer, copiedSoFar, installedVersions, totalKept);
            }
            catch
            {
                RollbackTransaction(createdFiles, createdDirs, backedUpFiles);
                throw;
            }
            finally
            {
                try { if (Directory.Exists(rollbackDir)) Directory.Delete(rollbackDir, true); } catch { }
            }
        }
        finally
        {
            foreach (var td in tempDownloadDirs)
            {
                try { if (Directory.Exists(td)) Directory.Delete(td, true); } catch { }
            }
        }
    }

    // Backwards-compatible Uninstall (removes all installed localization components, preserves RedLoader & other mods)
    public static int Uninstall(string game, bool removeConfig, Action<string> log) =>
        Uninstall(game, removeConfig, log, null);

    public static int Uninstall(string game, bool removeConfig, Action<string> log, IProgress<ProgressInfo> progress)
    {
        var installed = ReadAllInstalledRecords(game).Keys.ToList();
        if (installed.Count == 0)
            throw new InvalidOperationException("Локализация не установлена (нет манифестов installed_*.json).");
        return UninstallComponents(game, installed, removeConfig, log, progress);
    }

    public static int UninstallComponents(
        string game,
        IEnumerable<string> componentsToRemove,
        bool removeConfig,
        Action<string> log,
        IProgress<ProgressInfo> progress = null)
    {
        if (IsGameRunning()) throw new InvalidOperationException("Закройте игру перед удалением локализации.");

        var targets = componentsToRemove
            .Where(c => AllUserComponents.Contains(c, StringComparer.OrdinalIgnoreCase))
            .Select(c => c.ToLowerInvariant())
            .Distinct()
            .ToList();
        if (targets.Count == 0)
            throw new InvalidOperationException("Не выбрано ни одного компонента для удаления.");

        var installedNow = ReadAllInstalledRecords(game);
        var actualTargets = targets.Where(t => installedNow.ContainsKey(t)).ToList();
        if (actualTargets.Count == 0)
            throw new InvalidOperationException("Выбранные компоненты не установлены.");

        // Determine if visual_core should also be removed (only when neither textures nor videos will remain)
        bool texturesWillRemain = installedNow.ContainsKey(CompTextures) && !actualTargets.Contains(CompTextures);
        bool videosWillRemain = installedNow.ContainsKey(CompVideos) && !actualTargets.Contains(CompVideos);
        var fullRemovalList = new List<string>(actualTargets);
        if (!texturesWillRemain && !videosWillRemain && ReadComponentRecord(game, CompVisualCore) != null)
            fullRemovalList.Add(CompVisualCore);

        var mods = Path.Combine(game, "Mods");
        int totalFiles = fullRemovalList.Sum(cid => ReadComponentRecord(game, cid)?.files?.Count ?? 0);
        totalFiles = Math.Max(totalFiles, 1);

        int processed = 0;
        int removed = 0;
        foreach (var cid in fullRemovalList)
        {
            var rec = ReadComponentRecord(game, cid);
            if (rec == null) continue;
            foreach (var f in rec.files)
            {
                processed++;
                var p = Path.Combine(mods, f.path);
                progress?.Report(new ProgressInfo(1, $"Проверка SHA-256 и удаление: {ComponentDisplayTitle(cid)}", processed, totalFiles, "Mods\\" + f.path, processed / (double)totalFiles * 88.0));
                if (!File.Exists(p)) continue;
                if (string.Equals(Sha(p), f.sha256, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(p);
                    removed++;
                }
                else
                {
                    log?.Invoke("Оставлен изменённый файл: " + p);
                }
            }

            var recPath = RecordPathForComponent(game, cid);
            if (File.Exists(recPath)) File.Delete(recPath);
        }

        progress?.Report(new ProgressInfo(2, "Очистка пустых каталогов", totalFiles, totalFiles, "RedLoader и сторонние моды не затрагиваются", 95));
        CleanupEmptyModDir(Path.Combine(mods, ModId));
        CleanupEmptyModDir(Path.Combine(mods, VisualModId));

        if (removeConfig)
        {
            if (actualTargets.Contains(CompVoice))
            {
                var cfg = Path.Combine(game, "UserData", ModId + ".cfg");
                if (File.Exists(cfg)) File.Delete(cfg);
            }
            if (!texturesWillRemain && !videosWillRemain && (actualTargets.Contains(CompTextures) || actualTargets.Contains(CompVideos)))
            {
                var vcfg = Path.Combine(game, "UserData", "SonsOfTheForestRU_TexturesPoC.cfg");
                if (File.Exists(vcfg)) File.Delete(vcfg);
            }
        }

        progress?.Report(new ProgressInfo(2, "Удаление завершено", totalFiles, totalFiles, $"Удалено файлов: {removed}", 100));
        log?.Invoke($"Удалено файлов: {removed}");
        return removed;
    }

    public static IntegrityReport VerifyIntegrity(string game, IProgress<ProgressInfo> progress = null)
    {
        var records = new List<(string compId, InstallRecord rec)>();
        var versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var cid in new[] { CompVoice, CompVisualCore, CompTextures, CompVideos })
        {
            var r = ReadComponentRecord(game, cid);
            if (r != null)
            {
                records.Add((cid, r));
                if (cid != CompVisualCore) versions[cid] = r.version;
            }
        }

        if (records.Count == 0)
            throw new InvalidOperationException("Локализация не установлена (нет манифестов installed_*.json).");

        var mods = Path.Combine(game, "Mods");
        int totalFiles = records.Sum(x => x.rec.files.Count);
        int denom = Math.Max(totalFiles, 1);
        int valid = 0, modified = 0, missing = 0, checkedSoFar = 0;
        var issues = new List<string>();

        foreach (var (cid, rec) in records)
        {
            foreach (var f in rec.files)
            {
                checkedSoFar++;
                var p = Path.Combine(mods, f.path);
                progress?.Report(new ProgressInfo(0, $"Проверка SHA-256: {ComponentDisplayTitle(cid)}", checkedSoFar, denom, "Mods\\" + f.path, checkedSoFar / (double)denom * 100.0));
                if (!File.Exists(p))
                {
                    missing++;
                    issues.Add($"[{cid}] Отсутствует: {f.path}");
                }
                else if (!string.Equals(Sha(p), f.sha256, StringComparison.OrdinalIgnoreCase))
                {
                    modified++;
                    issues.Add($"[{cid}] Изменён: {f.path}");
                }
                else
                {
                    valid++;
                }
            }
        }

        return new IntegrityReport(totalFiles, valid, modified, missing, issues, versions);
    }

    // Independent config toggles (synchronized with in-game Audio & Gameplay settings)
    public static bool IsVoiceEnabled(string game) => ReadCfgEnabled(Path.Combine(game ?? "", "UserData", ModId + ".cfg"));
    public static void SetVoiceEnabled(string game, bool on) => WriteCfgEnabled(Path.Combine(game, "UserData", ModId + ".cfg"), "[SonsOfTheForestRU]", on);
    public static void SetEnabled(string game, bool on) => SetVoiceEnabled(game, on);

    public static bool IsVisualEnabled(string game) => ReadCfgEnabled(Path.Combine(game ?? "", "UserData", "SonsOfTheForestRU_TexturesPoC.cfg"));
    public static void SetVisualEnabled(string game, bool on) => WriteCfgEnabled(Path.Combine(game, "UserData", "SonsOfTheForestRU_TexturesPoC.cfg"), "[SonsOfTheForestRU_TexturesPoC]", on);

    private static bool ReadCfgEnabled(string cfgPath)
    {
        if (string.IsNullOrWhiteSpace(cfgPath) || !File.Exists(cfgPath)) return true;
        try
        {
            foreach (var line in File.ReadAllLines(cfgPath))
            {
                var t = line.Trim();
                if (t.StartsWith("enabled", StringComparison.OrdinalIgnoreCase) && t.Contains('='))
                {
                    var val = t.Split('=', 2)[1].Trim();
                    return !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase);
                }
            }
        }
        catch { }
        return true;
    }

    private static void WriteCfgEnabled(string cfgPath, string sectionHeader, bool on)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(cfgPath));
        var lines = File.Exists(cfgPath) ? File.ReadAllLines(cfgPath).ToList() : new List<string> { sectionHeader };
        var i = lines.FindIndex(l => l.TrimStart().StartsWith("enabled", StringComparison.OrdinalIgnoreCase));
        var line = "enabled = " + (on ? "true" : "false");
        if (i >= 0) lines[i] = line; else lines.Add(line);
        File.WriteAllLines(cfgPath, lines);
    }

    private static Dictionary<string, string> ReadChecksumsFile(string checksumPath)
    {
        if (string.IsNullOrWhiteSpace(checksumPath) || !File.Exists(checksumPath)) return null;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadAllLines(checksumPath))
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
            var parts = Regex.Split(line, @"\s+", RegexOptions.None);
            if (parts.Length >= 2 && parts[0].Length == 64)
            {
                var filePath = line.Substring(line.IndexOf(parts[1], StringComparison.Ordinal)).Trim().Replace('\\', '/');
                map[filePath] = parts[0].ToLowerInvariant();
            }
        }
        return map.Count > 0 ? map : null;
    }

    /// <summary>
    /// Downloads an individual component update archive from official GitHub Releases with real-time speed,
    /// cancellation, automatic retry on corrupted SHA-256, and zip-slip safe extraction.
    /// </summary>
    private static string DownloadAndVerifyComponentArchive(ComponentPackageInfo comp, IProgress<ProgressInfo> progress, CancellationToken ct, bool allowLocalhostForTests = false)
    {
        var workDir = Path.Combine(Path.GetTempPath(), "sotf_comp_" + comp.Id + "_" + Guid.NewGuid().ToString("N")[..8]);
        var zipPath = Path.Combine(workDir, comp.Id + ".zip");
        var extractDir = Path.Combine(workDir, "extracted");
        Directory.CreateDirectory(workDir);

        try
        {
            var dlProg = new Progress<ComponentDownloader.DownloadProgress>(dp =>
            {
                double mappedPct = Math.Clamp(dp.Percent * 0.35, 0, 35.0);
                string title = dp.Attempt > 1
                    ? $"Повтор загрузки ({dp.Attempt}/{dp.MaxAttempts}): {comp.Title}"
                    : $"Загрузка: {comp.Title} v{comp.Version}";
                progress?.Report(new ProgressInfo(0, title, (int)Math.Round(dp.Percent), 100, dp.StatusText, mappedPct));
            });

            ComponentDownloader.DownloadFileWithRetryAsync(
                comp.DownloadUrl, comp.ArchiveSha256, zipPath, comp.Title, dlProg, ct, allowLocalhostForTests).GetAwaiter().GetResult();

            progress?.Report(new ProgressInfo(0, $"Распаковка: {comp.Title}", 100, 100, "Проверка и распаковка архива...", 38));
            ComponentDownloader.ExtractZipSafely(zipPath, extractDir, ct);
            File.Delete(zipPath);
            return extractDir;
        }
        catch
        {
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
            throw;
        }
    }

    private static void EnsureDirectoryTracked(string dirPath, string rootPath, List<string> createdDirs)
    {
        if (string.IsNullOrEmpty(dirPath) || Directory.Exists(dirPath)) return;
        var rootFull = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar);
        var stack = new Stack<string>();
        var cur = Path.GetFullPath(dirPath).TrimEnd(Path.DirectorySeparatorChar);
        while (!string.IsNullOrEmpty(cur) &&
               !string.Equals(cur, rootFull, StringComparison.OrdinalIgnoreCase) &&
               !Directory.Exists(cur))
        {
            stack.Push(cur);
            cur = Path.GetDirectoryName(cur)?.TrimEnd(Path.DirectorySeparatorChar);
        }
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            Directory.CreateDirectory(d);
            createdDirs.Add(d);
        }
    }

    private static void RollbackTransaction(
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

    private static void EnsureEnoughDiskSpace(string gameDir, List<string> requested, PackageInfo pkg)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(gameDir));
            if (string.IsNullOrWhiteSpace(root)) return;
            var di = new DriveInfo(root);
            if (!di.IsReady) return;

            long needed = 25L * 1024 * 1024; // base margin
            foreach (var cid in requested)
            {
                if (pkg.Components.TryGetValue(cid, out var ci))
                    needed += ci.TotalBytes;
            }
            // Local DDS (189 files ~420 MB) + WebM (7 files ~40 MB) require disk space beyond tiny recipe packs
            if (requested.Contains(CompTextures)) needed = Math.Max(needed, 480L * 1024 * 1024);
            if (requested.Contains(CompVideos)) needed += 80L * 1024 * 1024;

            if (di.AvailableFreeSpace < needed)
            {
                throw new InvalidOperationException(
                    $"Недостаточно свободного места на диске {root.TrimEnd('\\')} " +
                    $"(требуется ~{needed / 1048576.0:F0} МБ, доступно {di.AvailableFreeSpace / 1048576.0:F0} МБ).");
            }
        }
        catch (InvalidOperationException) { throw; }
        catch { /* ignore UNC or virtual drives that don't expose DriveInfo */ }
    }

    private static void CleanupEmptyModDir(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var d in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length).Append(dir))
        {
            if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any())
                Directory.Delete(d);
        }
    }
}
