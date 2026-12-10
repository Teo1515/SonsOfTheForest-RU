using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;

namespace SonsOfTheForestRU.Setup;

/// <summary>
/// Pure C# local asset generator (zero Python required on user PC):
///   1. Reads original Texture2D & VideoClip assets strictly READ-ONLY from the user's Steam SonsOfTheForest_Data via AssetsTools.NET (MIT).
///   2. Composites bit-exact Alpha-Overlays (both standard RGBA and HDRP A=0 masked_rgba) onto decoded textures and compiles DX10 DDS via texconv.exe (MIT).
///   3. Applies transparent PNG caption plates onto extracted VideoClips via FFmpeg LGPL with exact FPS, frame count, duration, and audio=0 for FMOD sync.
///   4. Caches every generated DDS & WebM in %LocalAppData%\SonsOfTheForestRU\cache\ keyed by (origHash, recipeHash) for instant resume & incremental updates!
/// </summary>
public static class LocalAssetBuilder
{
    /// <summary>
    /// Bump whenever the texture or video generation pipeline changes (e.g. HDRP A=0 fix, inpainting algorithm)
    /// so existing user caches automatically invalidate and regenerate clean assets on update.
    /// </summary>
    public const string TextureGeneratorVersion = "tgen3";
    public const string VideoGeneratorVersion = "vgen2";

    public record BuildProgress(
        int Current,
        int Total,
        int CacheHits,
        int Generated,
        string CurrentAsset,
        double Percent,
        double EtaSeconds);

    public record BuildSummary(
        int Total,
        int CacheHits,
        int Generated,
        int CompatibilityWarnings,
        double ElapsedSeconds,
        List<string> OutputRelativeFiles);

    private sealed class OverlayItem
    {
        public string textureName { get; set; }
        public string unitySource { get; set; }
        public string outputFile { get; set; }
        public string ddsFormat { get; set; }
        public bool srgb { get; set; }
        public int mips { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public string origRgbaSha256 { get; set; }
        public string mode { get; set; }
        public int[] box { get; set; }
        public string overlayFile { get; set; }
        public string maskFile { get; set; }
        public string recipeSha256 { get; set; }
    }

    private sealed class OverlayManifest
    {
        public int schema { get; set; }
        public string version { get; set; }
        public int totalTextures { get; set; }
        public List<OverlayItem> items { get; set; }
    }

    private sealed class VideoSegment
    {
        public int startFrame { get; set; }
        public int endFrame { get; set; }
        public int[] delogo { get; set; }
        public string plate { get; set; }
        public string mask { get; set; }
    }

    private sealed class VideoRecipe
    {
        public string name { get; set; }
        public string unitySource { get; set; }
        public int width { get; set; }
        public int height { get; set; }
        public int frames { get; set; }
        public int fpsNum { get; set; }
        public int fpsDen { get; set; }
        public int bitrateK { get; set; }
        public string origSha256 { get; set; }
        public string recipeSha256 { get; set; }
        public List<VideoSegment> segments { get; set; }
    }

    private sealed class VideoRecipesManifest
    {
        public int schema { get; set; }
        public string version { get; set; }
        public int totalVideos { get; set; }
        public List<VideoRecipe> videos { get; set; }
    }

    private static AssetsManager CreateAssetsManager()
    {
        var am = new AssetsManager();
        using var tpk = Assembly.GetExecutingAssembly().GetManifestResourceStream("SonsOfTheForestRU.Setup.classdata.tpk");
        if (tpk != null)
        {
            var ms = new MemoryStream();
            tpk.CopyTo(ms);
            ms.Position = 0;
            am.LoadClassPackage(ms);
        }
        return am;
    }

    /// <summary>
    /// Builds all 189 DX10 DDS textures locally from Steam game assets + Alpha-Overlay pack into outputModsRoot\Mods\SonsOfTheForestRU.TexturesPoC\textures\...
    /// </summary>
    public static BuildSummary BuildTexturesFromOverlays(
        string gameDir,
        string overlayPackDir,
        string outputModsRoot,
        string texconvPath,
        IProgress<BuildProgress> progress,
        CancellationToken ct,
        string cacheDirOverride = null)
    {
        var sw = Stopwatch.StartNew();
        var gameData = Path.Combine(gameDir, "SonsOfTheForest_Data");
        if (!Directory.Exists(gameData))
            throw new DirectoryNotFoundException("Не найдена папка данных игры: " + gameData);

        var manifestPath = Path.Combine(overlayPackDir, "overlay_manifest.json");
        var manifest = JsonSerializer.Deserialize<OverlayManifest>(File.ReadAllText(manifestPath))
                       ?? throw new InvalidDataException("Не удалось прочитать overlay_manifest.json");

        var cacheDir = cacheDirOverride ?? Path.Combine(ToolManager.CacheRoot, "textures");
        Directory.CreateDirectory(cacheDir);

        var workDir = Path.Combine(Path.GetTempPath(), "sotf_texbuild_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);

        int total = manifest.items.Count;
        int done = 0, cacheHits = 0, generated = 0, compatWarnings = 0;
        var outFiles = new List<string>(total);

        // Group by unitySource so each .assets/.bundle is opened ONLY ONCE
        var bySource = manifest.items.GroupBy(i => i.unitySource, StringComparer.OrdinalIgnoreCase).ToList();

        var am = CreateAssetsManager();
        try
        {
            foreach (var group in bySource)
            {
                ct.ThrowIfCancellationRequested();

                // Fast-path: check if ALL textures in this unitySource are already cached (skips opening bundle completely!)
                var pending = new List<OverlayItem>();
                foreach (var item in group)
                {
                    var cached = TryFindCachedTexture(cacheDir, item);
                    if (cached != null)
                    {
                        CopyOutputTexture(cached, outputModsRoot, item.outputFile);
                        outFiles.Add(item.outputFile);
                        done++;
                        cacheHits++;
                        ReportProgress(progress, done, total, cacheHits, generated, item.textureName + " (кеш)", sw);
                    }
                    else
                    {
                        pending.Add(item);
                    }
                }
                if (pending.Count == 0) continue;

                var srcFull = Path.Combine(gameData, group.Key.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(srcFull))
                    throw new FileNotFoundException($"Не найден файл ресурсов игры (проверьте целостность Steam): {group.Key}");

                var wanted = pending.ToDictionary(x => x.textureName, StringComparer.Ordinal);
                AssetsFileInstance afileInst = null;
                BundleFileInstance bunInst = null;

                try
                {
                    if (srcFull.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
                    {
                        bunInst = am.LoadBundleFile(srcFull, unpackIfPacked: true);
                        var assetsToScan = new List<AssetsFileInstance>();
                        for (int bi = 0; bi < bunInst.file.BlockAndDirInfo.DirectoryInfos.Count; bi++)
                        {
                            var info = bunInst.file.BlockAndDirInfo.DirectoryInfos[bi];
                            if (info.Name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) ||
                                info.Name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase))
                                continue;
                            try
                            {
                                var af = am.LoadAssetsFileFromBundle(bunInst, bi, loadDeps: false);
                                if (af != null) assetsToScan.Add(af);
                            }
                            catch { }
                        }

                        foreach (var af in assetsToScan)
                        {
                            if (wanted.Count == 0) break;
                            if (am.ClassDatabase == null && !string.IsNullOrEmpty(af.file?.Metadata?.UnityVersion))
                            {
                                try { am.LoadClassDatabaseFromPackage(af.file.Metadata.UnityVersion); } catch { }
                            }
                            ProcessAssetsFileTextures(am, af, bunInst, wanted, overlayPackDir, workDir, cacheDir, outputModsRoot, texconvPath,
                                ref done, total, ref cacheHits, ref generated, ref compatWarnings, outFiles, progress, sw, ct);
                        }
                    }
                    else
                    {
                        afileInst = am.LoadAssetsFile(srcFull, loadDeps: false);
                        am.LoadClassDatabaseFromPackage(afileInst.file.Metadata.UnityVersion);
                        ProcessAssetsFileTextures(am, afileInst, null, wanted, overlayPackDir, workDir, cacheDir, outputModsRoot, texconvPath,
                            ref done, total, ref cacheHits, ref generated, ref compatWarnings, outFiles, progress, sw, ct);
                    }

                    if (wanted.Count > 0)
                        throw new InvalidOperationException($"В {group.Key} не найдены текстуры: {string.Join(", ", wanted.Keys.Take(5))}");
                }
                finally
                {
                    am.UnloadAll(false);
                }
            }

            return new BuildSummary(total, cacheHits, generated, compatWarnings, sw.Elapsed.TotalSeconds, outFiles);
        }
        finally
        {
            am.UnloadAll(true);
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
        }
    }

    private static void ProcessAssetsFileTextures(
        AssetsManager am,
        AssetsFileInstance af,
        BundleFileInstance bunInst,
        Dictionary<string, OverlayItem> wanted,
        string overlayPackDir,
        string workDir,
        string cacheDir,
        string outputModsRoot,
        string texconvPath,
        ref int done,
        int total,
        ref int cacheHits,
        ref int generated,
        ref int compatWarnings,
        List<string> outFiles,
        IProgress<BuildProgress> progress,
        Stopwatch sw,
        CancellationToken ct)
    {
        foreach (var info in af.file.GetAssetsOfType(AssetClassID.Texture2D))
        {
            if (wanted.Count == 0) break;
            ct.ThrowIfCancellationRequested();

            AssetTypeValueField baseField;
            try { baseField = am.GetBaseField(af, info); }
            catch { continue; }

            var name = baseField["m_Name"].AsString;
            if (string.IsNullOrEmpty(name) || !wanted.TryGetValue(name, out var item))
                continue;

            wanted.Remove(name);

            var texFile = TextureFile.ReadTextureFile(baseField);
            byte[] encData = null;
            if (bunInst != null)
            {
                texFile.FillPictureDataFromBundle(bunInst);
                encData = texFile.pictureData;
            }
            if (encData == null || encData.Length == 0)
                encData = texFile.FillPictureData(af);
            byte[] bgra = (encData != null && encData.Length > 0) ? texFile.DecodeTextureRaw(encData, useBgra: true) : null;
            if (bgra == null || bgra.Length == 0)
                throw new InvalidOperationException($"Не удалось декодировать текстуру игры: {name}");

            int w = texFile.m_Width;
            int h = texFile.m_Height;
            if (w != item.width || h != item.height)
                compatWarnings++;

            // AssetsTools.NET.Texture returns BGRA bottom-to-top; convert to top-to-bottom RGBA matching PIL!
            byte[] rgba = ConvertBgraBottomUpToRgbaTopDown(bgra, w, h);
            if (w != item.width || h != item.height)
            {
                rgba = ResizeRgbaBicubic(rgba, w, h, item.width, item.height);
                w = item.width;
                h = item.height;
            }
            string origHash = Sha256Bytes(rgba);
            if (!string.IsNullOrEmpty(item.origRgbaSha256) &&
                !string.Equals(origHash, item.origRgbaSha256, StringComparison.OrdinalIgnoreCase))
            {
                compatWarnings++;
            }

            // Composite Alpha-Overlay onto rgba in-place (supports both standard rgba & HDRP masked_rgba!)
            ApplyOverlayInPlace(rgba, w, h, overlayPackDir, item);

            // Save composited straight-alpha 32-bit TGA (ZERO GDI+ premultiplication — preserves RGB at A=0 for HDRP!)
            var tmpTga = Path.Combine(workDir, name + ".tga");
            SaveRgbaAsTga(rgba, w, h, tmpTga);

            var tmpDdsDir = Path.Combine(workDir, "dds_out");
            Directory.CreateDirectory(tmpDdsDir);
            var tmpDds = Path.Combine(tmpDdsDir, name + ".dds");
            if (File.Exists(tmpDds)) File.Delete(tmpDds);

            RunTexconv(texconvPath, tmpTga, tmpDdsDir, item.ddsFormat, item.mips == 1 ? 1 : 0, ct);
            ValidateDx10Dds(tmpDds, w, h);

            // Save to persistent cache keyed by (textureName, recipeSha256)
            var cachePath = GetTextureCachePath(cacheDir, item);
            File.Copy(tmpDds, cachePath, true);
            CopyOutputTexture(tmpDds, outputModsRoot, item.outputFile);

            try { File.Delete(tmpTga); File.Delete(tmpDds); } catch { }

            outFiles.Add(item.outputFile);
            done++;
            generated++;
            ReportProgress(progress, done, total, cacheHits, generated, name, sw);
        }
    }

    /// <summary>
    /// Channel-independent Catmull-Rom bicubic resampler (R, G, B, A interpolated strictly independently).
    /// NEVER premultiplies RGB by Alpha — preserves full RGB color data in HDRP A=0 textures!
    /// </summary>
    private static byte[] ResizeRgbaBicubic(byte[] srcRgba, int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW == dstW && srcH == dstH) return srcRgba;

        static float CubicWeight(float x)
        {
            x = MathF.Abs(x);
            if (x < 1f) return (1.5f * x - 2.5f) * x * x + 1f;
            if (x < 2f) return ((-0.5f * x + 2.5f) * x - 4f) * x + 2f;
            return 0f;
        }

        // Separable 2-pass bicubic (horizontal -> vertical) for speed & exactness
        var horiz = new float[srcH * dstW * 4];
        float scaleX = (float)srcW / dstW;
        for (int dx = 0; dx < dstW; dx++)
        {
            float sx = (dx + 0.5f) * scaleX - 0.5f;
            int ix = (int)MathF.Floor(sx);
            float fx = sx - ix;
            int x0 = Math.Clamp(ix - 1, 0, srcW - 1);
            int x1 = Math.Clamp(ix + 0, 0, srcW - 1);
            int x2 = Math.Clamp(ix + 1, 0, srcW - 1);
            int x3 = Math.Clamp(ix + 2, 0, srcW - 1);
            float w0 = CubicWeight(fx + 1f);
            float w1 = CubicWeight(fx);
            float w2 = CubicWeight(1f - fx);
            float w3 = CubicWeight(2f - fx);
            float wSum = w0 + w1 + w2 + w3;
            w0 /= wSum; w1 /= wSum; w2 /= wSum; w3 /= wSum;

            for (int y = 0; y < srcH; y++)
            {
                int rowSrc = y * srcW * 4;
                int di = (y * dstW + dx) * 4;
                int i0 = rowSrc + x0 * 4, i1 = rowSrc + x1 * 4, i2 = rowSrc + x2 * 4, i3 = rowSrc + x3 * 4;
                for (int c = 0; c < 4; c++)
                    horiz[di + c] = srcRgba[i0 + c] * w0 + srcRgba[i1 + c] * w1 + srcRgba[i2 + c] * w2 + srcRgba[i3 + c] * w3;
            }
        }

        var dst = new byte[dstW * dstH * 4];
        float scaleY = (float)srcH / dstH;
        for (int dy = 0; dy < dstH; dy++)
        {
            float sy = (dy + 0.5f) * scaleY - 0.5f;
            int iy = (int)MathF.Floor(sy);
            float fy = sy - iy;
            int y0 = Math.Clamp(iy - 1, 0, srcH - 1);
            int y1 = Math.Clamp(iy + 0, 0, srcH - 1);
            int y2 = Math.Clamp(iy + 1, 0, srcH - 1);
            int y3 = Math.Clamp(iy + 2, 0, srcH - 1);
            float w0 = CubicWeight(fy + 1f);
            float w1 = CubicWeight(fy);
            float w2 = CubicWeight(1f - fy);
            float w3 = CubicWeight(2f - fy);
            float wSum = w0 + w1 + w2 + w3;
            w0 /= wSum; w1 /= wSum; w2 /= wSum; w3 /= wSum;

            int r0 = y0 * dstW * 4, r1 = y1 * dstW * 4, r2 = y2 * dstW * 4, r3 = y3 * dstW * 4;
            int dstRow = dy * dstW * 4;
            int rowLen = dstW * 4;
            for (int i = 0; i < rowLen; i++)
            {
                float v = horiz[r0 + i] * w0 + horiz[r1 + i] * w1 + horiz[r2 + i] * w2 + horiz[r3 + i] * w3;
                dst[dstRow + i] = (byte)Math.Clamp((int)MathF.Round(v), 0, 255);
            }
        }
        return dst;
    }

    private static byte[] ConvertBgraBottomUpToRgbaTopDown(byte[] bgra, int w, int h)
    {
        var rgba = new byte[w * h * 4];
        int stride = w * 4;
        for (int y = 0; y < h; y++)
        {
            int srcRow = (h - 1 - y) * stride;
            int dstRow = y * stride;
            for (int x = 0; x < stride; x += 4)
            {
                rgba[dstRow + x + 0] = bgra[srcRow + x + 2]; // R
                rgba[dstRow + x + 1] = bgra[srcRow + x + 1]; // G
                rgba[dstRow + x + 2] = bgra[srcRow + x + 0]; // B
                rgba[dstRow + x + 3] = bgra[srcRow + x + 3]; // A
            }
        }
        return rgba;
    }

    private static void ApplyOverlayInPlace(byte[] dstRgba, int dstW, int dstH, string packDir, OverlayItem item)
    {
        int x0 = item.box[0], y0 = item.box[1], x1 = item.box[2], y1 = item.box[3];
        int cw = x1 - x0, ch = y1 - y0;
        var ovPath = Path.Combine(packDir, item.overlayFile.Replace('/', Path.DirectorySeparatorChar));
        byte[] ovRgba = LoadPngAsRgba(ovPath, out int ow, out int oh);
        if (ow != cw || oh != ch)
            throw new InvalidDataException($"Несовпадение размера overlay для {item.textureName}: {ow}x{oh} != {cw}x{ch}");

        byte[] maskBytes = null;
        if (string.Equals(item.mode, "masked_rgba", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(item.maskFile))
        {
            var mPath = Path.Combine(packDir, item.maskFile.Replace('/', Path.DirectorySeparatorChar));
            maskBytes = LoadPngAsRgba(mPath, out _, out _);
        }

        for (int y = 0; y < ch; y++)
        {
            int dy = y0 + y;
            if (dy < 0 || dy >= dstH) continue;
            for (int x = 0; x < cw; x++)
            {
                int dx = x0 + x;
                if (dx < 0 || dx >= dstW) continue;
                int oi = (y * cw + x) * 4;
                bool apply = maskBytes != null ? maskBytes[oi] > 127 : ovRgba[oi + 3] > 0;
                if (!apply) continue;
                int di = (dy * dstW + dx) * 4;
                dstRgba[di + 0] = ovRgba[oi + 0];
                dstRgba[di + 1] = ovRgba[oi + 1];
                dstRgba[di + 2] = ovRgba[oi + 2];
                dstRgba[di + 3] = ovRgba[oi + 3];
            }
        }
    }

    /// <summary>
    /// Decodes a PNG file directly to straight-alpha RGBA bytes via WPF WIC PngBitmapDecoder
    /// (BitmapCreateOptions.PreservePixelFormat) — ZERO GDI+ premultiplication, preserving exact RGB even where A=0!
    /// </summary>
    private static byte[] LoadPngAsRgba(string path, out int w, out int h)
    {
        using var fs = File.OpenRead(path);
        var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(
            fs,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        System.Windows.Media.Imaging.BitmapSource frame = decoder.Frames[0];
        w = frame.PixelWidth;
        h = frame.PixelHeight;

        if (frame.Format != System.Windows.Media.PixelFormats.Bgra32)
            frame = new System.Windows.Media.Imaging.FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);

        int stride = w * 4;
        var bgra = new byte[stride * h];
        frame.CopyPixels(bgra, stride, 0);
        var rgba = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            rgba[i + 0] = bgra[i + 2];
            rgba[i + 1] = bgra[i + 1];
            rgba[i + 2] = bgra[i + 0];
            rgba[i + 3] = bgra[i + 3];
        }
        return rgba;
    }

    /// <summary>
    /// Writes uncompressed 32-bit straight-alpha TGA (top-left origin, 8-bit alpha) directly from RGBA bytes.
    /// Completely bypasses GDI+ so RGB values at A=0 (HDRP documents/decals) are preserved 100% bit-exact for texconv.exe.
    /// </summary>
    private static void SaveRgbaAsTga(byte[] rgba, int w, int h, string path)
    {
        var header = new byte[18];
        header[2] = 2; // uncompressed true-color image
        header[12] = (byte)(w & 0xFF);
        header[13] = (byte)((w >> 8) & 0xFF);
        header[14] = (byte)(h & 0xFF);
        header[15] = (byte)((h >> 8) & 0xFF);
        header[16] = 32;   // 32 bits per pixel (BGRA)
        header[17] = 0x28; // top-left origin (bit 5) + 8 alpha bits (bits 0..3)

        var bgra = new byte[rgba.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            bgra[i + 0] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i + 0];
            bgra[i + 3] = rgba[i + 3];
        }

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 131072);
        fs.Write(header, 0, 18);
        fs.Write(bgra, 0, bgra.Length);
    }

    private static void RunTexconv(string texconvPath, string inputPng, string outDir, string ddsFormat, int mipArg, CancellationToken ct)
    {
        var fmt = string.IsNullOrWhiteSpace(ddsFormat) ? "BC7_UNORM_SRGB" : ddsFormat;
        // CRITICAL: -sepalpha ensures DirectXTex filters RGB and Alpha channels independently across ALL mipmap levels!
        // Without -sepalpha, mip 1..N zero out RGB to pitch-black wherever A=0 (breaking HDRP paper/decal textures in-game).
        string baseArgs = $"-vflip -f {fmt} -m {mipArg} -dx10 -srgbi -if FANT -sepalpha -y -o \"{outDir}\" \"{inputPng}\"";
        string gpuArgs = fmt.StartsWith("BC7", StringComparison.OrdinalIgnoreCase) ? "-gpu 0 " + baseArgs : baseArgs;

        if (!RunProcess(texconvPath, gpuArgs, ct, out var err) && gpuArgs != baseArgs)
        {
            if (!RunProcess(texconvPath, baseArgs, ct, out err))
                throw new InvalidOperationException($"texconv.exe завершился с ошибкой: {err}");
        }
    }

    private static void ValidateDx10Dds(string ddsPath, int expectedW, int expectedH)
    {
        if (!File.Exists(ddsPath)) throw new FileNotFoundException("texconv не создал DDS: " + ddsPath);
        using var fs = File.OpenRead(ddsPath);
        var hdr = new byte[148];
        if (fs.Read(hdr, 0, 148) < 148) throw new InvalidDataException("Повреждённый заголовок DDS: " + ddsPath);
        uint magic = BitConverter.ToUInt32(hdr, 0);
        uint dh = BitConverter.ToUInt32(hdr, 12);
        uint dw = BitConverter.ToUInt32(hdr, 16);
        string fourcc = Encoding.ASCII.GetString(hdr, 84, 4);
        if (magic != 0x20534444 || fourcc != "DX10" || dw != expectedW || dh != expectedH)
            throw new InvalidDataException($"Некорректный DDS ({dw}x{dh}, {fourcc}) для {Path.GetFileName(ddsPath)}");
    }

    /// <summary>
    /// Builds all 7 localized VP8 .webm videos locally from Steam VideoClips + transparent PNG caption recipes via FFmpeg (LGPL).
    /// </summary>
    public static BuildSummary BuildVideosFromRecipes(
        string gameDir,
        string recipesPackDir,
        string outputModsRoot,
        string ffmpegPath,
        IProgress<BuildProgress> progress,
        CancellationToken ct,
        string cacheDirOverride = null)
    {
        var sw = Stopwatch.StartNew();
        var gameData = Path.Combine(gameDir, "SonsOfTheForest_Data");
        var manifest = JsonSerializer.Deserialize<VideoRecipesManifest>(
            File.ReadAllText(Path.Combine(recipesPackDir, "video_recipes.json")))
            ?? throw new InvalidDataException("Не удалось прочитать video_recipes.json");

        var cacheDir = cacheDirOverride ?? Path.Combine(ToolManager.CacheRoot, "videos");
        Directory.CreateDirectory(cacheDir);
        var workDir = Path.Combine(Path.GetTempPath(), "sotf_vidbuild_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(workDir);

        int total = manifest.videos.Count;
        int done = 0, cacheHits = 0, generated = 0, compatWarnings = 0;
        var outFiles = new List<string>(total);
        var am = CreateAssetsManager();

        try
        {
            foreach (var group in manifest.videos.GroupBy(v => v.unitySource, StringComparer.OrdinalIgnoreCase))
            {
                ct.ThrowIfCancellationRequested();
                var pending = new List<VideoRecipe>();
                foreach (var vr in group)
                {
                    var relOut = $"videos/{vr.name}.webm";
                    var cached = Path.Combine(cacheDir, $"{vr.name}_{VideoGeneratorVersion}_{vr.recipeSha256[..12]}.webm");
                    if (IsValidWebmCache(cached))
                    {
                        CopyOutputTexture(cached, outputModsRoot, relOut);
                        outFiles.Add(relOut);
                        done++;
                        cacheHits++;
                        ReportProgress(progress, done, total, cacheHits, generated, vr.name + ".webm (кеш)", sw);
                    }
                    else
                    {
                        if (File.Exists(cached)) { try { File.Delete(cached); } catch { } }
                        pending.Add(vr);
                    }
                }
                if (pending.Count == 0) continue;

                var assetPath = Path.Combine(gameData, group.Key);
                if (!File.Exists(assetPath))
                    throw new FileNotFoundException("Не найден файл ресурсов игры для видео: " + group.Key);

                var wanted = pending.ToDictionary(v => v.name, StringComparer.Ordinal);
                var af = am.LoadAssetsFile(assetPath, loadDeps: false);
                am.LoadClassDatabaseFromPackage(af.file.Metadata.UnityVersion);

                foreach (var info in af.file.GetAssetsOfType(AssetClassID.VideoClip))
                {
                    if (wanted.Count == 0) break;
                    ct.ThrowIfCancellationRequested();

                    var bf = am.GetBaseField(af, info);
                    var vname = bf["m_Name"].AsString;
                    if (string.IsNullOrEmpty(vname) || !wanted.TryGetValue(vname, out var vr))
                        continue;
                    wanted.Remove(vname);

                    var extRes = bf["m_ExternalResources"];
                    string resSource = Path.GetFileName(extRes["m_Source"].AsString ?? "");
                    long resOffset = extRes["m_Offset"].AsLong;
                    long resSize = extRes["m_Size"].AsLong;
                    var resFull = Path.Combine(gameData, resSource);
                    if (!File.Exists(resFull) || resSize <= 0)
                        throw new FileNotFoundException($"Не найден .resource для видео {vname}: {resSource}");

                    var origWebm = Path.Combine(workDir, vname + "_orig.webm");
                    using (var rf = File.OpenRead(resFull))
                    using (var wf = File.Create(origWebm))
                    {
                        rf.Seek(resOffset, SeekOrigin.Begin);
                        CopyExactBytes(rf, wf, resSize, ct);
                    }

                    if (!string.IsNullOrEmpty(vr.origSha256) &&
                        !string.Equals(Installer.Sha(origWebm), vr.origSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        compatWarnings++;
                    }

                    var outWebm = Path.Combine(workDir, vname + ".webm");
                    RenderVideoWithFfmpeg(ffmpegPath, origWebm, outWebm, recipesPackDir, vr, ct);

                    var cachePath = Path.Combine(cacheDir, $"{vr.name}_{VideoGeneratorVersion}_{vr.recipeSha256[..12]}.webm");
                    File.Copy(outWebm, cachePath, true);
                    var relOut = $"videos/{vr.name}.webm";
                    CopyOutputTexture(outWebm, outputModsRoot, relOut);
                    try { File.Delete(origWebm); File.Delete(outWebm); } catch { }

                    outFiles.Add(relOut);
                    done++;
                    generated++;
                    ReportProgress(progress, done, total, cacheHits, generated, vr.name + ".webm", sw);
                }

                am.UnloadAll(false);
                if (wanted.Count > 0)
                    throw new InvalidOperationException("Не найдены VideoClip в " + group.Key + ": " + string.Join(", ", wanted.Keys));
            }

            return new BuildSummary(total, cacheHits, generated, compatWarnings, sw.Elapsed.TotalSeconds, outFiles);
        }
        finally
        {
            am.UnloadAll(true);
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
        }
    }

    private static void RenderVideoWithFfmpeg(string ffmpegPath, string origWebm, string outWebm, string packDir, VideoRecipe vr, CancellationToken ct)
    {
        // When pixel-tight masks are provided (v0.4.3+), run our pure-MIT C# Harmonic Diffusion Inpainting
        // over a dual LGPL FFmpeg rawvideo pipe: 0% GPL filters, 0% OpenCV, 0% blur rectangle, 0% white halo!
        bool useHarmonic = vr.segments.All(s => !string.IsNullOrEmpty(s.mask));
        if (useHarmonic)
        {
            RenderVideoHarmonicPipe(ffmpegPath, origWebm, outWebm, packDir, vr, ct);
            return;
        }

        // Fallback: 100% LGPL avgblur + overlay filter_complex
        var args = new StringBuilder();
        args.Append($"-y -hide_banner -loglevel error -i \"{origWebm}\" ");
        for (int i = 0; i < vr.segments.Count; i++)
            args.Append($"-i \"{Path.Combine(packDir, vr.segments[i].plate.Replace('/', Path.DirectorySeparatorChar))}\" ");

        var fc = new StringBuilder();
        string cur = "[0:v]";
        for (int i = 0; i < vr.segments.Count; i++)
        {
            var seg = vr.segments[i];
            int dx = seg.delogo[0], dy = seg.delogo[1], dw = seg.delogo[2], dh = seg.delogo[3];
            string oOut = (i == vr.segments.Count - 1) ? "[vout]" : $"[o{i}]";
            string enable = $"between(n\\,{seg.startFrame}\\,{seg.endFrame})";
            fc.Append($"{cur}split=2[m{i}][p{i}];[p{i}]crop={dw}:{dh}:{dx}:{dy},avgblur=sizeX=16:sizeY=16[b{i}];[m{i}][b{i}]overlay={dx}:{dy}:enable='{enable}'[e{i}];[e{i}][{i + 1}:v]overlay=0:0:enable='{enable}'{oOut}");
            if (i < vr.segments.Count - 1) fc.Append(';');
            cur = oOut;
        }
        string fpsStr = vr.fpsDen == 1 ? $"{vr.fpsNum}" : $"{vr.fpsNum}/{vr.fpsDen}";
        args.Append($"-filter_complex \"{fc}\" -map \"[vout]\" -an -c:v libvpx -r {fpsStr} -b:v {vr.bitrateK}k -crf 10 -qmin 4 -qmax 28 -cpu-used 2 -auto-alt-ref 0 -lag-in-frames 0 -pix_fmt yuv420p \"{outWebm}\"");
        if (!RunProcess(ffmpegPath, args.ToString(), ct, out var err) || !File.Exists(outWebm) || new FileInfo(outWebm).Length < 5000)
            throw new InvalidOperationException($"FFmpeg не смог собрать {vr.name}.webm: {err}");
    }

    private static void RenderVideoHarmonicPipe(string ffmpegPath, string origWebm, string outWebm, string packDir, VideoRecipe vr, CancellationToken ct)
    {
        int w = vr.width, h = vr.height;
        int frameBytes = w * h * 3;
        string fpsStr = vr.fpsDen == 1 ? $"{vr.fpsNum}" : $"{vr.fpsNum}/{vr.fpsDen}";

        // Preload masks & Russian RGBA plates into memory (tiny: < 1 MB total per video)
        var loaded = new List<(int s, int e, int dx, int dy, int dw, int dh, bool[] hole, byte[] plateRgba)>();
        foreach (var seg in vr.segments)
        {
            int dx = seg.delogo[0], dy = seg.delogo[1], dw = seg.delogo[2], dh = seg.delogo[3];
            var mRgba = LoadPngAsRgba(Path.Combine(packDir, seg.mask.Replace('/', Path.DirectorySeparatorChar)), out int mw, out int mh);
            var hole = new bool[dw * dh];
            for (int i = 0; i < Math.Min(hole.Length, mw * mh); i++)
                hole[i] = mRgba[i * 4] > 40;
            var plate = LoadPngAsRgba(Path.Combine(packDir, seg.plate.Replace('/', Path.DirectorySeparatorChar)), out _, out _);
            loaded.Add((seg.startFrame, seg.endFrame, dx, dy, dw, dh, hole, plate));
        }

        using var dec = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-hide_banner -loglevel error -i \"{origWebm}\" -f rawvideo -pix_fmt rgb24 -",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        using var enc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-y -hide_banner -loglevel error -f rawvideo -pix_fmt rgb24 -s {w}x{h} -r {fpsStr} -i - -an -c:v libvpx -r {fpsStr} -b:v {vr.bitrateK}k -crf 10 -qmin 4 -qmax 28 -cpu-used 2 -auto-alt-ref 0 -lag-in-frames 0 -pix_fmt yuv420p \"{outWebm}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true
            }
        };

        dec.Start();
        enc.Start();
        using var reg = ct.Register(() =>
        {
            try { if (!dec.HasExited) dec.Kill(true); } catch { }
            try { if (!enc.HasExited) enc.Kill(true); } catch { }
        });

        var decErrTask = dec.StandardError.ReadToEndAsync();
        var encErrTask = enc.StandardError.ReadToEndAsync();

        var frameBuf = new byte[frameBytes];
        var decOut = dec.StandardOutput.BaseStream;
        var encIn = enc.StandardInput.BaseStream;
        int frameIdx = 0;

        while (true)
        {
            ct.ThrowIfCancellationRequested();
            int got = 0;
            while (got < frameBytes)
            {
                int r = decOut.Read(frameBuf, got, frameBytes - got);
                if (r == 0) break;
                got += r;
            }
            if (got < frameBytes) break;

            // Apply pure-MIT Harmonic Diffusion Inpainting + Russian plate ONLY on captioned frames!
            for (int si = 0; si < loaded.Count; si++)
            {
                var seg = loaded[si];
                if (frameIdx < seg.s || frameIdx > seg.e) continue;
                HarmonicInpaintRoiRgb24(frameBuf, w, h, seg.dx, seg.dy, seg.dw, seg.dh, seg.hole);
                CompositeRgbaOverRgb24(frameBuf, seg.plateRgba, w, h);
            }

            encIn.Write(frameBuf, 0, frameBytes);
            frameIdx++;
        }

        encIn.Flush();
        encIn.Close();
        dec.WaitForExit();
        enc.WaitForExit();
        ct.ThrowIfCancellationRequested();

        if (dec.ExitCode != 0 || enc.ExitCode != 0 || !File.Exists(outWebm) || new FileInfo(outWebm).Length < 5000)
            throw new InvalidOperationException($"Ошибка генерации {vr.name}.webm: dec={decErrTask.Result} enc={encErrTask.Result}");
    }

    private static void HarmonicInpaintRoiRgb24(byte[] rgb, int imgW, int imgH, int dx, int dy, int dw, int dh, bool[] hole)
    {
        int n = dw * dh;
        var rBuf = new float[n];
        var gBuf = new float[n];
        var bBuf = new float[n];
        var known = new float[n];

        for (int y = 0; y < dh; y++)
        {
            int sy = dy + y;
            for (int x = 0; x < dw; x++)
            {
                int idx = y * dw + x;
                if (!hole[idx])
                {
                    int pi = (sy * imgW + (dx + x)) * 3;
                    rBuf[idx] = rgb[pi + 0];
                    gBuf[idx] = rgb[pi + 1];
                    bBuf[idx] = rgb[pi + 2];
                    known[idx] = 1.0f;
                }
            }
        }

        var nr = new float[n];
        var ng = new float[n];
        var nb = new float[n];
        var nk = new float[n];

        // 18 inward diffusion passes (strictly excluding masked white/yellow text pixels -> zero halo!)
        for (int iter = 0; iter < 18; iter++)
        {
            Array.Copy(rBuf, nr, n);
            Array.Copy(gBuf, ng, n);
            Array.Copy(bBuf, nb, n);
            Array.Copy(known, nk, n);
            bool anyRemaining = false;

            for (int y = 0; y < dh; y++)
            {
                int yUp = Math.Max(0, y - 1) * dw;
                int yDn = Math.Min(dh - 1, y + 1) * dw;
                int yCur = y * dw;
                for (int x = 0; x < dw; x++)
                {
                    int idx = yCur + x;
                    if (!hole[idx]) continue;
                    int xL = Math.Max(0, x - 1);
                    int xR = Math.Min(dw - 1, x + 1);

                    float wUp = known[yUp + x] * 2.0f;
                    float wDn = known[yDn + x] * 2.0f;
                    float wL = known[yCur + xL];
                    float wR = known[yCur + xR];
                    float sw = wUp + wDn + wL + wR;
                    if (sw > 0f)
                    {
                        nr[idx] = (rBuf[yUp + x] * wUp + rBuf[yDn + x] * wDn + rBuf[yCur + xL] * wL + rBuf[yCur + xR] * wR) / sw;
                        ng[idx] = (gBuf[yUp + x] * wUp + gBuf[yDn + x] * wDn + gBuf[yCur + xL] * wL + gBuf[yCur + xR] * wR) / sw;
                        nb[idx] = (bBuf[yUp + x] * wUp + bBuf[yDn + x] * wDn + bBuf[yCur + xL] * wL + bBuf[yCur + xR] * wR) / sw;
                        nk[idx] = 1.0f;
                    }
                    else
                    {
                        anyRemaining = true;
                    }
                }
            }
            (rBuf, nr) = (nr, rBuf);
            (gBuf, ng) = (ng, gBuf);
            (bBuf, nb) = (nb, bBuf);
            (known, nk) = (nk, known);
            if (!anyRemaining && iter >= 10) break;
        }

        // 3 gentle smoothing passes strictly inside hole
        for (int iter = 0; iter < 3; iter++)
        {
            Array.Copy(rBuf, nr, n);
            Array.Copy(gBuf, ng, n);
            Array.Copy(bBuf, nb, n);
            for (int y = 1; y < dh - 1; y++)
            {
                int row = y * dw;
                for (int x = 1; x < dw - 1; x++)
                {
                    int idx = row + x;
                    if (!hole[idx]) continue;
                    nr[idx] = (rBuf[idx - dw] + rBuf[idx + dw] + rBuf[idx - 1] + rBuf[idx + 1]) * 0.25f;
                    ng[idx] = (gBuf[idx - dw] + gBuf[idx + dw] + gBuf[idx - 1] + gBuf[idx + 1]) * 0.25f;
                    nb[idx] = (bBuf[idx - dw] + bBuf[idx + dw] + bBuf[idx - 1] + bBuf[idx + 1]) * 0.25f;
                }
            }
            (rBuf, nr) = (nr, rBuf);
            (gBuf, ng) = (ng, gBuf);
            (bBuf, nb) = (nb, bBuf);
        }

        for (int y = 0; y < dh; y++)
        {
            int sy = dy + y;
            for (int x = 0; x < dw; x++)
            {
                int idx = y * dw + x;
                if (!hole[idx]) continue;
                int pi = (sy * imgW + (dx + x)) * 3;
                rgb[pi + 0] = (byte)Math.Clamp((int)Math.Round(rBuf[idx]), 0, 255);
                rgb[pi + 1] = (byte)Math.Clamp((int)Math.Round(gBuf[idx]), 0, 255);
                rgb[pi + 2] = (byte)Math.Clamp((int)Math.Round(bBuf[idx]), 0, 255);
            }
        }
    }

    private static void CompositeRgbaOverRgb24(byte[] rgb, byte[] plateRgba, int w, int h)
    {
        int total = w * h;
        for (int i = 0; i < total; i++)
        {
            byte a = plateRgba[i * 4 + 3];
            if (a == 0) continue;
            int pi = i * 3;
            if (a == 255)
            {
                rgb[pi + 0] = plateRgba[i * 4 + 0];
                rgb[pi + 1] = plateRgba[i * 4 + 1];
                rgb[pi + 2] = plateRgba[i * 4 + 2];
            }
            else
            {
                int inv = 255 - a;
                rgb[pi + 0] = (byte)((rgb[pi + 0] * inv + plateRgba[i * 4 + 0] * a) / 255);
                rgb[pi + 1] = (byte)((rgb[pi + 1] * inv + plateRgba[i * 4 + 1] * a) / 255);
                rgb[pi + 2] = (byte)((rgb[pi + 2] * inv + plateRgba[i * 4 + 2] * a) / 255);
            }
        }
    }

    private static string GetTextureCachePath(string cacheDir, OverlayItem item) =>
        Path.Combine(cacheDir, $"{item.textureName}_{TextureGeneratorVersion}_{item.recipeSha256[..12]}.dds");

    /// <summary>
    /// Permanent regression self-test verifying that HDRP A=0 pixels retain exact RGB values through
    /// LoadPngAsRgba -> ResizeRgbaBicubic (2x upscale) -> SaveRgbaAsTga (ZERO GDI+ premultiplication!).
    /// </summary>
    public static void RunHdrpAlphaZeroSelfTest()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), "sotf_hdrp_selftest_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            const int w = 32, h = 32;
            const byte paperR = 232, paperG = 228, paperB = 218, paperA = 0;
            const byte inkR = 24, inkG = 22, inkB = 20, inkA = 255;

            // Create a real straight-alpha PNG with A=0 paper background and A=255 ink center using WPF PngBitmapEncoder
            var bgra = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool isInk = x >= 12 && x < 20 && y >= 12 && y < 20;
                    int i = (y * w + x) * 4;
                    bgra[i + 0] = isInk ? inkB : paperB;
                    bgra[i + 1] = isInk ? inkG : paperG;
                    bgra[i + 2] = isInk ? inkR : paperR;
                    bgra[i + 3] = isInk ? inkA : paperA;
                }
            }

            var pngPath = Path.Combine(tmpDir, "hdrp_a0_test.png");
            var srcBmp = System.Windows.Media.Imaging.BitmapSource.Create(
                w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, bgra, w * 4);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(srcBmp));
            using (var fs = File.Create(pngPath))
                enc.Save(fs);

            // 1. LoadPngAsRgba must preserve exact RGB at A=0
            var loaded = LoadPngAsRgba(pngPath, out int lw, out int lh);
            if (lw != w || lh != h)
                throw new InvalidDataException($"LoadPngAsRgba size mismatch: {lw}x{lh}");
            if (loaded[0] != paperR || loaded[1] != paperG || loaded[2] != paperB || loaded[3] != paperA)
                throw new InvalidDataException($"HDRP A=0 regression in LoadPngAsRgba: got ({loaded[0]},{loaded[1]},{loaded[2]},{loaded[3]}), expected ({paperR},{paperG},{paperB},{paperA})");

            // 2. ResizeRgbaBicubic (2x upscale) must preserve RGB at A=0 without black premultiplication
            var upscaled = ResizeRgbaBicubic(loaded, w, h, w * 2, h * 2);
            int cornerIdx = (2 * (w * 2) + 2) * 4; // inside A=0 paper region
            if (Math.Abs(upscaled[cornerIdx + 0] - paperR) > 2 ||
                Math.Abs(upscaled[cornerIdx + 1] - paperG) > 2 ||
                Math.Abs(upscaled[cornerIdx + 2] - paperB) > 2 ||
                upscaled[cornerIdx + 3] != 0)
            {
                throw new InvalidDataException($"HDRP A=0 regression in ResizeRgbaBicubic: got ({upscaled[cornerIdx]},{upscaled[cornerIdx + 1]},{upscaled[cornerIdx + 2]},{upscaled[cornerIdx + 3]})");
            }

            // 3. SaveRgbaAsTga must preserve straight-alpha BGRA bytes identically
            var tgaPath = Path.Combine(tmpDir, "hdrp_a0_out.tga");
            SaveRgbaAsTga(upscaled, w * 2, h * 2, tgaPath);
            var tgaBytes = File.ReadAllBytes(tgaPath);
            int tgaOff = 18 + cornerIdx;
            if (Math.Abs(tgaBytes[tgaOff + 2] - paperR) > 2 ||
                Math.Abs(tgaBytes[tgaOff + 1] - paperG) > 2 ||
                Math.Abs(tgaBytes[tgaOff + 0] - paperB) > 2 ||
                tgaBytes[tgaOff + 3] != 0)
            {
                throw new InvalidDataException("HDRP A=0 regression in SaveRgbaAsTga.");
            }

            // 4. If texconv.exe is cached locally, also verify BC7_UNORM_SRGB mip 1 preserves RGB at A=0 (-sepalpha!)
            var tc = Path.Combine(ToolManager.ToolsRoot, "texconv.exe");
            if (File.Exists(tc))
            {
                var ddsDir = Path.Combine(tmpDir, "dds");
                var decDir = Path.Combine(tmpDir, "dec");
                Directory.CreateDirectory(ddsDir);
                Directory.CreateDirectory(decDir);
                RunTexconv(tc, tgaPath, ddsDir, "BC7_UNORM_SRGB", 0, CancellationToken.None);
                var ddsPath = Path.Combine(ddsDir, "hdrp_a0_out.dds");
                if (!RunProcess(tc, $"-f R8G8B8A8_UNORM -dx10 -y -nologo -o \"{decDir}\" \"{ddsPath}\"", CancellationToken.None, out var decErr))
                    throw new InvalidOperationException("texconv decode failed in self-test: " + decErr);
                var raw = File.ReadAllBytes(Path.Combine(decDir, "hdrp_a0_out.dds"));
                int mip0Bytes = (w * 2) * (h * 2) * 4;
                int mip1Off = 148 + mip0Bytes + (1 * w + 1) * 4; // (1,1) in 32x32 mip 1 (A=0 paper region)
                byte mr = raw[mip1Off + 0], mg = raw[mip1Off + 1], mb = raw[mip1Off + 2], ma = raw[mip1Off + 3];
                if (mr < 180 || mg < 180 || mb < 170 || ma != 0)
                    throw new InvalidDataException($"HDRP A=0 mip 1 regression (missing -sepalpha?): got ({mr},{mg},{mb},{ma})");
            }
        }
        finally
        {
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
        }
    }

    private static string TryFindCachedTexture(string cacheDir, OverlayItem item)
    {
        var p = GetTextureCachePath(cacheDir, item);
        if (!File.Exists(p)) return null;
        try
        {
            var fi = new FileInfo(p);
            if (fi.Length <= 148) { File.Delete(p); return null; }
            using var fs = File.OpenRead(p);
            Span<byte> magic = stackalloc byte[4];
            if (fs.Read(magic) == 4 && magic[0] == (byte)'D' && magic[1] == (byte)'D' && magic[2] == (byte)'S' && magic[3] == (byte)' ')
                return p;
            fs.Dispose();
            File.Delete(p);
        }
        catch { }
        return null;
    }

    private static bool IsValidWebmCache(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            if (new FileInfo(path).Length <= 10_000) return false;
            using var fs = File.OpenRead(path);
            Span<byte> magic = stackalloc byte[4];
            return fs.Read(magic) == 4 && magic[0] == 0x1A && magic[1] == 0x45 && magic[2] == 0xDF && magic[3] == 0xA3;
        }
        catch { return false; }
    }

    private static void CopyOutputTexture(string srcFile, string outputModsRoot, string relUnderVisualMod)
    {
        var dst = Path.Combine(outputModsRoot, "Mods", Installer.VisualModId, relUnderVisualMod.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        File.Copy(srcFile, dst, true);
    }

    private static void CopyExactBytes(Stream src, Stream dst, long count, CancellationToken ct)
    {
        var buf = new byte[81920];
        long rem = count;
        while (rem > 0)
        {
            ct.ThrowIfCancellationRequested();
            int r = src.Read(buf, 0, (int)Math.Min(buf.Length, rem));
            if (r <= 0) break;
            dst.Write(buf, 0, r);
            rem -= r;
        }
    }

    private static bool RunProcess(string exe, string arguments, CancellationToken ct, out string errorText)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };
        proc.Start();
        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        ct.ThrowIfCancellationRequested();
        errorText = stderr.Trim();
        return proc.ExitCode == 0;
    }

    private static string Sha256Bytes(byte[] data)
    {
        using var h = SHA256.Create();
        return Convert.ToHexString(h.ComputeHash(data)).ToLowerInvariant();
    }

    private static void ReportProgress(IProgress<BuildProgress> progress, int done, int total, int hits, int gen, string name, Stopwatch sw)
    {
        double pct = total > 0 ? done * 100.0 / total : 100.0;
        double eta = (gen > 0 && done < total)
            ? (sw.Elapsed.TotalSeconds / Math.Max(done, 1)) * (total - done)
            : 0;
        progress?.Report(new BuildProgress(done, total, hits, gen, name, pct, eta));
    }
}
