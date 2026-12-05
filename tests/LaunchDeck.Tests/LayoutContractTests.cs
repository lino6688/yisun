using LaunchDeck.Services;
using Xunit;

namespace LaunchDeck.Tests;

/// <summary>
/// 布局契约（v2.9.1 / D-02a）：把「设置页能选的值 = 主网格画得出的值」这条承诺变成断言。
///
/// 这几个数都是闭式解，不依赖屏幕环境，可以在 CI 上跑：列宽恒等于 W/(cols+1)、
/// 左右边距绝对相等、图标不超过列宽 56%、行距一定放得下「图标 + 标签」。
/// </summary>
public class LayoutContractTests
{
    public static TheoryData<double, double> Screens => new()
    {
        { 1366, 768 },   // 笔记本 1080p 缩放 125%
        { 1440, 960 },   // 本机开发环境（200%）
        { 1920, 1080 },
        { 2560, 1440 },
        { 3840, 2160 },
    };

    [Theory]
    [MemberData(nameof(Screens))]
    public void 列宽由屏宽闭式求出_左右边距绝对相等(double w, double h)
    {
        var r = LayoutSpec.Solve(w, h);

        Assert.Equal(w / (r.Cols + 1), r.CellW, 3);
        Assert.Equal(r.CellW / 2, r.MarginX, 3);
        // 列数与边距必须自洽：(cols+1) 个列宽正好铺满，两侧各半个列宽
        Assert.Equal(w, r.Cols * r.CellW + r.CellW, 3);
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void 图标不超过列宽的百分之五十六(double w, double h)
    {
        var r = LayoutSpec.Solve(w, h);

        Assert.True(r.Icon <= r.CellW * LayoutSpec.IconFillMax + 0.001,
            $"图标 {r.Icon} 超过列宽 {r.CellW:F1} × {LayoutSpec.IconFillMax} = {r.CellW * LayoutSpec.IconFillMax:F1}");
        // 且必须是六档台阶之一，不能是算出来的中间值
        Assert.Contains((int)r.Icon, LayoutSpec.IconSteps);
    }

    [Theory]
    [MemberData(nameof(Screens))]
    public void 行距放得下图标加标签且不溢出可用区(double w, double h)
    {
        var r = LayoutSpec.Solve(w, h);
        var bandH = r.BandBottom - r.BandTop;

        Assert.True(r.PitchY >= r.Icon + LayoutSpec.LabelAllowanceFor(r.Icon) - 0.001,
            $"{w}×{h} 行距 {r.PitchY:F1} 放不下 图标 {r.Icon} + 标签 {LayoutSpec.LabelAllowanceFor(r.Icon)}");
        Assert.True(r.Rows * r.PitchY <= bandH + 0.001,
            $"{w}×{h} {r.Rows} 行 × {r.PitchY:F1} = {r.Rows * r.PitchY:F1} 超出可用区 {bandH:F1}");
    }

    [Fact]
    public void 标签字号随图标档位缩放且被夹在14到20之间()
    {
        foreach (var icon in LayoutSpec.IconSteps)
        {
            var font = LayoutSpec.LabelFontFor(icon);
            Assert.InRange(font, 14, 20);
        }
        Assert.True(LayoutSpec.LabelFontFor(128) >= LayoutSpec.LabelFontFor(88));
    }

    [Theory]
    [InlineData(1920, 11)]
    [InlineData(1366, 7)]
    [InlineData(2560, 15)]
    public void 列数上限按屏幕反推(double w, int expected)
        => Assert.Equal(expected, LayoutLimits.MaxCols(w));

    [Fact]
    public void 图标上限不会承诺一个画不出来的值()
    {
        // 1920 屏 11 列：列宽 160，56% 线 = 89.6 → 只能选 88
        var cap = LayoutLimits.MaxIcon(1920, 11);
        Assert.True(cap <= 1920.0 / 12 * LayoutSpec.IconFillMax + 0.001);
        // 行数越多，图标上限只会更低（行高约束）
        Assert.True(LayoutLimits.MaxIcon(1366, 7, 768, 4) <= LayoutLimits.MaxIcon(1366, 7, 768, 3));
    }
}
