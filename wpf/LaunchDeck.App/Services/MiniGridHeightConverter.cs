using System.Globalization;
using System.Windows.Data;
using LaunchDeck.Models;

namespace LaunchDeck.Services;

/// <summary>
/// 文件夹 mini 预览网格应该有多高。
///
/// v2.2.2（《拖拽入文件夹交互优化方案 v1.2》规则 8 / 验收 V11）：mini 图标网格改为**顶对齐**。
/// 旧版网格铺满整个毛玻璃方块：2 个成员时是 1 行 2 列，单元格高度 = 整个方块内高，
/// 于是两枚 26px 的小图标被"吊"在方块正中，上下各空一大截，看着像没画完。
///
/// 现在把网格高度压到"行数 × 单元格边长"（单元格边长 = (图标边长 − 左右留白×2) ÷ 列数），
/// 再靠 VerticalAlignment="Top" 贴到容器顶部 —— 2 个成员就是"上排两枚、靠上"，
/// 3 个及以上从第一行依次排，1 个成员仍是满格（与改动前一致）。
///
/// 用法三种：
///   ① 绑定单一规格对象（首选，BUG-129）：MultiBinding{ PreviewGrid(PreviewGridSpec), IconSize }
///   ② 绑定变长成员数（旧）：MultiBinding{ PreviewRows, PreviewCols, IconSize }
///   ③ 写死行列（合并预览皮肤固定 1×2）：Binding IconSize, ConverterParameter="1,2"
/// </summary>
public sealed class MiniGridHeightConverter : IMultiValueConverter, IValueConverter
{
    /// <summary>与 XAML 里 ItemsControl.Margin="5" 一致的四周留白</summary>
    public const double Pad = 5;

    /// <summary>网格高度 = rows × (icon − 2·Pad) / cols；任一参数不可用时返回 NaN（= Auto，退回旧行为）</summary>
    public static double Height(int rows, int cols, double icon)
    {
        if (rows <= 0 || cols <= 0 || icon <= 0 || double.IsNaN(icon)) return double.NaN;
        var inner = icon - Pad * 2;
        if (inner <= 0) return double.NaN;
        return rows * inner / cols;
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is null || values.Length < 2) return double.NaN;
        // ① 规格对象：行/列同源，不存在分帧错位（BUG-129）
        if (values[0] is PreviewGridSpec spec) return Height(spec.Rows, spec.Cols, ToDouble(values[1]));
        if (values.Length < 3) return double.NaN;
        return Height(ToInt(values[0], 2), ToInt(values[1], 2), ToDouble(values[2])); // ② 旧口径
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        // ConverterParameter="行,列"
        var rows = 1;
        var cols = 2;
        if (parameter is string s)
        {
            var parts = s.Split(',');
            if (parts.Length == 2)
            {
                _ = int.TryParse(parts[0].Trim(), out rows);
                _ = int.TryParse(parts[1].Trim(), out cols);
            }
        }
        return Height(rows, cols, ToDouble(value));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static int ToInt(object? v, int fallback) => v switch
    {
        int i => i,
        double d => (int)d,
        string s when int.TryParse(s, out var p) => p,
        _ => fallback
    };

    private static double ToDouble(object? v) => v switch
    {
        double d => d,
        int i => i,
        float f => f,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) => p,
        _ => double.NaN
    };
}
