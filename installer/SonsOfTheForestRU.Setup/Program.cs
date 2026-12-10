using System.IO;

namespace SonsOfTheForestRU.Setup;

internal static class Program
{
    /// <summary>
    /// GUI by default (optional: --game dir, --package dir, --background image, --screen view, --shot file, --redloader-zip file).
    /// Console mode for automated tests / advanced users:
    ///   SonsOfTheForestRU_Setup.exe --install           --game "D:\...\Sons Of The Forest" [--package dir] [--components voice,textures,videos] [--install-redloader] [--redloader-zip zip]
    ///   SonsOfTheForestRU_Setup.exe --install-redloader --game "D:\...\Sons Of The Forest" [--redloader-zip zip] [--redloader-sha256 hex]
    ///   SonsOfTheForestRU_Setup.exe --uninstall         --game "..." [--components voice,textures,videos] [--remove-config]
    ///   SonsOfTheForestRU_Setup.exe --verify            --game "..."
    /// Exit code 0 = success, 1 = error.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        string Arg(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        var game = Arg("--game");
        var package = Installer.ResolveEffectivePackageDir(Arg("--package") ?? Path.Combine(AppContext.BaseDirectory, "package"));
        var rlZip = Arg("--redloader-zip");
        var rlSha = Arg("--redloader-sha256");
        var compArg = Arg("--components");

        List<string> ParseComponents(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, "all", StringComparison.OrdinalIgnoreCase))
                return null;
            return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                      .Select(s => s.ToLowerInvariant())
                      .Distinct()
                      .ToList();
        }

        bool cliInstall = args.Contains("--install");
        bool cliInstallRl = args.Contains("--install-redloader");
        bool cliUninstall = args.Contains("--uninstall");
        bool cliVerify = args.Contains("--verify");
        bool cliCheckUpdates = args.Contains("--check-updates");
        bool cliDownloadTest = args.Contains("--download-file");
        bool cliBuildTex = args.Contains("--build-textures");
        bool cliBuildVid = args.Contains("--build-videos");
        bool cliSelfTestHdrp = args.Contains("--self-test-hdrp");

        if (cliInstall || cliInstallRl || cliUninstall || cliVerify || cliCheckUpdates || cliDownloadTest || cliBuildTex || cliBuildVid || cliSelfTestHdrp)
        {
            game ??= Installer.FindGame();
            try
            {
                if (cliInstallRl)
                {
                    var reqRl = Installer.ReadPackageInfo(package)?.RedLoaderVersion ?? RedLoaderManager.RecommendedVersion;
                    var res = RedLoaderManager.InstallAsync(
                        game,
                        reqRl,
                        new Progress<RedLoaderManager.ProgressInfo>(p => Console.WriteLine($"[{p.Percent:F0}%] {p.StageTitle}: {p.DetailText}")),
                        CancellationToken.None,
                        localArchiveOverride: rlZip,
                        expectedSha256Override: rlSha).GetAwaiter().GetResult();
                    Console.WriteLine($"RedLoader установлен: {res.Summary}");
                }

                if (cliInstall)
                {
                    var selected = ParseComponents(compArg);
                    string manifestUrl = null;
                    bool allowLocal = false;
#if DEBUG || ALLOW_TEST_FLAGS
                    manifestUrl = Arg("--manifest-url");
                    allowLocal = args.Contains("--allow-localhost");
#else
                    if (args.Contains("--manifest-url") || args.Contains("--allow-localhost"))
                        throw new InvalidOperationException("Тестовые флаги (--manifest-url, --allow-localhost) отключены в публичной сборке.");
#endif
                    if (Installer.HasValidPackage(package))
                    {
                        if (selected != null)
                            Installer.InstallComponents(game, package, selected, Console.WriteLine);
                        else
                            Installer.Install(game, package, Console.WriteLine);
                    }
                    else
                    {
                        var upd = UpdateChecker.CheckAsync(game, CancellationToken.None, true, manifestUrl, allowLocal).GetAwaiter().GetResult();
                        var onlinePkg = upd.OnlinePackage ?? throw new InvalidOperationException(upd.Message);
                        var toInstall = selected ?? onlinePkg.Components.Values
                            .Where(c => !string.IsNullOrWhiteSpace(c.DownloadUrl))
                            .Select(c => c.Id)
                            .ToList();
                        Installer.InstallComponents(game, null, toInstall, Console.WriteLine, null, CancellationToken.None, onlinePkg, allowLocal);
                    }
                }
                else if (cliUninstall)
                {
                    var selected = ParseComponents(compArg);
                    if (selected != null)
                        Installer.UninstallComponents(game, selected, args.Contains("--remove-config"), Console.WriteLine);
                    else
                        Installer.Uninstall(game, args.Contains("--remove-config"), Console.WriteLine);
                }
                else if (cliVerify)
                {
                    var rep = Installer.VerifyIntegrity(game);
                    Console.WriteLine($"Проверено: {rep.Total}, исправно: {rep.Valid}, изменено: {rep.Modified}, отсутствует: {rep.Missing}");
                    if (rep.Missing > 0 || rep.Modified > 0) return 1;
                }
                else if (cliCheckUpdates)
                {
                    string manifestUrl = null;
                    bool allowLocal = false;
#if DEBUG || ALLOW_TEST_FLAGS
                    manifestUrl = Arg("--manifest-url");
                    allowLocal = args.Contains("--allow-localhost");
#else
                    if (args.Contains("--manifest-url") || args.Contains("--allow-localhost"))
                        throw new InvalidOperationException("Тестовые флаги (--manifest-url, --allow-localhost) отключены в публичной сборке.");
#endif
                    var upd = UpdateChecker.CheckAsync(game, CancellationToken.None, true, manifestUrl, allowLocal).GetAwaiter().GetResult();
                    Console.WriteLine($"[{upd.Status}] {upd.Message}");
                    foreach (var c in upd.Components)
                        Console.WriteLine($"  - {c.ComponentId}: installed={c.InstalledVersion ?? "none"}, remote={c.RemoteVersion}, update={c.UpdateAvailable}, hasUrl={c.HasDownloadableAsset}");
                }
                else if (cliDownloadTest)
                {
#if DEBUG || ALLOW_TEST_FLAGS
                    var url = Arg("--url") ?? throw new ArgumentException("Missing --url");
                    var outPath = Arg("--out") ?? throw new ArgumentException("Missing --out");
                    var expSha = Arg("--sha256");
                    bool allowLocal = args.Contains("--allow-localhost");
                    var dp = new Progress<ComponentDownloader.DownloadProgress>(p =>
                        Console.WriteLine($"[{p.Percent:F0}% | attempt {p.Attempt}/{p.MaxAttempts}] {p.StatusText}"));
                    var sha = ComponentDownloader.DownloadFileWithRetryAsync(
                        url, expSha, outPath, Path.GetFileName(outPath), dp, CancellationToken.None, allowLocal).GetAwaiter().GetResult();
                    Console.WriteLine($"DOWNLOAD_OK sha256={sha}");
#else
                    throw new InvalidOperationException("Тестовый флаг --download-test отключён в публичной сборке.");
#endif
                }
                else if (cliBuildTex)
                {
                    var ovDir = Arg("--overlays") ?? throw new ArgumentException("Missing --overlays");
                    var outRoot = Arg("--out") ?? throw new ArgumentException("Missing --out");
                    var tcOverride = Arg("--texconv");
                    var cacheDir = Arg("--cache");
                    var tc = ToolManager.EnsureTexconvAsync(null, CancellationToken.None, tcOverride).GetAwaiter().GetResult();
                    var sum = LocalAssetBuilder.BuildTexturesFromOverlays(
                        game, ovDir, outRoot, tc,
                        new Progress<LocalAssetBuilder.BuildProgress>(bp =>
                        {
                            if (bp.Current % 25 == 0 || bp.Current == bp.Total)
                                Console.WriteLine($"[{bp.Percent:F0}%] {bp.Current}/{bp.Total} (cache={bp.CacheHits}, gen={bp.Generated}) {bp.CurrentAsset}");
                        }), CancellationToken.None, cacheDir);
                    Console.WriteLine($"BUILD_TEXTURES_OK total={sum.Total} cache={sum.CacheHits} gen={sum.Generated} warnings={sum.CompatibilityWarnings} sec={sum.ElapsedSeconds:F1}");
                }
                else if (cliBuildVid)
                {
                    var recDir = Arg("--recipes") ?? throw new ArgumentException("Missing --recipes");
                    var outRoot = Arg("--out") ?? throw new ArgumentException("Missing --out");
                    var ffOverride = Arg("--ffmpeg");
                    var cacheDir = Arg("--cache");
                    var ff = ToolManager.EnsureFfmpegAsync(null, CancellationToken.None, ffOverride).GetAwaiter().GetResult();
                    var sum = LocalAssetBuilder.BuildVideosFromRecipes(
                        game, recDir, outRoot, ff,
                        new Progress<LocalAssetBuilder.BuildProgress>(bp =>
                            Console.WriteLine($"[{bp.Percent:F0}%] {bp.Current}/{bp.Total} (cache={bp.CacheHits}, gen={bp.Generated}) {bp.CurrentAsset}")),
                        CancellationToken.None, cacheDir);
                    Console.WriteLine($"BUILD_VIDEOS_OK total={sum.Total} cache={sum.CacheHits} gen={sum.Generated} warnings={sum.CompatibilityWarnings} sec={sum.ElapsedSeconds:F1}");
                }
                else if (cliSelfTestHdrp)
                {
                    LocalAssetBuilder.RunHdrpAlphaZeroSelfTest();
                    Console.WriteLine($"HDRP_A0_SELF_TEST_OK cache_ver={LocalAssetBuilder.TextureGeneratorVersion}/{LocalAssetBuilder.VideoGeneratorVersion}");
                }
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("ERROR: " + e.Message);
                if (args.Contains("--verbose")) Console.Error.WriteLine(e.ToString());
                return 1;
            }
        }

        var app = new System.Windows.Application
        {
            ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose
        };

        var screen = Arg("--screen");
        var shot = Arg("--shot");
        double? dpiScale = double.TryParse(Arg("--dpi"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

        // Direct preview capture of the separate RedLoader modal window
        if (!string.IsNullOrEmpty(screen) && screen.StartsWith("redloader-", StringComparison.OrdinalIgnoreCase))
        {
            var mode = screen["redloader-".Length..];
            var rlWin = new RedLoaderWindow(game ?? "", RedLoaderManager.RecommendedVersion, rlZip, previewMode: mode);
            if (!string.IsNullOrEmpty(shot))
                rlWin.CaptureAndClose(shot, dpiScale);
            app.Run(rlWin);
            return 0;
        }

        var win = new MainWindow(game, package, Arg("--background"), screen, rlZip);
        if (!string.IsNullOrEmpty(shot))
            win.CaptureAndClose(shot, dpiScale);

        app.Run(win);
        return 0;
    }
}
