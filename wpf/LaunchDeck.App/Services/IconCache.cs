using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using LaunchDeck.Interop;

namespace LaunchDeck.Services;

/// <summary>256px 图标提取 + 本地 PNG 缓存（%APPDATA%\Yisun\cache）。
/// BUG-012：缓存键 SHA-256 + 20MB 上限 LRU 清理；BUG-029：提取失败登记后台重试。</summary>
public static class IconCache
{
    private static readonly Guid IID_IShellItemImageFactory = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    /// <summary>缓存上限 20MB，超限清理到 16MB（PRD NFR-09）</summary>
    private const long CacheMaxBytes = 20L * 1024 * 1024;
    private const long CacheTrimTargetBytes = 16L * 1024 * 1024;

    /// <summary>后台重试成功后通知 UI：target → 图标（BUG-029 占位图标无感替换）</summary>
    public static event Action<string, BitmapSource>? IconReady;

    /// <summary>待重试队列：target → 已尝试次数（1s/5s 退避，最多 3 次）</summary>
    private static readonly ConcurrentDictionary<string, int> PendingRetry = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object TrimLock = new();

    public static string CacheDir
    {
        get
        {
            var dir = Path.Combine(AppPaths.Root, "cache");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string CacheFileFor(string target)
    {
        // BUG-012：MD5 → SHA-256（弱哈希替换），前 32 位十六进制足够避免碰撞
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(target.ToLowerInvariant())));
        // v4：优先用 exe 内原始图标资源（v3 命中了 Win11 Shell 的"白底板 + 小图标"合成版）
        return Path.Combine(CacheDir, hash[..32] + ".v4.png");
    }

    /// <summary>取目标图标：优先读缓存，缺失则从系统提取并写缓存。失败返回 null 并登记后台重试。</summary>
    public static BitmapSource? GetIcon(string target)
    {
        var cacheFile = CacheFileFor(target);
        try
        {
            if (File.Exists(cacheFile))
            {
                Touch(cacheFile);
                return LoadFromFile(cacheFile);
            }

            var bitmap = ExtractBestIcon(target);
            if (bitmap is null)
            {
                ScheduleRetry(target);
                return null;
            }

            bitmap = Normalize(bitmap);
            SavePng(bitmap, cacheFile);
            TrimCache();
            return bitmap;
        }
        catch
        {
            try { File.Delete(cacheFile); } catch { /* ignore */ }
            ScheduleRetry(target);
            return null;
        }
    }

    /// <summary>只读缓存（不回源提取）。UWP 条目用：logo 在扫描阶段已写入缓存。</summary>
    public static BitmapSource? GetCachedIcon(string target)
    {
        try
        {
            var cacheFile = CacheFileFor(target);
            if (!File.Exists(cacheFile)) return null;
            Touch(cacheFile);
            return LoadFromFile(cacheFile);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>BUG-029：失败条目按 1s/5s/5s 退避后台重试；成功后写缓存并广播 IconReady。</summary>
    private static void ScheduleRetry(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return;
        if (PendingRetry.ContainsKey(target)) return;
        if (!PendingRetry.TryAdd(target, 0)) return;

        _ = Task.Run(async () =>
        {
            var delays = new[] { 1000, 5000, 5000 };
            foreach (var delay in delays)
            {
                await Task.Delay(delay).ConfigureAwait(false);
                PendingRetry.TryGetValue(target, out var attempts);
                try
                {
                    var bitmap = ExtractBestIcon(target);
                    if (bitmap is not null)
                    {
                        bitmap = Normalize(bitmap);
                        SavePng(bitmap, CacheFileFor(target));
                        TrimCache();
                        IconReady?.Invoke(target, bitmap);
                        PendingRetry.TryRemove(target, out _);
                        return;
                    }
                }
                catch
                {
                    // 单次重试失败继续退避
                }
                PendingRetry[target] = attempts + 1;
            }
            PendingRetry.TryRemove(target, out _); // 放弃：保留占位图标
        });
    }

    /// <summary>LRU：命中时刷新 LastWriteTime（5 分钟粒度，避免频繁写盘）</summary>
    private static void Touch(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if ((DateTime.Now - info.LastWriteTime).TotalMinutes < 5) return;
            info.LastWriteTime = DateTime.Now;
        }
        catch
        {
            // 刷新失败不影响读取
        }
    }

    /// <summary>BUG-012：目录超 20MB 时按 LastWriteTime 升序删除到 16MB</summary>
    private static void TrimCache()
    {
        try
        {
            lock (TrimLock)
            {
                var dir = new DirectoryInfo(CacheDir);
                var files = dir.GetFiles("*.png");
                var total = files.Sum(f => f.Length);
                if (total <= CacheMaxBytes) return;

                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc))
                {
                    var len = f.Length;
                    try
                    {
                        f.Delete();
                        total -= len;
                    }
                    catch
                    {
                        // 单文件删除失败跳过
                    }
                    if (total <= CacheTrimTargetBytes) break;
                }
            }
        }
        catch
        {
            // 清理失败不影响主流程
        }
    }

    /// <summary>解码宽度（物理像素）：布局层按 min(256, ceil(图标 DIP × DPI)) 设置。
    /// 200% 缩放下图标 120 DIP = 240 物理 px，写死 200 会被放大 1.2 倍发虚（规范 v1.2 §06）。</summary>
    public static int DecodeWidth { get; set; } = 256;

    private static BitmapSource LoadFromFile(string path)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.DecodePixelWidth = Math.Max(32, DecodeWidth);
        img.UriSource = new Uri(path, UriKind.Absolute);
        img.EndInit();
        img.Freeze();
        return img;
    }

    /// <summary>归一化：裁掉透明边距 → 内容等比缩放到 256 画布的 92% 并居中。
    /// BUG-073：旧版只裁边、不缩放（内容原尺寸贴画布），源图标本身小或留白多时
    /// 在网格里会明显比其他图标小一圈（微信输入法这类只给 32px 的最明显）。
    /// 统一"内容占画布 92%"后，所有图标在同一个图块尺寸下的视觉大小一致。</summary>
    public static BitmapSource Normalize(BitmapSource source)
    {
        try
        {
            const int canvas = 256;
            const double contentRatio = 0.92;

            var converted = new FormatConvertedBitmap(source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var w = converted.PixelWidth;
            var h = converted.PixelHeight;
            if (w <= 0 || h <= 0) return source;

            var pixels = new byte[w * h * 4];
            converted.CopyPixels(pixels, w * 4, 0);

            // 非透明像素包围盒（alpha > 16）
            int minX = w, minY = h, maxX = -1, maxY = -1;
            for (var y = 0; y < h; y++)
            {
                var row = y * w * 4;
                for (var x = 0; x < w; x++)
                {
                    if (pixels[row + x * 4 + 3] > 16)
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            if (maxX < 0) return source; // 全透明，原样返回

            // 加 4% 边距再裁
            var padX = (int)Math.Round(w * 0.04);
            var padY = (int)Math.Round(h * 0.04);
            minX = Math.Max(0, minX - padX);
            minY = Math.Max(0, minY - padY);
            maxX = Math.Min(w - 1, maxX + padX);
            maxY = Math.Min(h - 1, maxY + padY);
            var cw = maxX - minX + 1;
            var ch = maxY - minY + 1;

            var crop = new CroppedBitmap(converted, new System.Windows.Int32Rect(minX, minY, cw, ch));
            crop.Freeze();

            // 内容等比放大/缩小到画布 92%，居中贴到 256 画布。
            // 只用 Freezable（TransformedBitmap）不用 DrawingVisual：图标常在后台线程提取，
            // Visual 有线程亲和性，MTA 线程上创建会抛异常（归一化就悄悄退化成"不处理"）。
            var scale = canvas * contentRatio / Math.Max(cw, ch);
            var scaled = new TransformedBitmap(crop, new System.Windows.Media.ScaleTransform(scale, scale));
            var asBgra = new FormatConvertedBitmap(scaled, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            asBgra.Freeze();

            var sw = asBgra.PixelWidth;
            var sh = asBgra.PixelHeight;
            if (sw <= 0 || sh <= 0 || sw > canvas || sh > canvas) return asBgra;

            var src = new byte[sw * sh * 4];
            asBgra.CopyPixels(src, sw * 4, 0);

            var full = new byte[canvas * canvas * 4]; // 全透明黑，写像素只覆盖中心
            var offX = (canvas - sw) / 2;
            var offY = (canvas - sh) / 2;
            for (var y = 0; y < sh; y++)
            {
                Buffer.BlockCopy(src, y * sw * 4, full, ((y + offY) * canvas + offX) * 4, sw * 4);
            }

            var wb = new WriteableBitmap(canvas, canvas, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
            wb.WritePixels(new System.Windows.Int32Rect(0, 0, canvas, canvas), full, canvas * 4, 0);
            wb.Freeze();
            return wb;
        }
        catch
        {
            return source; // 归一化失败不影响原图标
        }
    }

    /// <summary>BUG-073：优先取 exe/dll 内的原始图标资源，Shell 图只作兜底。
    /// 两个坑：① Shell 对部分条目只回 32px，放大到图块尺寸会糊；
    /// ② Windows 11 的 Shell 会给某些应用返回"白底板 + 小图标"的合成版（微信输入法最典型），
    /// 画到网格里就是一个大白框配个小圆点，和别的图标明显不统一。
    /// exe 里自带的 256px 图标是设计原图，直接用它最稳。</summary>
    private static BitmapSource? ExtractBestIcon(string target)
    {
        BitmapSource? best = null;
        var bestMin = 0;

        // ① 文件型目标：直接向 exe/dll 资源要 256/128/64
        if (Path.IsPathRooted(target) && File.Exists(target))
        {
            foreach (var size in new[] { 256, 128, 64 })
            {
                var candidate = ExtractIconResource(target, size);
                if (candidate is null) continue;
                var min = Math.Min(candidate.PixelWidth, candidate.PixelHeight);
                if (min > bestMin)
                {
                    best = candidate;
                    bestMin = min;
                }
                if (bestMin >= 128) break;
            }
        }

        // ② Shell 兜底（UWP、特殊快捷方式、无图标资源的 exe）
        if (bestMin < 128)
        {
            var shell = ExtractFromShell(target);
            if (shell is not null)
            {
                var min = Math.Min(shell.PixelWidth, shell.PixelHeight);
                if (min > bestMin)
                {
                    best = shell;
                    bestMin = min;
                }
            }
        }
        return best;
    }

    /// <summary>从 exe/dll 资源里按尺寸取图标（PrivateExtractIcons）</summary>
    private static BitmapSource? ExtractIconResource(string path, int size)
    {
        var hIcons = new IntPtr[1];
        var ids = new uint[1];
        try
        {
            var n = NativeMethods.PrivateExtractIcons(path, 0, size, size, hIcons, ids, 1, 0);
            if (n == 0 || hIcons[0] == IntPtr.Zero) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(
                hIcons[0], Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hIcons[0] != IntPtr.Zero) NativeMethods.DestroyIcon(hIcons[0]);
        }
    }

    private static BitmapSource? ExtractFromShell(string target)
    {
        IntPtr hbmp = IntPtr.Zero;
        try
        {
            NativeMethods.SHCreateItemFromParsingName(
                target, IntPtr.Zero, IID_IShellItemImageFactory, out var factory);
            try
            {
                var hr = factory.GetImage(
                    new NativeMethods.SIZE { cx = 256, cy = 256 },
                    NativeMethods.SIIGBF_ICONONLY, out hbmp);
                if (hr != 0 || hbmp == IntPtr.Zero)
                {
                    return null;
                }

                var src = Imaging.CreateBitmapSourceFromHBitmap(
                    hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.ReleaseComObject(factory);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hbmp != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(hbmp);
            }
        }
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }
}
