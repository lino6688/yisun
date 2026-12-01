namespace LaunchDeck.Services;

/// <summary>
/// v2.6.0（方案 v1.0 §2 F-2）：布局上限求解。
///
/// 旧实现的坑：滑杆上限写死 4-16 列 / 3-7 行 / 88-128px，但主网格还有一条密度线
/// （图标 ≤ 列宽 × 56%）和一条行距下限（行距 ≥ 图标 + 标签）。用户在 1920 屏把列数拉到 16，
/// 设置页显示 16 列 × 96px，主网格实际画的是 12 列 × 88px —— 界面承诺了画不出的值。
///
/// 这里按当前屏幕反推"画得出"的上限，滑杆只在这个范围内可拖：
///   列数 ≤ floor(屏宽 ÷ 最窄列宽) − 1，最窄列宽 = 最小图标档 ÷ 密度线
///   行数 ≤ floor(band 高 ÷ (最小图标 + 标签占用))
///   图标 ≤ 列宽 × 密度线 之内最大的档位
/// 结果只依赖屏幕 DIP 尺寸，可单测。
/// </summary>
public static class LayoutLimits
{
    public const int MinCols = 4;
    public const int MinRows = 3;
    public const int MaxRowsHard = 7;
    /// <summary>最小图标档（= LayoutSpec.IconSteps 末位），滑杆下限</summary>
    public static int MinIcon => LayoutSpec.IconSteps[^1];
    /// <summary>列数硬上限（与旧滑块一致，超出没有视觉收益）</summary>
    public const int MaxColsHard = 16;

    /// <summary>最窄列宽：最小图标档刚好压在密度线上（88 ÷ 0.56 ≈ 157）</summary>
    public static double MinCellWidth => MinIcon / LayoutSpec.IconFillMax;

    /// <summary>列数上限：1920 → 11（列宽 160，88/160 = 55%）；1366 → 7；2560 → 15</summary>
    public static int MaxCols(double w)
    {
        if (w <= 0) return MaxColsHard;
        var max = (int)Math.Floor(w * LayoutSpec.IconFillMax / MinIcon) - 1;
        return Math.Clamp(max, MinCols, MaxColsHard);
    }

    /// <summary>行数上限：1080 → 7；768 → 4。行距必须放得下「最小图标 + 该档标签」</summary>
    public static int MaxRows(double w, double h)
    {
        var L = LayoutSpec.Solve(w, h, searchVisible: true);
        var bandH = Math.Max(120, L.BandBottom - L.BandTop);
        var pitch = MinIcon + LayoutSpec.LabelAllowanceFor(MinIcon);
        return Math.Clamp((int)Math.Floor(bandH / pitch), MinRows, MaxRowsHard);
    }

    /// <summary>图标上限：列宽 × 密度线之内最大的档位，至少 88（滑杆下限）。
    /// v2.6.2：给了屏高与行数时再叠一条**行高约束** —— 行距铺满可用区后 pitch = bandH / rows，
    /// 图标 + 该档标签必须放得进这个 pitch，否则标签会被下一行图标压住。
    /// 例：1366×768 四行时 pitch≈148.5，图标 128 需要 167 → 上限收到 104。</summary>
    public static int MaxIcon(double w, int cols, double h = 0, int rows = 0)
    {
        if (w <= 0) return LayoutSpec.IconSteps[0];
        var cap = w / (Math.Clamp(cols, MinCols, MaxColsHard) + 1) * LayoutSpec.IconFillMax;
        if (h > 0 && rows > 0)
        {
            var L = LayoutSpec.Solve(w, h, searchVisible: true);
            var bandH = Math.Max(120, L.BandBottom - L.BandTop);
            var pitch = bandH / Math.Clamp(rows, MinRows, MaxRowsHard);
            var fit = MinIcon;
            foreach (var s in LayoutSpec.IconSteps)   // 档位降序：第一个放得下的就是最大可用档
            {
                if (s + LayoutSpec.LabelAllowanceFor(s) <= pitch + 1e-6) { fit = s; break; }
            }
            cap = Math.Min(cap, fit);
        }
        foreach (var s in LayoutSpec.IconSteps)
        {
            if (s <= cap) return s;
        }
        return MinIcon;
    }

    /// <summary>输入越界时向下取最近的合法图标档（不四舍五入：宁可小一档，也不让边界糊在一起）</summary>
    public static int ClampIcon(int icon, double w, int cols, double h = 0, int rows = 0)
    {
        var max = MaxIcon(w, cols, h, rows);
        if (icon <= max) return Math.Max(icon, MinIcon);
        var eff = LayoutSpec.IconSteps.FirstOrDefault(s => s <= max, MinIcon);
        return Math.Clamp(eff, MinIcon, LayoutSpec.IconSteps[0]);
    }
}
