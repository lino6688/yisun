using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LaunchDeck.Services;
using Color = System.Windows.Media.Color;

namespace LaunchDeck;

/// <summary>
/// v2.0.2 背板参数自检（--bgtest）。
///
/// 背景好不好看没法自动断言，只能把"同一张桌面在不同参数下长什么样"摆出来给人挑。
/// 这里先把窗口藏起来（否则抓屏会抓到自己），再对**同一张原始桌面**跑四套参数：
///   1) 旧参数（1/4 缩略 + 3 遍 r=10，不塑形）      = v2.0.1 的观感
///   2) 新参数（1/4 缩略 + 3 遍 r=6 + 色阶塑形）    = v2.0.2
///   3) 新参数 + 实际遮罩/渐变压暗                   = 用户最终看到的画面
///   4) 旧参数 + 旧遮罩（76 / 0.62）                 = 对照
/// </summary>
public partial class MainWindow
{
    private void RunBackdropTest()
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(async () =>
        {
            await Task.Delay(280);
            var dir = App.BgTestOut is { Length: > 0 } d ? d : Environment.CurrentDirectory;
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                LogLaunch($"[bgtest] 无法创建输出目录 {dir}：{ex.Message}");
                return;
            }

            // 关键：先把自己藏起来。窗口可见时 CopyFromScreen 抓到的是本程序自己，
            // 生成的"背景"是一堆网格和图标斑块，完全不能用来判断。
            Visibility = Visibility.Hidden;
            await Task.Delay(420);

            var sw = Stopwatch.StartNew();
            using var raw = BackdropSnapshot.CaptureRaw();
            var tRaw = sw.Elapsed.TotalMilliseconds;

            // 第二次抓屏：第一次含 GDI/DWM 初始化，冷数字没有参考价值
            sw.Restart();
            using (var raw2 = BackdropSnapshot.CaptureRaw()) { }
            var tRaw2 = sw.Elapsed.TotalMilliseconds;

            if (raw is null)
            {
                LogLaunch("[bgtest] !! 抓屏失败");
                Visibility = Visibility.Visible;
                return;
            }

            sw.Restart();
            var oldBmp = BackdropSnapshot.Finish(raw, 4, 10, 3, shape: false);
            var tOld = sw.Elapsed.TotalMilliseconds;
            var oldLuma = BackdropSnapshot.LastMeanLuma;

            sw.Restart();
            var newBmp = BackdropSnapshot.Finish(raw, 4, 0, 3, shape: true);   // 0 = 按屏宽自动取半径
            var tNew = sw.Elapsed.TotalMilliseconds;
            var newLuma = BackdropSnapshot.LastMeanLuma;

            if (oldBmp is null || newBmp is null)
            {
                LogLaunch("[bgtest] !! 后处理失败");
                Visibility = Visibility.Visible;
                return;
            }

            // 遮罩参数与 ApplyOverlayAlpha（snapshot 档）保持一致
            var floor = (int)Math.Clamp(40 + (int)Math.Round((newLuma - 110) * 0.45), 40, 104);
            var snapFloor = Math.Max(floor, 52);
            var alpha = (int)Math.Clamp(snapFloor + Math.Round(App.Config.OverlayAlpha * 1.30), snapFloor, 200);

            LogLaunch($"[bgtest] 原始桌面 {raw.Width}×{raw.Height} 抓屏 冷{tRaw:F0}ms / 热{tRaw2:F0}ms");
            LogLaunch($"[bgtest] 旧参数(固定r=10→sigma42px) {tOld:F0}ms 亮度{oldLuma:F0}"
                + $" / 新参数(r={BackdropSnapshot.AutoRadius(raw.Width, 4)}→sigma{raw.Width * 0.018:F0}px) {tNew:F0}ms 亮度{newLuma:F0}");
            LogLaunch($"[bgtest] 遮罩 alpha {alpha}（{alpha * 100 / 255}%） 滑杆={App.Config.OverlayAlpha}%");

            // 缩略图（生产路径实际返回的尺寸）
            SavePng(oldBmp, Path.Combine(dir, "bgtest-1-old-r10.png"));
            SavePng(newBmp, Path.Combine(dir, "bgtest-2-new-r6.png"));

            // 用 WPF 的 HighQuality（Fant）放大到全屏 —— 等价于 GPU 在窗口里放大，用来判断有没有块感
            var bigNew = UpscaleLikeScreen(newBmp, raw.Width, raw.Height);
            var bigOld = UpscaleLikeScreen(oldBmp, raw.Width, raw.Height);
            SavePng(bigNew, Path.Combine(dir, "bgtest-3-upscaled.png"));
            SavePng(ComposeWithOverlay(bigNew, alpha, 0.52), Path.Combine(dir, "bgtest-4-final.png"));
            SavePng(ComposeWithOverlay(bigOld, 76, 0.62), Path.Combine(dir, "bgtest-5-old-final.png"));
            SavePng(BitmapSourceFrom(raw), Path.Combine(dir, "bgtest-6-raw.png"));

            // 深色样本：这台机器的静态壁纸（用户实机是 Lively 动态壁纸，静态文件只当"深色场景"对照）
            var darkBmp = BackdropWallpaper.Build(4, 0, 3, shape: true);
            var dAlpha = 52;
            if (darkBmp is not null)
            {
                var darkLuma = BackdropWallpaper.LastMeanLuma;
                var dFloor = Math.Max(40, (int)Math.Clamp(40 + (int)Math.Round((darkLuma - 110) * 0.45), 40, 104));
                dAlpha = (int)Math.Clamp(dFloor + Math.Round(App.Config.OverlayAlpha * 1.30), dFloor, 200);
                var bigDark = UpscaleLikeScreen(darkBmp, raw.Width, raw.Height);
                SavePng(bigDark, Path.Combine(dir, "bgtest-7-dark.png"));
                SavePng(ComposeWithOverlay(bigDark, dAlpha, 0.52), Path.Combine(dir, "bgtest-8-dark-final.png"));
                LogLaunch($"[bgtest] 深色样本 亮度{darkLuma:F0} → 遮罩 alpha {dAlpha}（{dAlpha * 100 / 255}%）");
            }

            LogLaunch("[bgtest] 期望：图 2/4 的轮廓与灯光比图 1/5 清楚；图 3 放大后不应有块感");

            // 真实画面：把新底图装进已经显示的网格，再把整棵视觉树渲染成 PNG。
            // 这一步能同时验证"白字压在背景上够不够清楚"，比单看背景图有说服力。
            try
            {
                Visibility = Visibility.Visible;
                BackdropShot.Source = newBmp;
                BackdropShot.Visibility = Visibility.Visible;
                ApplyOverlayAlpha(App.Config.OverlayAlpha);
                await Task.Delay(260);
                SavePng(RenderRoot(), Path.Combine(dir, "bgtest-9-ui-new.png"));

                // 旧版遮罩对照
                Overlay.Background = new SolidColorBrush(Color.FromArgb(76, 0x10, 0x14, 0x1A));
                OverlayVignette.Opacity = 0.62;
                await Task.Delay(160);
                SavePng(RenderRoot(), Path.Combine(dir, "bgtest-10-ui-old.png"));
                LogLaunch("[bgtest] 已存 UI 实拍对照（新/旧遮罩）");

                // 深色底下的 UI 实拍：这才是用户真实的夜间场景
                if (darkBmp is not null)
                {
                    BackdropShot.Source = darkBmp;
                    Overlay.Background = new SolidColorBrush(Color.FromArgb((byte)dAlpha, 0x10, 0x14, 0x1A));
                    OverlayVignette.Opacity = 0.52;
                    await Task.Delay(180);
                    SavePng(RenderRoot(), Path.Combine(dir, "bgtest-11-ui-dark-new.png"));

                    Overlay.Background = new SolidColorBrush(Color.FromArgb(76, 0x10, 0x14, 0x1A));
                    OverlayVignette.Opacity = 0.62;
                    await Task.Delay(160);
                    SavePng(RenderRoot(), Path.Combine(dir, "bgtest-12-ui-dark-old.png"));
                    LogLaunch("[bgtest] 已存深色底 UI 对照（新/旧遮罩）");
                }
            }
            catch (Exception ex)
            {
                LogLaunch($"[bgtest] UI 渲染失败：{ex.Message}");
                Visibility = Visibility.Visible;
            }

            Visibility = Visibility.Visible;
            // 自检实例跑完自己退出，不占着单实例名、也不留在任务栏
            await Task.Delay(60);
            System.Windows.Application.Current.Shutdown();
        }));
    }

    private static void SavePng(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
        LogLaunch($"[bgtest] 已存 {Path.GetFileName(path)} {bmp.PixelWidth}×{bmp.PixelHeight}");
    }

    private static BitmapSource BitmapSourceFrom(System.Drawing.Bitmap bmp)
        => BackdropSnapshot.ToBitmapSource(bmp);

    /// <summary>把整棵视觉树（背景 + 遮罩 + 图标 + 文字）渲染成位图</summary>
    private BitmapSource RenderRoot()
    {
        var w = Math.Max(1, (int)Math.Round(ActualWidth));
        var h = Math.Max(1, (int)Math.Round(ActualHeight));
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(Root);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>用 Image 控件的 HighQuality（Fant）缩放把缩略图放大到全屏，等价于窗口里的 GPU 放大</summary>
    private static BitmapSource UpscaleLikeScreen(BitmapSource src, int w, int h)
    {
        var img = new System.Windows.Controls.Image
        {
            Source = src,
            Stretch = Stretch.UniformToFill,
            Width = w,
            Height = h,
        };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        img.Measure(new System.Windows.Size(w, h));
        img.Arrange(new Rect(0, 0, w, h));
        img.UpdateLayout();

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(img);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>把底图和遮罩层合成成一张图，模拟用户实际看到的画面</summary>
    private static BitmapSource ComposeWithOverlay(BitmapSource src, int alpha, double vignette)
    {
        var w = src.PixelWidth;
        var h = src.PixelHeight;
        var rect = new Rect(0, 0, w, h);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(src, rect);
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)alpha, 0x10, 0x14, 0x1A)), null, rect);

            var vg = new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(0, 1),
            };
            vg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(0x38 * vignette), 0, 0, 0), 0));
            vg.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.26));
            vg.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.70));
            vg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(0x42 * vignette), 0, 0, 0), 1));
            dc.DrawRectangle(vg, null, rect);
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }
}
