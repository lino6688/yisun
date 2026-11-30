using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LaunchDeck.Models;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.0 T3：让位位移走弹簧，而不是固定时长的缓动。
///
/// 旧做法 AnimateShift = DoubleAnimation(X → dx, 160ms, ease-out-quart)：
/// 目标是"跳变"的，每次落点变化都从当前值重新起一段，速度被重置为 0 ——
/// 快速划过一排图标时，每个图标都会"起步顿一下"，看起来是各自独立的滑动，
/// 而不是被一股力推开的整体。
///
/// 弹簧：给每个轴维护 (x, v, target)，每帧积分 a = ω²(target−x) − 2ζω·v。
/// 目标中途变化时速度是连续的 —— 这正是 Flare 那种"有重量"的来源。
/// 参数取 ζ=0.8（约 1.5% 过冲，够有弹性又不晃）、ω 由原时长反推（4.2 / 秒数）。
///
/// 数值稳定：固定子步长 1/480 秒积分（ω=26 时 ωh≈0.054，远小于显式欧拉的稳定界 2），
/// 掉帧只影响补的步数，不会把位置算飞。
/// </summary>
public partial class MainWindow
{
    private sealed class SpringAxis
    {
        public double X;        // 当前位移
        public double V;        // 速度（px/s）
        public double Target;   // 目标位移
    }

    private sealed class SpringPair
    {
        public readonly SpringAxis Ax = new();
        public readonly SpringAxis Ay = new();
        public int Token;       // 降档令牌（FR-62/63：位移期挂位图缓存）
        public bool Seeded;     // 首次参与时用图块当前位移做起点
    }

    private readonly Dictionary<FrameworkElement, SpringPair> _springs = new();
    private bool _springLoopRunning;
    private TimeSpan _springLastTick = TimeSpan.MinValue;

    /// <summary>弹簧角频率：由原缓动时长反推（4.2 / 秒数），160ms → ≈26 rad/s</summary>
    private static double SpringOmega(int ms) => 4.2 / Math.Max(0.05, ms / 1000.0);

    /// <summary>阻尼比：0.8 ≈ 1.5% 过冲（有弹性、不晃）</summary>
    private const double SpringZeta = 0.8;

    /// <summary>让位位移的目标（可打断：目标变了就地续接，速度不重置）</summary>
    private void SpringShiftTo(FrameworkElement fe, double dx, double dy, int ms = DesignTokens.MotionBase)
    {
        var v = VisualOf(fe);
        if (!_springs.TryGetValue(fe, out var s))
        {
            s = new SpringPair();
            _springs[fe] = s;
            s.Token = BeginAnimDegraded(fe, 420);
        }
        if (!s.Seeded)
        {
            // 起点取"现在画面上的位置"，而不是 0 —— 上一段动画（或动画中途赋值）可能还没走完。
            // 先读动画值，再摘动画（否则摘掉的一瞬间会跳回基值），最后把值钉成当前值。
            s.Ax.X = v.Shift.X;
            s.Ay.X = v.Shift.Y;
            v.Shift.BeginAnimation(TranslateTransform.XProperty, null);
            v.Shift.BeginAnimation(TranslateTransform.YProperty, null);
            v.Shift.X = s.Ax.X;
            v.Shift.Y = s.Ay.X;
            s.Seeded = true;
        }
        s.Ax.Target = dx;
        s.Ay.Target = dy;
        _springMs = ms;
        StartSpringLoop();
    }

    private int _springMs = DesignTokens.MotionBase;

    private void StartSpringLoop()
    {
        if (_springLoopRunning) return;
        _springLoopRunning = true;
        _springLastTick = TimeSpan.MinValue;
        CompositionTarget.Rendering += SpringTick;
    }

    private void SpringTick(object? sender, EventArgs e)
    {
        var rt = (e as RenderingEventArgs)?.RenderingTime ?? TimeSpan.Zero;
        if (rt == _springLastTick) return;
        var dt = _springLastTick == TimeSpan.MinValue ? 1.0 / 60 : (rt - _springLastTick).TotalSeconds;
        _springLastTick = rt;
        dt = Math.Clamp(dt, 0.001, 0.06);

        var omega = SpringOmega(_springMs);
        var c = 2 * SpringZeta * omega;
        const double h = 1.0 / 480;
        var steps = Math.Clamp((int)Math.Ceiling(dt / h), 1, 32);

        var anyActive = false;
        foreach (var (fe, s) in _springs.ToList())
        {
            if (!fe.IsVisible && fe.Opacity <= 0)
            {
                _springs.Remove(fe);
                continue;
            }
            var active = Integrate(s.Ax, omega, c, steps, h)
                       | Integrate(s.Ay, omega, c, steps, h);
            if (!active)
            {
                // 双轴都到位：吸附到目标，摘降档，退出这一项
                s.Ax.X = s.Ax.Target;
                s.Ay.X = s.Ay.Target;
                s.Ax.V = s.Ay.V = 0;
                ApplyShift(fe, s);
                EndAnimDegradedIfToken(fe, s.Token);
                _springs.Remove(fe);
                continue;
            }
            anyActive = true;
            ApplyShift(fe, s);
        }

        if (!anyActive && _springs.Count == 0)
        {
            CompositionTarget.Rendering -= SpringTick;
            _springLoopRunning = false;
        }
    }

    /// <summary>单轴积分：返回是否还在动</summary>
    private static bool Integrate(SpringAxis a, double omega, double c, int steps, double h)
    {
        for (var i = 0; i < steps; i++)
        {
            var acc = omega * omega * (a.Target - a.X) - c * a.V;
            a.V += acc * h;
            a.X += a.V * h;
        }
        // 到位判定用"位移 < 0.4px 且速度 < 8px/s"：0.4px 在 2 倍缩放下也不可见
        return Math.Abs(a.Target - a.X) > 0.4 || Math.Abs(a.V) > 8;
    }

    private void ApplyShift(FrameworkElement fe, SpringPair s)
    {
        if (!TileVisuals.TryGetValue(fe, out var v)) return;
        // 只在变化超过 0.05px 时写，避免同一帧内无谓的属性通知
        if (Math.Abs(v.Shift.X - s.Ax.X) > 0.05) v.Shift.X = s.Ax.X;
        if (Math.Abs(v.Shift.Y - s.Ay.X) > 0.05) v.Shift.Y = s.Ay.X;
    }

    /// <summary>立即停掉某个图块的弹簧（结构变化 / 拖拽结束）</summary>
    private void StopSpring(FrameworkElement fe)
    {
        if (!_springs.TryGetValue(fe, out var s)) return;
        EndAnimDegradedIfToken(fe, s.Token);
        _springs.Remove(fe);
    }

    /// <summary>清空所有弹簧（重排/翻页/收尾）</summary>
    private void StopAllSprings()
    {
        foreach (var (fe, s) in _springs.ToList())
        {
            EndAnimDegradedIfToken(fe, s.Token);
            if (TileVisuals.TryGetValue(fe, out var v))
            {
                v.Shift.BeginAnimation(TranslateTransform.XProperty, null);
                v.Shift.BeginAnimation(TranslateTransform.YProperty, null);
                v.Shift.X = 0;
                v.Shift.Y = 0;
            }
        }
        _springs.Clear();
        if (_springLoopRunning)
        {
            CompositionTarget.Rendering -= SpringTick;
            _springLoopRunning = false;
        }
    }

    // ---------------- 结构变化后的"补齐位移"动效（v2.0.4 / BUG-006） ----------------

    /// <summary>补齐滑入的时长。一次拖拽内所有让位共用一个时长（240ms，v2.0.5 手感），
    /// 被挤图标链式顺移、同步到位 —— 时长不一致会看起来"一个接一个追上"。</summary>
    private const int ReflowMs = 240;

    /// <summary>
    /// 结构变化（并入/合并成文件夹、删除）之前拍一张"条目 → 本页格位序号"的快照。
    /// 只记当前可见页：其他页的补齐是后台发生的，用户看不见，不需要也不该做动画。
    /// </summary>
    private Dictionary<AppEntry, int> SnapshotPageOrder()
    {
        var map = new Dictionary<AppEntry, int>();
        if (_cols <= 0 || _rows <= 0) return map;
        var pageSize = _cols * _rows;
        var start = _currentPage * pageSize;
        var end = Math.Min(_slots.Count, start + pageSize);
        for (var i = start; i < end; i++)
        {
            var slot = _slots[i];
            if (slot.Kind == "hole") continue;
            map[slot] = i - start;
        }
        return map;
    }

    /// <summary>
    /// 补齐位移的动效。
    ///
    /// 问题：格位容器是复用的（第 i 格永远用第 i 个 Border），条目前移一格后
    /// 变成"同一位置换了内容"——布局层面没有任何位移，所以旧实现看起来是瞬间跳变，
    /// 用户描述为"其他应用补位时没有动效，像闪了一下"。
    ///
    /// 做法：把已经落在新格位上的图块**先钉回旧格位**（写 Shift 位移 = 新旧坐标差），
    /// 再交给弹簧滑到 0。因为所有前移的图块同时被钉住再同时松开，
    /// 视觉上就是"整排图标一起往前推一格"，与拖拽让位用的是同一套弹簧手感。
    ///
    /// 跨行回绕的例外：每抽掉一个图标，会有一个图标从"下一行的行首"挪到"上一行的行尾"，
    /// 直线滑过去等于横穿整个网格（实测 1080px，非常难看）。这类只做淡入 ——
    /// 它本来就在换行，用户预期是"重新排到那儿"而不是"飞过去"。
    ///
    /// 早退条件：reduce-motion（无障碍）、没有位移、图块还没物化（PageTiles 取不到）。
    /// </summary>
    private void AnimateReflowFrom(Dictionary<AppEntry, int>? before)
    {
        if (before is null || before.Count == 0) return;
        if (_reduceMotion || _cols <= 0 || _rows <= 0) return;

        var pageSize = _cols * _rows;
        var page = ActivePage;
        if (page is null) return;
        page.UpdateLayout();

        // 判定"相邻位移"的容差：一格半。超过这个量说明发生了换行回绕
        var maxSlideX = CellW * 1.6;
        var maxSlideY = CellH * 1.6;

        var moving = new List<(FrameworkElement Tile, double Dx, double Dy)>();
        var wrapping = new List<FrameworkElement>();
        foreach (var (slot, tile) in PageTiles(page).ToList())
        {
            var e = slot.Current;
            if (e is null || e.Kind == "hole") continue;
            if (_skipReflowEntry is not null && ReferenceEquals(e, _skipReflowEntry)) continue; // 交给松手快落
            if (!before.TryGetValue(e, out var oldIdx)) continue; // 新出现的（如刚建的文件夹）不动
            var abs = _slots.IndexOf(e);
            if (abs < 0) continue;
            var newIdx = abs - _currentPage * pageSize;
            if (newIdx < 0 || newIdx == oldIdx) continue;
            var dx = (oldIdx % _cols - newIdx % _cols) * CellW;
            var dy = (oldIdx / _cols - newIdx / _cols) * CellH;
            if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5) continue;
            if (Math.Abs(dx) > maxSlideX || Math.Abs(dy) > maxSlideY) wrapping.Add(tile);
            else moving.Add((tile, dx, dy));
        }
        if (moving.Count == 0 && wrapping.Count == 0) return;

        // v2.2.0（方案 v1.0 / 规则 6）：拖动中网格是冻结的，所以这一次补位就是用户看到的
        // **唯一一次**重排 —— 必须整批启动、同一手感，不能分步挤。被拖的那枚由 AnimateDropLand
        // 从落指处 130ms 收到新格位，其余图块在 240ms 内一起滑到新格位。

        foreach (var (tile, dx, dy) in moving)
        {
            StopSpring(tile);                 // 有残留弹簧先摘掉，否则起点会取到旧值
            var v = VisualOf(tile);
            v.Shift.BeginAnimation(TranslateTransform.XProperty, null);
            v.Shift.BeginAnimation(TranslateTransform.YProperty, null);
            v.Shift.X = dx;                   // 钉到旧格位（弹簧的起点取当前位移）
            v.Shift.Y = dy;
            SpringShiftTo(tile, 0, 0, ReflowMs);
        }
        foreach (var tile in wrapping)
        {
            // 换行回绕：不飞，只在落点上淡入
            tile.BeginAnimation(OpacityProperty, null);
            tile.Opacity = 0;
            tile.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1,
                TimeSpan.FromMilliseconds(MotionMs(180))) { EasingFunction = EaseOutQuart() });
        }
        LogLaunch($"[动效] 补齐位移：{moving.Count} 个图块滑入"
            + (wrapping.Count > 0 ? $" / {wrapping.Count} 个换行回绕改为淡入" : "")
            + $"（{string.Join(" / ", moving.Take(4).Select(m => $"{m.Dx:F0},{m.Dy:F0}"))}）");
    }

    /// <summary>
    /// v2.1.3 松手快落：被拖的那个图块**从松手点**收到新格位，而不是从拖动起点。
    ///
    /// 旧路径 = 落库 → 重建 → FLIP 把它钉回旧格位 → 240ms 弹簧滑过去：
    /// 用户手上停在右边，图标却从左边划过来，像"刚才那次拖拽被撤销了再重放一遍"。
    /// 现在只改起点（松手时幽灵左上角）+ 缩短时长（130ms、无过冲），其余图块照常让位。
    /// </summary>
    private const int DropLandMs = 130;

    private void AnimateDropLand(AppEntry entry)
    {
        if (_dropLandFrom is not { } from || _reduceMotion) return;
        var page = ActivePage;
        if (page is null) return;
        page.UpdateLayout();

        FrameworkElement? target = null;
        foreach (var (slot, t) in PageTiles(page).ToList())
        {
            if (!ReferenceEquals(slot.Current, entry)) continue;
            target = t;
            break;
        }
        if (target is null) return;   // 被并进文件夹 / 落到别的页：不需要这一层

        var img = FindVisualChild<System.Windows.Controls.Image>(target);
        var anchor = img ?? (FrameworkElement)target;
        if (anchor.ActualWidth <= 0) return;
        var landed = anchor.TranslatePoint(new System.Windows.Point(0, 0), PageHost);
        var hostOffset = PageHost.TranslatePoint(new System.Windows.Point(0, 0), Root);
        var dx = from.X - hostOffset.X - landed.X;
        var dy = from.Y - hostOffset.Y - landed.Y;
        if (Math.Abs(dx) < 1 && Math.Abs(dy) < 1) return;

        StopSpring(target);
        var v = VisualOf(target);
        v.Shift.BeginAnimation(TranslateTransform.XProperty, null);
        v.Shift.BeginAnimation(TranslateTransform.YProperty, null);
        v.Shift.X = dx;
        v.Shift.Y = dy;
        var dur = TimeSpan.FromMilliseconds(DropLandMs);
        v.Shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(dx, 0, dur) { EasingFunction = EaseOutQuart() });
        v.Shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(dy, 0, dur) { EasingFunction = EaseOutQuart() });
        LogLaunch($"[动效] '{entry.Name}' 松手快落：从落指处 ({dx:F0},{dy:F0}) 收到格位，{DropLandMs}ms");
    }
}
