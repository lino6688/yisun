using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace LaunchDeck.Services;

/// <summary>
/// v2.0.2（Flare 对标 T2-C）：壁纸原图模糊底。
///
/// 为什么再开一档：v2.0.1 的"抓屏快照"有两处治不好的硬伤——
/// ① 抓的是**桌面**而不是**壁纸**：桌面上的图标、任务栏、没关掉的窗口全被一起糊进来，
///    放大看就是一坨坨浅色斑块（用户给的对比图里，左侧和右侧那几块就是它）；
/// ② 半径一旦调大，壁纸的构图和明暗关系就一起没了，只剩"糊成一团的深蓝"。
///
/// 壁纸文件是干净的：没有图标、没有窗口、分辨率也远高于屏幕，模糊多少由我们定。
/// 半径收到等效 sigma≈26px（1/4 缩略图上 3 遍 r=6），再补一道很轻的对比/饱和塑形
/// —— "能看清轮廓"靠的是明暗差，不是把半径调小到能读出字。
///
/// 缓存：壁纸不变就不重算（按 文件 + 修改时间 + 虚拟屏尺寸 三个键），唤起时只是贴一张已冻结的位图。
/// </summary>
internal static class BackdropWallpaper
{
    private static string? _cachedPath;
    private static DateTime _cachedStamp;
    private static int _cachedW;
    private static int _cachedH;
    private static BitmapSource? _cached;

    /// <summary>最近一次生成底图的平均亮度（0~255）。壁纸偏亮时遮罩要压得更实，否则白字糊在背景上。</summary>
    public static double LastMeanLuma { get; private set; } = 128;

    /// <summary>返回已模糊的**全屏尺寸**位图；找不到壁纸或解码失败返回 null（调用方回退抓屏/亚克力）。
    /// shape=false 时跳过色阶塑形（自检用来复现 v2.0.1 的观感做对照）。</summary>
    public static BitmapSource? Build(int downscale = 4, int blurRadius = 0, int passes = 3, bool shape = true)
    {
        try
        {
            var path = ResolvePath();
            if (path is null) return null;

            var vw = Math.Max(1, (int)SystemParameters.VirtualScreenWidth);
            var vh = Math.Max(1, (int)SystemParameters.VirtualScreenHeight);
            DateTime stamp;
            try { stamp = File.GetLastWriteTimeUtc(path); }
            catch { stamp = DateTime.MinValue; }

            if (shape && _cached is not null && _cachedPath == path && _cachedStamp == stamp
                && _cachedW == vw && _cachedH == vh)
            {
                return _cached; // 同一张壁纸：直接用上次算好的
            }

            var bmp = Compose(path, vw, vh, downscale, blurRadius, passes, shape);
            if (bmp is null) return null;

            if (shape)
            {
                _cachedPath = path;
                _cachedStamp = stamp;
                _cachedW = vw;
                _cachedH = vh;
                _cached = bmp;
            }
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>丢掉缓存（设置里换档、屏幕分辨率变化时用）</summary>
    public static void Invalidate()
    {
        _cached = null;
        _cachedPath = null;
    }

    private static BitmapSource? Compose(string path, int vw, int vh, int downscale, int blurRadius, int passes, bool shape)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch { return null; }

        System.Drawing.Image src;
        try
        {
            var ms = new MemoryStream(bytes, writable: false);
            src = System.Drawing.Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
        }
        catch { return null; }

        using (src)
        {
            // cover 裁剪：壁纸比例和屏幕比例不一致时取中间那块，不拉伸变形
            var scale = Math.Max((double)vw / src.Width, (double)vh / src.Height);
            var cw = Math.Max(1, (int)Math.Round(vw / scale));
            var ch = Math.Max(1, (int)Math.Round(vh / scale));
            var cx = Math.Max(0, (src.Width - cw) / 2);
            var cy = Math.Max(0, (src.Height - ch) / 2);

            var sw = Math.Max(16, vw / Math.Max(1, downscale));
            var sh = Math.Max(16, vh / Math.Max(1, downscale));

            using var small = new System.Drawing.Bitmap(sw, sh, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(small))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new System.Drawing.Rectangle(0, 0, sw, sh),
                    new System.Drawing.Rectangle(cx, cy, cw, ch), GraphicsUnit.Pixel);
            }

            BackdropSnapshot.BlurInPlace(small,
                blurRadius > 0 ? blurRadius : BackdropSnapshot.AutoRadius(vw, downscale),
                Math.Max(1, passes));
            if (shape) LastMeanLuma = BackdropSnapshot.ShapeInPlace(small);

            // 与快照档一致：返回 1/4 缩略图，交给 GPU 放大（C# 里全屏放大 + 柔化要 1.5s）
            return BackdropSnapshot.ToBitmapSource(small);
        }
    }

    /// <summary>
    /// 当前生效的壁纸文件。
    ///
    /// 顺序很重要：TranscodedWallpaper 是系统"按当前填充方式转码过的成品"，
    /// 幻灯片放映、主题包、微软账户同步这些场景都会更新它，而注册表里的 Wallpaper
    /// 常常指向一个已经被删掉的临时路径。所以先信转码图，其次才信注册表。
    /// </summary>
    private static string? ResolvePath()
    {
        var transcoded = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        if (File.Exists(transcoded) && new FileInfo(transcoded).Length > 4096) return transcoded;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (key?.GetValue("Wallpaper") is string p && p.Length > 0 && File.Exists(p)) return p;
        }
        catch { /* 注册表读不到就算了 */ }

        return null;
    }
}
