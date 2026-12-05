using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.8.0（方案《多语言与动效优化》v1.0 §3 / A-10~A-16）：唤起与消失的"质感"。
///
/// 改动只在"观感层"，三条红线不碰：
///   ① 总时长守 180 / 120ms（FR-67：退出 ≤ 进入）；
///   ② 只做 opacity + scale 两种合成属性，不挂 BitmapCache（A-15，全屏位图约 22MB）；
///   ③ 系统「减少动态效果」开着时整段降级为纯淡入淡出 80ms（A-13）。
///
/// 缩放为什么不用 BackEase：BackEase 的过冲量与"位移区间长度"成正比，
/// 0.96 → 1.0 只有 0.04 的行程，amplitude 再大峰值也就 1.005 上下，肉眼看不见。
/// 这里改成显式三段关键帧（0.96 → 1.03 → 1.0），峰值写死在常量里，
/// 既看得见"轻轻一弹"，又能被 --animeTest 直接断言（≤ 1.06）。
/// 峰值定 1.03（产品 2026-12-05 裁定）：运动感知下限约 2% 过冲，1.012 只有 1.2%、
/// 持续 70ms，真机上大概率看不出"弹"，等于这轮白做；1.03 明显可感仍是轻微弹性，
/// 离 1.06 红线还有余量。窗口四周留白 ≥ 24DIP，3% 过冲（1440 屏约 21px）不会切到图标。
/// </summary>
public partial class MainWindow
{
    // ---- 可测常量：--animeTest 逐条断言，不要改成内联字面量 ----
    /// <summary>唤起起始缩放</summary>
    internal const double WakeScaleFrom = 0.96;
    /// <summary>唤起峰值缩放（A-10 上限 1.06；1.03 = 过冲 3%，可感但轻微）</summary>
    internal const double WakeScalePeak = 1.03;
    /// <summary>冲顶时刻（占总 180ms 的 61%，前快后慢 = 弹出感）</summary>
    internal const int WakePeakAtMs = 110;
    /// <summary>A-16 硬上限：任何情况下峰值不得超过这个数</summary>
    internal const double WakeScaleCeiling = 1.06;
    /// <summary>单个图标淡入时长</summary>
    internal const int StaggerItemMs = 96;
    /// <summary>行与行之间的错峰步长（会被自动压缩，保证总时长 ≤ 180ms）</summary>
    internal const int StaggerRowStepMs = 12;
    /// <summary>系统减动效时的纯淡入淡出时长</summary>
    internal const int ReduceMotionMs = 80;
    /// <summary>消失时的轻微缩小终点（A-12）</summary>
    internal const double HideScaleTo = 0.985;

    private System.Windows.Threading.DispatcherTimer? _staggerReset;
    private readonly List<FrameworkElement> _staggerTiles = new();
    /// <summary>最近一次错峰的总时长（ms），自检与日志读它</summary>
    private int _staggerLastTotalMs;

    // ---- 纯函数：时长口径抽出来，--animeTest 断言的就是运行时真正用的那套算法 ----

    internal static int WakeDurationMs(bool reduceMotion)
        => reduceMotion ? ReduceMotionMs : DesignTokens.MotionWake;

    internal static int HideDurationMs(bool reduceMotion)
        => reduceMotion ? ReduceMotionMs : DesignTokens.MotionHide;

    /// <summary>行间步长：行数多时自动压缩，保证「末行 delay + 单项时长」不超过 180ms（RK-A1）</summary>
    internal static int StaggerStepMs(int rows)
    {
        if (rows <= 1) return 0;
        var budget = DesignTokens.MotionWake - StaggerItemMs;
        return Math.Min(StaggerRowStepMs, Math.Max(0, budget / (rows - 1)));
    }

    /// <summary>错峰总时长（首帧到最后一行出现）</summary>
    internal static int StaggerTotalMs(int rows) => (Math.Max(1, rows) - 1) * StaggerStepMs(rows) + StaggerItemMs;

    /// <summary>唤起动效：淡入 180ms + 轻微弹性缩放 + 图标错峰浮现。</summary>
    private void PlayWakeMotion()
    {
        Root.BeginAnimation(OpacityProperty, null);
        Root.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);

        // A-13：系统「减少动态效果」→ 纯淡入淡出，不缩放、不错峰
        if (_reduceMotion)
        {
            Root.RenderTransform = Transform.Identity;
            Root.Opacity = 0;
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
                TimeSpan.FromMilliseconds(ReduceMotionMs)) { EasingFunction = EaseOutQuart() });
            return;
        }

        var total = TimeSpan.FromMilliseconds(DesignTokens.MotionWake);

        // 整窗：淡入
        Root.Opacity = 0;
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, total) { EasingFunction = EaseOutQuart() });

        // 整窗：0.96 →(110ms) 峰值 →(70ms) 1.0（峰值见 WakeScalePeak，当前 1.03）
        var rise = new ScaleTransform(WakeScaleFrom, WakeScaleFrom);
        Root.RenderTransform = rise;
        var kf = new DoubleAnimationUsingKeyFrames { Duration = total, FillBehavior = FillBehavior.HoldEnd };
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(WakeScaleFrom, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(WakeScalePeak,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(WakePeakAtMs)), EaseOutQuart()));
        kf.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(total),
            new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        rise.BeginAnimation(ScaleTransform.ScaleXProperty, kf);
        rise.BeginAnimation(ScaleTransform.ScaleYProperty, kf.Clone());
    }

    /// <summary>A-11：按"行"错峰浮现。行内同时出现、行间错开，总时长恒定 ≤ 180ms。</summary>
    private void PlayStagger(ItemsControl page)
    {
        _staggerLastTotalMs = 0;
        if (_reduceMotion)                                // A-13：降级路径
        {
            StopStaggerReset();                           // 切换减动效时把上一轮的错峰立即收干净
            ResetStaggerTiles();
            return;
        }
        if (page.Visibility != Visibility.Visible) return;

        var tiles = PageTiles(page).ToList();
        if (tiles.Count == 0) return;

        var cols = Math.Max(1, _cols);
        var rows = (tiles.Count + cols - 1) / cols;
        var step = StaggerStepMs(rows);                  // RK-A1 兜底在纯函数里

        StopStaggerReset();                              // 上一次错峰还没收尾就被再次唤起
        _staggerTiles.Clear();

        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i].Tile;
            var delay = (i / cols) * step;
            var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(StaggerItemMs))
            {
                BeginTime = TimeSpan.FromMilliseconds(delay),
                EasingFunction = EaseOutQuart(),
                FillBehavior = FillBehavior.HoldEnd
            };
            tile.BeginAnimation(OpacityProperty, null);
            tile.Opacity = 0;                            // delay 期间保持透明（否则会先亮一下）
            tile.BeginAnimation(OpacityProperty, anim);
            _staggerTiles.Add(tile);
        }

        _staggerLastTotalMs = StaggerTotalMs(rows);
        LogLaunch($"[motion] 唤起错峰：{tiles.Count} 项 / {rows} 行 / 步长 {step}ms / 总时长 {_staggerLastTotalMs}ms");

        // 收尾只用一个定时器（不挂 40 个 Completed）：清动画回 1，防止被打断后停在半透明
        _staggerReset = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(_staggerLastTotalMs + 60)
        };
        _staggerReset.Tick += (_, _) => { StopStaggerReset(); ResetStaggerTiles(); };
        _staggerReset.Start();
    }

    private void StopStaggerReset()
    {
        if (_staggerReset is null) return;
        _staggerReset.Stop();
        _staggerReset = null;
    }

    private void ResetStaggerTiles()
    {
        foreach (var t in _staggerTiles)
        {
            if (Math.Abs(t.Opacity - 1) < 0.001 && t.HasAnimatedProperties) continue;
            t.BeginAnimation(OpacityProperty, null);
            t.Opacity = 1;
        }
        _staggerTiles.Clear();
    }

    /// <summary>A-12：消失 120ms 淡出 + 轻微缩小（1 → 0.985）；完成回调里真正 Hide。</summary>
    private void PlayHideMotion(Action completed)
    {
        var ms = HideDurationMs(_reduceMotion);
        var dur = TimeSpan.FromMilliseconds(ms);

        StopStaggerReset();          // 若正处在错峰途中，别让残留动画把图标留在半透明
        ResetStaggerTiles();

        var fade = new DoubleAnimation(1, 0, dur)
        {
            EasingFunction = _reduceMotion ? EaseOutQuart() : EaseInQuart()
        };
        fade.Completed += (_, _) => completed();
        Root.BeginAnimation(OpacityProperty, fade);

        if (_reduceMotion) return;   // A-13：减动效时不做缩放

        if (Root.RenderTransform is not ScaleTransform st)
        {
            st = new ScaleTransform(1, 1);
            Root.RenderTransform = st;
        }
        st.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(1, HideScaleTo, dur) { EasingFunction = EaseInQuart() });
        st.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(1, HideScaleTo, dur) { EasingFunction = EaseInQuart() });
    }
}
