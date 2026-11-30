namespace LaunchDeck.Services;

/// <summary>
/// 设计令牌：把动效时长、圆角、材质透明度收成一组常量，取值域对齐 Win11 Fluent
/// （WinUI 3 的 fast / normal / emphasized 三档，以及 4/8/12/16 的圆角阶）。
/// 之前这些数字散落在各处、每处凭手感写，改起来互相打架；集中后动效节奏统一，
/// 也方便以后整体调"更快 / 更慢"。
/// </summary>
public static class DesignTokens
{
    // ---- 动效时长（ms）—— PRD v1.1 FR-67 分级表：按交互类型取值，退出 ≤ 进入 ----
    /// <summary>即时反馈：悬停缩放回落、让位滑动等常规过渡（Fluent normal 档收紧）</summary>
    public const int MotionFast = 100;
    /// <summary>常规过渡：让位滑动、显隐淡入、状态复位（Fluent normal 档收紧）</summary>
    public const int MotionBase = 160;
    /// <summary>重点转场（旧引用兼容；新调用请用下面的分级常量）</summary>
    public const int MotionEmphasized = 200;
    // FR-67 分级常量
    /// <summary>悬停反馈 100–120ms</summary>
    public const int MotionHover = 110;
    /// <summary>按压按下 90ms（ease-out）—— I-1 ①</summary>
    public const int MotionPress = 70;
    /// <summary>松手/取消回弹 160ms（ease-out-back 轻过冲）</summary>
    public const int MotionRelease = 160;
    /// <summary>翻页 260–320ms（取中值）</summary>
    public const int MotionPage = 300;
    /// <summary>文件夹展开 220–260ms（取中值）；关闭 ≤ 进入</summary>
    public const int MotionFolder = 240;
    /// <summary>唤起（保持不变）</summary>
    public const int MotionWake = 180;
    /// <summary>隐藏（保持不变）</summary>
    public const int MotionHide = 120;
    /// <summary>FR-66 弹性过冲：文件夹展开 0.55→1.0 的 BackEase 幅度。
    /// PRD 建议 0.25–0.35，但 0.45 的行程会冲到 1.11+，超过"缩放上限 1.06"，
    /// 按上限反推：1 + 0.45×0.13 ≈ 1.059。</summary>
    public const double OvershootOpen = 0.13;
    /// <summary>FR-66 合并预览弹出 0.86→1.0 的 BackEase 幅度（峰值 ≈1.035 &lt; 1.06）</summary>
    public const double OvershootPop = 0.25;
    /// <summary>FR-69 松手回弹的轻过冲幅度（ease-out-back）</summary>
    public const double OvershootRelease = 0.15;

    // ---- 圆角（DIP）----
    public const double RadiusSmall = 8;    // 菜单项 / 小气泡
    public const double RadiusMedium = 12;  // 占位图标、菜单面板
    public const double RadiusLarge = 16;   // 拖拽幽灵
    public const double RadiusChip = 20;    // 搜索框胶囊

    // ---- 材质透明度（0-1，黑色洗色层）----
    /// <summary>亚克力档的额外洗色：Fluent 的 Mica/Acrylic 只加很轻的一层，重了就成了灰板</summary>
    public const double ScrimAlpha = 0.03;

    /// <summary>PRD 第十章 motion_token_change 埋点用：导出当前动效令牌（DEBUG 版启动时与上次快照比对）</summary>
    public static System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, string>>
        MotionTokenPairs()
    {
        yield return Pair(nameof(MotionHover), MotionHover);
        yield return Pair(nameof(MotionPress), MotionPress);
        yield return Pair(nameof(MotionRelease), MotionRelease);
        yield return Pair(nameof(MotionPage), MotionPage);
        yield return Pair(nameof(MotionFolder), MotionFolder);
        yield return Pair(nameof(MotionWake), MotionWake);
        yield return Pair(nameof(MotionHide), MotionHide);
        yield return new(nameof(OvershootOpen), OvershootOpen.ToString("0.###"));
        yield return new(nameof(OvershootPop), OvershootPop.ToString("0.###"));
        yield return new(nameof(OvershootRelease), OvershootRelease.ToString("0.###"));

        static System.Collections.Generic.KeyValuePair<string, string> Pair(string k, int v)
            => new(k, v.ToString());
    }
}
