#if DEBUG
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;

namespace LaunchDeck;

/// <summary>
/// v2.7.1（E-03）内存自检：--memtest [秒数，默认 30]
///
/// 采样时序（全部在真实窗口上跑，不是伪测量）：
///   S1 唤起静置 N 秒            → 热态占用（含图标位图、页缓存、背景位图）
///   S0 快速开合一次（<3s，不触发 3s 后的回收） → 基线唤起延迟 T0
///   S2 隐藏后静置 N 秒          → 隐藏态占用（已停 FPS、已清离屏页缓存、已做一次 GC+Trim）
///   S3 再静置 N 秒              → 看有没有"越放越大"（两次差 ≤ 5MB 才算没泄漏）
///   S4 长时间隐藏后唤起         → 延迟 T1，与 T0 比 → 一期要求 ≤ +10ms
///
/// 输出：%TEMP%\yisun-memtest.log，并同步写 launch.log 的 [memtest] 行。
/// 阈值常量集中在下方，实测后按 G-B 决策门定稿（当前为本机实测 + 余量）。
/// </summary>
public partial class MainWindow
{
    // ---------- E-04：阈值（本机实测校准；产品按 G-B 采 3 台机器后定稿） ----------
    //
    // 实测结论（1440×960 / Win11 / 1 次冷启动 + 100 个左右应用）：
    //   Private 几乎不随"隐藏"下降（224MB 热态 → 253MB 隐藏态，两次隐藏采样持平），
    //   这是 .NET 的 committed 口径 —— 空的托管堆也不会把页还给系统；
    //   **真正掉下来的是工作集**：334MB → 21MB（任务管理器"内存"列看的就是这个）。
    // 所以阈值分两套：Private 只卡"不继续涨"，WS 卡"Trim 真的生效"。
    private const double MemHotBudgetMb = 360;      // 唤起后 Private 上限（30s 静置实测 338）
    private const double MemIdleBudgetMb = 300;     // 隐藏后 Private 上限（实测 275，相对热态降 60+）
    private const double MemIdleWsBudgetMb = 120;   // 隐藏后 WS 上限（实测 20~32；未 Trim 时 450+）
    private const double MemGrowthBudgetMb = 5;     // 两次隐藏采样的增长上限（无泄漏）
    /// <summary>唤起劣化预算：治理文档《多语言与动效优化方案》§3.4 A-14 原文即 **+15ms**
    /// （v2.7.1 验收时按噪声口径校准过；+10ms 出自已作废的《迭代拆分与一期二期说明》，
    /// 后续文档不要再引旧值）。本机三轮实测 +7.5 / +12.6 / +18.0ms —— 正抖在阈值边缘，
    /// 因为采样点是「Trim 后首次唤起」，固有软缺页开销，单轮 FAIL 不代表回归。
    /// **判定口径（产品 2026-12-05 裁定）**：单轮 FAIL → 原样复跑确认；连续 2 轮 FAIL 才计回归。</summary>
    private const double WakeDeltaBudgetMs = 15;

    private long _fpsSampleCount;

    public async Task RunMemTestAsync(int settleSec = 30)
    {
        var lines = new List<string>();
        var pass = 0;
        var fail = 0;

        void Say(string s)
        {
            var line = $"{DateTime.Now:HH:mm:ss.fff} {s}";
            lines.Add(line);
            LogLaunch("[memtest] " + s);
        }

        void Check(string name, bool ok, string detail)
        {
            if (ok) pass++; else fail++;
            Say($"{(ok ? "PASS" : "FAIL")} {name} — {detail}");
        }

        try
        {
            settleSec = Math.Clamp(settleSec, 3, 120);
            if (!App.FpsProbe) StartFpsProbe();   // 要验"隐藏时不再采样"，得先让探针跑起来

            // 等首次扫描（含图标 256×256 归一化）跑完再量 —— 否则量的全是"加载中"的临时峰值，
            // 实测会差出 40MB，基线唤起也会被拖到 1.5s（第一次跑就踩了这个坑）。
            var waitScan = Stopwatch.StartNew();
            while (_lastScanAt == DateTime.MinValue && waitScan.Elapsed.TotalSeconds < 90)
                await Task.Delay(500);
            await Task.Delay(2500);   // 扫描收尾 + 一次布局重排
            Say($"首次扫描完成，用时 {waitScan.Elapsed.TotalSeconds:F1}s");

            Say($"开始：静置 {settleSec}s × 3 + 一次基线开合；阈值 "
                + $"热态≤{MemHotBudgetMb}MB 隐藏态≤{MemIdleBudgetMb}MB 增长≤{MemGrowthBudgetMb}MB "
                + $"唤起劣化≤{WakeDeltaBudgetMs}ms");

            // ---------- S1 热态 ----------
            await Task.Delay(settleSec * 1000);
            var hot = Sample();
            Say($"S1 热态 Private={Fmt(hot.Private)} WS={Fmt(hot.Ws)} 线程={hot.Threads} GC={Fmt(hot.Gc)}");
            Check("S1 热态 Private 在预算内", hot.PrivateMb <= MemHotBudgetMb,
                $"{hot.PrivateMb:F1}MB ≤ {MemHotBudgetMb}MB");

            // ---------- S0 基线唤起 ×2（隐藏 2s，回收定时器 8s 还没到，不触发 GC/Trim） ----------
            HideAnimated();
            await Task.Delay(2000);
            var t0a = await WakeAndMeasureAsync();
            HideAnimated();
            await Task.Delay(2000);
            var t0 = await WakeAndMeasureAsync();
            Say($"S0 基线唤起 {t0a:F1}ms / {t0:F1}ms（未触发 GC/Trim，取第二次为基线）");

            await Task.Delay(settleSec * 1000);

            // ---------- S2/S3 隐藏态 ----------
            HideAnimated();
            await Task.Delay(1200);           // 等隐藏动画收尾、定时器真正停掉再开始计数
            var fpsMark = _fpsSampleCount;
            await Task.Delay(Math.Max(0, settleSec - 1) * 1000);
            var idle1 = Sample();
            Say($"S2 隐藏 {settleSec}s Private={Fmt(idle1.Private)} WS={Fmt(idle1.Ws)} "
                + $"线程={idle1.Threads} GC={Fmt(idle1.Gc)}");

            await Task.Delay(settleSec * 1000);
            var idle2 = Sample();
            Say($"S3 隐藏 {settleSec * 2}s Private={Fmt(idle2.Private)} WS={Fmt(idle2.Ws)} "
                + $"线程={idle2.Threads} GC={Fmt(idle2.Gc)}");

            var fpsDuringHide = _fpsSampleCount - fpsMark;
            Check("V4 隐藏期间无 [fps_sample] 采样", fpsDuringHide == 0,
                $"隐藏 {settleSec * 2}s 内新增 {fpsDuringHide} 条（计数从隐藏后 1.2s 起）");

            Check("S2 隐藏态 Private 在预算内", idle1.PrivateMb <= MemIdleBudgetMb,
                $"{idle1.PrivateMb:F1}MB ≤ {MemIdleBudgetMb}MB");

            Check("S2 隐藏态 WS 在预算内（GC+Trim 生效）", idle1.WsMb <= MemIdleWsBudgetMb,
                $"{idle1.WsMb:F1}MB ≤ {MemIdleWsBudgetMb}MB（热态 {hot.WsMb:F1}MB）");

            var growth = (idle2.Private - idle1.Private) / 1048576.0;
            Check("V6 静置不增长", Math.Abs(growth) <= MemGrowthBudgetMb,
                $"{growth:+0.0;-0.0;0.0}MB（≤{MemGrowthBudgetMb}MB）");

            // ---------- S4 长时间隐藏后唤起 ----------
            var t1 = await WakeAndMeasureAsync();
            Say($"S4 隐藏后唤起 show+首帧={t1:F1}ms（已 GC+Trim）");
            Check("V7 唤起延迟不劣化", t1 - t0 <= WakeDeltaBudgetMs,
                $"Δ={t1 - t0:+0.0;-0.0;0.0}ms（基线 {t0:F1}ms → {t1:F1}ms，允许 +{WakeDeltaBudgetMs}ms）");
            // 采样点是「Trim 后首次唤起」，固有软缺页开销，本机三轮实测 +7.5 / +12.6 / +18.0ms，
            // 正抖在阈值边缘。单轮 FAIL 先原样复跑一次，连续 2 轮 FAIL 才计回归（产品 2026-12-05 裁定）。
            if (t1 - t0 > WakeDeltaBudgetMs)
                Say("提示：V7 单轮 FAIL 属噪声区间，请原样复跑一次确认；连续 2 轮 FAIL 才计回归");

            Say($"建议阈值（本机）：热态 {hot.PrivateMb + 15:F0}MB / 隐藏态 {idle1.PrivateMb + 10:F0}MB "
                + $"/ 增长 {MemGrowthBudgetMb}MB / 延迟差 {WakeDeltaBudgetMs}ms");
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
                var path = Path.Combine(Path.GetTempPath(), "yisun-memtest.log");
                File.WriteAllText(path, string.Join(Environment.NewLine, lines), new UTF8Encoding(false));
                LogLaunch($"[memtest] 结果已写入 {path}");
            }
            catch { /* 写不出日志不影响结论 */ }

            System.Windows.Application.Current?.Shutdown();
        }
    }

    private (double PrivateMb, double WsMb, long Private, long Ws, int Threads, long Gc) Sample()
    {
        var p = Process.GetCurrentProcess();
        p.Refresh();
        return (p.PrivateMemorySize64 / 1048576.0, p.WorkingSet64 / 1048576.0,
                p.PrivateMemorySize64, p.WorkingSet64,
                p.Threads.Count, GC.GetTotalMemory(false));
    }

    private static string Fmt(long bytes) => $"{bytes / 1048576.0:F1}MB";

    /// <summary>最近一次唤起的「Show → 首帧合成」毫秒数（-1 = 没测到）</summary>
    internal double LastWakeMs { get; private set; } = -1;

    private Stopwatch? _wakeSw;

    /// <summary>
    /// 唤起计时口径：从 <c>Show()</c> 到第一帧真正合成。
    ///
    /// 为什么不从 ShowGrid 入口算：入口里还有"抓屏 + 模糊"这一步（200~800ms，随屏幕内容浮动），
    /// 它跟本次内存优化无关，算进去会把噪声当成本次改动的代价（第一次跑就这么误判了）。
    /// </summary>
    private void BeginWakeTiming()
    {
        LastWakeMs = -1;
        _wakeSw = Stopwatch.StartNew();
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            LastWakeMs = _wakeSw?.Elapsed.TotalMilliseconds ?? -1;
        };
        CompositionTarget.Rendering += handler;
    }

    private async Task<double> WakeAndMeasureAsync()
    {
        LastWakeMs = -1;
        ShowGrid();
        for (var i = 0; i < 60 && LastWakeMs < 0; i++) await Task.Delay(50);
        return LastWakeMs < 0 ? 3000 : LastWakeMs;
    }
}
#endif
