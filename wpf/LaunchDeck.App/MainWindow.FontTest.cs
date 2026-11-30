using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace LaunchDeck;

/// <summary>
/// v2.0.3 标签字号自检（--fonttest）。
///
/// 字号合不合适没法自动断言，只能把同一屏在三档字号下各渲染一张摆出来比。
/// 三档：
///   1) 12 / 图块 136 / 148 —— v2.0.2 的现状（用户反馈"太小"）
///   2) 16 / 图块 156 / 154 —— 本版默认（图标 120 档）
///   3) 18 / 图块 164 / 162 —— 上限试探，用来确认 16 是不是还偏保守
///
/// 注意：RenderTargetBitmap 走灰度抗锯齿（拿不到 ClearType 子像素），
/// 出图上的笔画会比真机略细一点 —— 这里只用来比"相对大小"，绝对观感以实机为准。
/// </summary>
public partial class MainWindow
{
    private void RunFontTest()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(async () =>
        {
            // 等首屏图标解码与布局稳定，否则第一张会拍到空位
            await Task.Delay(700);

            var dir = App.BgTestOut is { Length: > 0 } d ? d : Environment.CurrentDirectory;
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex)
            {
                LogLaunch($"[fonttest] 无法创建输出目录 {dir}：{ex.Message}");
                System.Windows.Application.Current.Shutdown();
                return;
            }

            var trials = new (string name, double font, double tileW, double tileH)[]
            {
                ("01-old-12", 12, 104, 116),   // v2.0.2 现状：图标 + 16 宽、11~12 号字
                ("02-new-16", 16, 160, 122),   // 本版默认（图标 88 档）：吃满列宽、16 号字
                ("03-big-18", 18, 160, 125),   // 上限试探：18 号字，确认 16 是否还偏保守
            };

            try
            {
                // 先拍一张"当前发布参数"的真身（不覆盖任何属性），作为实机观感的凭据
                SavePng(CropTop(), Path.Combine(dir, "fonttest-00-current.png"));
                LogLaunch($"[fonttest] 当前生效：图标 {IconSize:F0} / 字号 {NameFontSize:F0} / 图块 {TileW:F0}×{TileH:F0}");

                foreach (var t in trials)
                {
                    NameFontSize = t.font;
                    TileW = t.tileW;
                    TileH = t.tileH;
                    await Task.Delay(220);   // 绑定传播 + 布局 + 文字重排
                    SavePng(CropTop(), Path.Combine(dir, $"fonttest-{t.name}.png"));
                }
                LogLaunch($"[fonttest] 图标 {IconSize:F0} 三档字号 12 / 16 / 18 已出图");
            }
            catch (Exception ex)
            {
                LogLaunch($"[fonttest] 渲染失败：{ex.Message}");
            }

            await Task.Delay(60);
            System.Windows.Application.Current.Shutdown();
        }));
    }

    /// <summary>只留上 62%（首两三行格子），够看清字号又不会生成几 MB 的整屏图</summary>
    private BitmapSource CropTop()
    {
        var full = RenderRoot();
        var h = Math.Max(1, (int)(full.PixelHeight * 0.62));
        return new CroppedBitmap(full, new Int32Rect(0, 0, full.PixelWidth, h));
    }
}
