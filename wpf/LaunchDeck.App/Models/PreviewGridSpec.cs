namespace LaunchDeck.Models;

/// <summary>
/// 文件夹图块 mini 预览的网格规格（行数 + 列数一块给出）。
///
/// BUG-129（v2.3.2）：图块预览原来把 Rows / Columns / Height 拆成三条独立绑定，全部依赖成员数。
/// WPF 的绑定刷新是分帧异步的，成员从 3 减到 2 的那一瞬间可能出现「Rows 已变成 1、Columns 还是 1」
/// 这类中间帧 —— UniformGrid 就会把 2 枚图标排成 2 行 1 列，图块被拉成竖长方形（用户截图现象）。
///
/// 现在行/列打包成这一个**不可变对象**，绑定端只认 <c>PreviewGrid</c> 一个属性：
/// 成员数一变就换一个新实例、只发一次 PropertyChanged，三个绑定在同一帧拿到同一份规格，
/// 根本上不存在行列不一致的中间态。
/// </summary>
public sealed class PreviewGridSpec
{
    /// <summary>无内容时的兜底（1×1，与旧默认一致）</summary>
    public static readonly PreviewGridSpec Default = new(1, 1);

    public PreviewGridSpec(int rows, int cols)
    {
        Rows = rows < 1 ? 1 : rows;
        Cols = cols < 1 ? 1 : cols;
    }

    public int Rows { get; }
    public int Cols { get; }

    /// <summary>按成员数给出规格：1 → 1×1，2 → 1×2 横排，3~4 → 2×2，5+ → 3×3</summary>
    public static PreviewGridSpec ForMemberCount(int count)
    {
        if (count <= 1) return new PreviewGridSpec(1, 1);
        if (count <= 2) return new PreviewGridSpec(1, 2);
        if (count <= 4) return new PreviewGridSpec(2, 2);
        return new PreviewGridSpec(3, 3);
    }

    public override string ToString() => $"{Rows}×{Cols}";
}
