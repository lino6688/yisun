namespace LaunchDeck.Services;

/// <summary>布局规范 v1.2（UI Designer 像素君）的闭式规则求解器。
/// 五条规则：R-1 搜索框 / R-2 列数 / R-3 左右边距 / R-4 行数 / R-5 图标尺寸。
/// 给定屏幕 DIP 尺寸即得唯一结果，不引用任何 WPF 类型，可单测。
/// 核心思路：边距与行数"先定死"，列数与图标适配它们 —— 不再"算剩下的当边距"。</summary>
public static class LayoutSpec
{
    /// <summary>R-5 图标六档台阶（宁可降图标，也不挤行距）</summary>
    public static readonly int[] IconSteps = { 128, 120, 112, 104, 96, 88 };

    /// <summary>
    /// v2.1.2 密度上限：图标宽度 ≤ 列宽 × 0.56。
    ///
    /// 旧版只按高度选档（"能塞进这一行就用最大档"），1440×960 上落到 112 / 列宽 180 = 62%，
    /// 整屏看着发闷，而且图标左右只剩 34px 空白 —— 拖拽时"落到图标上"和"落到它旁边"分不清，
    /// 误合并就是这么来的。
    ///
    /// 对标 Flare Launchpad 实测：同屏 8×5、图标 77 / 列宽 140 ≈ 55%，两侧各有约 30px 空白。
    /// 取 0.56 让它落在 96 档（96/180 = 53%），刚好比对标略宽松一点。
    /// 只收图标、不动列数 —— 列数一变整页会重排，会重踩 BUG-112「重启后图标被挪用补前页」。
    /// </summary>
    public const double IconFillMax = 0.56;

    /// <summary>R-1/R-5 公共常数（v2.0.3 起由 LabelAllowanceFor 按图标档位给出）：
    /// 行距 = 图标 + 标签占用。旧值 34 对应 11px 字号，现保留作兜底。</summary>
    public const double LabelAllowance = 34;

    /// <summary>
    /// v2.0.3 标签字号：图标 × 20%（下限 14、上限 20）。
    ///
    /// 旧档（11 / 11.5 / 12）是用户反馈「文字太小」的根因：同一句 12px 字在 1080 DIP 屏
    /// 占屏宽 1.11%，到 1440 DIP 屏只占 0.83%，视觉上等于被缩掉四分之一。
    ///
    /// 定标依据是对标 Flare Launchpad 的实拍量方：它的名称字号 ≈ 20px、屏宽 1920，
    /// 即占屏宽 1.04%。我们 1440 屏要对齐这个比例 → 15px 起步；再按"文字相对图标偏大"
    /// 的排版风格（Flare 字号 / 图标 ≈ 0.29）取 0.20，落在 18（图标 88）~ 20（图标 104+）。
    /// 上限 20 是为了守住单行宽度，再大长名字会截得只剩三四个字。
    /// </summary>
    public static double LabelFontFor(double icon) =>
        Math.Clamp(Math.Round(icon * 0.20), 14, 20);

    /// <summary>行距里留给标签的高度 = 字号行高（雅黑行距 ≈ 1.32）+ 图标与文字间距 8 + 底部呼吸 5</summary>
    public static double LabelAllowanceFor(double icon) => Math.Round(LabelFontFor(icon) * 1.32) + 13;
    /// <summary>R-1：搜索框高（38 → 40，圆角 = 高/2）</summary>
    public const double SearchH = 40;
    /// <summary>R-1：框底到网格顶固定 32 —— 首行图标的视觉起点稳定</summary>
    public const double SearchToGridGap = 32;
    /// <summary>R-4：页码点占位 28 + 底部呼吸 32</summary>
    public const double DotsH = 28;
    public const double BottomBreath = 32;

    public sealed class Result
    {
        public int Cols;            // R-2 列数
        public int Rows;            // R-4 行数
        public double Icon;         // R-5 图标（六档之一）
        public double CellW;        // R-3 列宽 = W/(cols+1)
        public double MarginX;      // R-3 左右边距 = CellW/2（左右绝对相等）
        public double PitchY;       // 行距 = 图标 + 标签占用（随字号档位）
        public double BandTop;      // 网格可用区上界
        public double BandBottom;   // 网格可用区下界
        public double Air;          // band 内上下留白（严格相等）
        public double SearchW;      // R-1 搜索框宽
        public double SearchTop;    // R-1 搜索框距顶
    }

    /// <summary>输入屏幕/窗口 DIP 宽高，输出唯一布局。searchVisible=false 时仅 bandTop 换成 32，其余不变。</summary>
    public static Result Solve(double w, double h, bool searchVisible = true)
    {
        var r = new Result();

        // ---- R-1 搜索框：位置由屏宽屏高推导，不写死 ----
        r.SearchW = Math.Clamp(Math.Round(w * 0.30), 320, 480);
        r.SearchTop = Math.Clamp(Math.Round(h * 0.032), 26, 44);
        var bandTopSearch = r.SearchTop + SearchH + SearchToGridGap;

        // ---- 网格可用区（band）：上界来自搜索框，下界来自页码点 ----
        r.BandTop = searchVisible ? bandTopSearch : SearchToGridGap;
        r.BandBottom = h - Math.Clamp(Math.Round(h * 0.020), 16, 24) - DotsH - BottomBreath;
        var bandH = Math.Max(120, r.BandBottom - r.BandTop);

        // ---- R-2 列数：目标列宽 192 = 图标 128 + 两侧各 32 呼吸；AwayFromZero 保证 7.5 → 8 ----
        r.Cols = (int)Math.Clamp(Math.Round(w / 192, MidpointRounding.AwayFromZero) - 1, 4, 16);

        // ---- R-4 行数：按屏高分档，不参与空间除法（高度不够降图标，行数不跳变） ----
        r.Rows = h < 820 ? 4 : h < 1100 ? 5 : h < 1350 ? 6 : 7;

        // ---- R-5 图标：六档台阶，取"既塞得进这一行、又不把列宽撑满"的最大档 ----
        // v2.1.2：增加宽度上限（IconFillMax）。旧版只看高度，1440 屏上选出 112 / 列宽 180 = 62%，
        // 图标两侧空白太窄，拖拽时难以区分"放到图标上"与"放到它旁边"。
        var widthCap = w / (r.Cols + 1) * IconFillMax;   // 列宽此刻还没算进 Result，直接按 R-3 闭式求
        r.Icon = IconSteps[^1];
        foreach (var s in IconSteps)
        {
            if (s > widthCap) continue;
            if (bandH / r.Rows - LabelAllowanceFor(s) >= s) { r.Icon = s; break; }
        }

        // ---- R-3 列宽与左右边距：闭式解 (cols+1) × cellW = W ----
        ApplyGeometry(r, w, bandH);
        return r;
    }

    /// <summary>手动档覆盖 cols/rows/icon 后重算几何：列宽永远由 W/(cols+1) 给出，不接受外部赋值。
    ///
    /// v2.6.2（方案《行距不一致修复》§2.3）：**行距只由「行数 + 可用区高度」决定**，
    /// 对所有模式同一套公式 —— 同一组「列×行×图标」必得同一套几何，
    /// 自动/手动只决定这组数怎么来的，不决定怎么画。
    ///
    /// 旧实现是两条路：自动档行距 = 图标 + 标签占用（多余高度上下留白），
    /// 手动档另有一段特例把行距摊到 bandH/rows（Air 清零）。于是 1440×960 上
    /// 「7 列 × 4 行 × 96px」自动档行距 134、手动档 194 —— 同样的数字看着一紧一松。
    ///
    /// 现在统一铺满：PitchY = bandH / rows，Air 恒为 0。不做 max(base, bandH/rows) 兜底，
    /// 因为行数偏多时（如 1440×960 的 6 行 + 96 图标）base 134 > bandH/rows 129.7，
    /// 取 max 会让 6 行总高 804 超出 band 778，直接压到页码点上；铺满只会把行距压 4px，
    /// 吃掉的是标签下方那 5px 呼吸，不碰字形。
    /// </summary>
    public static void ApplyGeometry(Result r, double w, double bandH)
    {
        r.CellW = w / (r.Cols + 1);
        r.MarginX = r.CellW / 2;
        r.PitchY = bandH / r.Rows;                 // 行距铺满可用区：开/关一致
        r.Air = Math.Max(0, (bandH - r.Rows * r.PitchY) / 2);   // 铺满后恒为 0，保留字段以兼容调用方
    }
}
