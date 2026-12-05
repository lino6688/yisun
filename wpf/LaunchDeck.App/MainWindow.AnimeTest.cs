#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.8.0（A-16）动效自检：--animetest
///
/// 只断言"能被机器判定的部分"——时长、峰值、降级路径、有没有偷偷挂全屏位图：
///   T1 A-10 唤起时长 180ms / 减动效 80ms
///   T2 A-10 缩放峰值 ≤ 1.06 且确实有弹性（> 1.0）
///   T3 A-11 错峰总时长 ≤ 180ms（1~12 行全覆盖）
///   T4 A-12 消失时长 ≤ 120ms 且 ≤ 唤起时长（FR-67）
///   T5 A-13 减动效降级：无 scale、无错峰
///   T6 A-15 没有全屏位图缓存
///   T7 真实跑一遍唤起动效：动画确实挂在 Root / 容器上 + 挂载耗时（A-14 参考值）
///
/// "好不好看"不在这里判（RK-A3：那是真人盲测的事），这里只保证不越过红线。
/// </summary>
public partial class MainWindow
{
    public async Task RunAnimeTestAsync()
    {
        var lines = new List<string>();
        var pass = 0;
        var fail = 0;

        void Say(string s)
        {
            var line = $"{DateTime.Now:HH:mm:ss.fff} {s}";
            lines.Add(line);
            LogLaunch("[animetest] " + s);
        }

        void Check(string name, bool ok, string detail)
        {
            if (ok) pass++; else fail++;
            Say($"{(ok ? "PASS" : "FAIL")} {name} — {detail}");
        }

        try
        {
            // 等首次扫描把图块铺出来，否则测的是一个空网格
            var wait = Stopwatch.StartNew();
            while (_lastScanAt == DateTime.MinValue && wait.Elapsed.TotalSeconds < 60) await Task.Delay(400);
            await Task.Delay(900);
            Say($"开始：页面 {_pageCount} 页 / {_cols} 列 × {_rows} 行 / 当前页 {_currentPage + 1}");

            // ---------- T1 时长 ----------
            Check("T1a 唤起时长 180ms",
                WakeDurationMs(false) == 180,
                $"{WakeDurationMs(false)}ms（DesignTokens.MotionWake={DesignTokens.MotionWake}）");
            Check("T1b 减动效唤起 80ms",
                WakeDurationMs(true) == 80,
                $"{WakeDurationMs(true)}ms");

            // ---------- T2 峰值 ----------
            var peak = Math.Max(WakeScaleFrom, WakeScalePeak);
            Check("T2a 缩放峰值 ≤ 1.06",
                peak <= WakeScaleCeiling + 1e-9,
                $"peak={peak:0.000} ≤ {WakeScaleCeiling:0.00}");
            Check("T2b 确实有弹性（峰值 > 1.0）",
                WakeScalePeak > 1.0 && WakeScaleFrom < 1.0,
                $"{WakeScaleFrom:0.000} → {WakeScalePeak:0.000} → 1.000");

            // ---------- T3 错峰总时长 ----------
            var worst = 0;
            var worstRows = 1;
            for (var r = 1; r <= 12; r++)
            {
                var total = StaggerTotalMs(r);
                if (total > worst) { worst = total; worstRows = r; }
            }
            Check("T3 错峰总时长 ≤ 180ms（1~12 行）",
                worst <= DesignTokens.MotionWake,
                $"最差 {worst}ms（{worstRows} 行，步长 {StaggerStepMs(worstRows)}ms）");

            // ---------- T4 消失时长 ----------
            Check("T4 消失 ≤ 120ms 且 ≤ 唤起（FR-67）",
                HideDurationMs(false) <= 120 && HideDurationMs(false) <= WakeDurationMs(false),
                $"{HideDurationMs(false)}ms ≤ 120 / ≤ {WakeDurationMs(false)}ms");

            // ---------- T6 无全屏位图缓存（先测，避免被 T7 的动画影响） ----------
            var rootCache = Root.CacheMode;
            Check("T6 整窗没有 BitmapCache（A-15）",
                rootCache is null,
                rootCache is null ? "Root.CacheMode=null" : $"Root.CacheMode={rootCache.GetType().Name}");

            // ---------- T7 真跑一遍（正常路径） ----------
            var sw = Stopwatch.StartNew();
            PlayWakeMotion();
            var wakeMs = sw.Elapsed.TotalMilliseconds;
            var scale = Root.RenderTransform as ScaleTransform;
            Check("T7a 唤起：整窗淡入动画已挂载",
                Root.HasAnimatedProperties,
                $"Root.HasAnimatedProperties={Root.HasAnimatedProperties}");
            Check("T7b 唤起：缩放走 ScaleTransform 且已挂动画",
                scale is not null && scale.HasAnimatedProperties,
                scale is null ? "RenderTransform 不是 ScaleTransform" : $"ScaleX={scale.ScaleX:0.000}");

            sw.Restart();
            PlayStagger(ActivePage);
            var staggerMs = sw.Elapsed.TotalMilliseconds;
            Check("T7c 错峰已铺设且总时长守预算",
                _staggerTiles.Count > 0 && _staggerLastTotalMs > 0 && _staggerLastTotalMs <= DesignTokens.MotionWake,
                $"{_staggerTiles.Count} 项 / {_staggerLastTotalMs}ms");
            // A-14：这里只给参考值 —— 硬判据是 --memtest 的「Show → 首帧」差值
            Say($"INFO 动效挂载耗时：整窗 {wakeMs:F2}ms / 错峰 {staggerMs:F2}ms"
                + (staggerMs > 10 ? "（>10ms，唤起延迟若超标优先削这里）" : "（可忽略）"));

            // ---------- T5 降级路径 ----------
            var saved = _reduceMotion;
            try
            {
                _reduceMotion = true;
                PlayWakeMotion();
                var degradedScale = Root.RenderTransform is ScaleTransform st && st.HasAnimatedProperties;
                var degradedStaggerTotal = StaggerTotalMs(0);
                PlayStagger(ActivePage);
                var noStagger = _staggerLastTotalMs == 0 && _staggerTiles.Count == 0;
                Check("T5 减动效降级：无 scale、无错峰",
                    !degradedScale && noStagger && WakeDurationMs(true) == 80,
                    $"scale={(degradedScale ? "on" : "off")} stagger={(noStagger ? "none" : "present")} 时长={WakeDurationMs(true)}ms"
                    + $"（StaggerTotalMs(0)={degradedStaggerTotal}）");
            }
            finally
            {
                _reduceMotion = saved;
                ResetStaggerTiles();
                PlayWakeMotion();   // 复原成正常观感，便于同时截图
            }

            Say($"汇总：PASS {pass} / FAIL {fail}");
        }
        catch (Exception ex)
        {
            fail++;
            Say($"FAIL 自检异常 — {ex.GetType().Name}: {ex.Message}");
            Say($"汇总：PASS {pass} / FAIL {fail}");
        }
        finally
        {
            try
            {
                var path = Path.Combine(Path.GetTempPath(), "yisun-animetest.log");
                File.WriteAllText(path, string.Join(Environment.NewLine, lines), new UTF8Encoding(false));
                LogLaunch($"[animetest] 结果已写入 {path}");
            }
            catch { /* 写不出日志不影响结论 */ }

            System.Windows.Application.Current?.Shutdown();
        }
    }
}
#endif
