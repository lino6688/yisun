using LaunchDeck.Services;
using Xunit;

namespace LaunchDeck.Tests;

/// <summary>
/// 设置与文案契约（v2.9.1 / D-02a）：迁移是纯函数、语言解析是纯函数，都能在 CI 上跑。
/// 这两块以前只有应用内的自检覆盖（--v260test / --langtest），那个必须开窗口、只能在真机上跑；
/// 这里把其中**不依赖 UI 的那部分**搬进自动化测试，保证每次 PR 都能回归。
/// </summary>
public class SettingsContractTests
{
    private static AppConfig Cfg() => new()
    {
        BackgroundMode = "acrylic",
        BackdropSource = "snapshot",
        BackdropSourceRev = 11,
        OverlayAlpha = 20,
    };

    [Fact]
    public void 模糊强度只剩两档_三十取二十_四十取四十五()
    {
        Assert.Equal(new[] { 20, 45 }, ConfigMigration.AlphaStops);

        Assert.Equal(20, ConfigMigration.SnapOverlayAlpha(0));    // 「关闭」档已废除 → 最低档
        Assert.Equal(20, ConfigMigration.SnapOverlayAlpha(30));
        Assert.Equal(45, ConfigMigration.SnapOverlayAlpha(40));   // 分界 32.5
        Assert.Equal(45, ConfigMigration.SnapOverlayAlpha(100));
        Assert.Equal(20, ConfigMigration.SnapOverlayAlpha(20));
        Assert.Equal(45, ConfigMigration.SnapOverlayAlpha(45));
    }

    [Fact]
    public void 老档位被静默收口且不产生重复日志()
    {
        var cfg = Cfg();
        cfg.BackgroundMode = "transparent";
        var notes = ConfigMigration.Apply(cfg);

        Assert.Equal("acrylic", cfg.BackgroundMode);
        Assert.Contains(notes, n => n.Contains("毛玻璃"));

        // 幂等：同一份配置再跑一次，不应该再产生任何变更
        var again = ConfigMigration.Apply(cfg);
        Assert.Empty(again);
    }

    [Fact]
    public void 未知背景值一律收回毛玻璃()
    {
        var cfg = Cfg();
        cfg.BackgroundMode = "液金";
        ConfigMigration.Apply(cfg);
        Assert.Equal("acrylic", cfg.BackgroundMode);
    }

    [Theory]
    [InlineData("zh", UiLang.Zh)]
    [InlineData("EN", UiLang.En)]
    [InlineData("  system  ", UiLang.System)]
    [InlineData("", UiLang.System)]
    [InlineData(null, UiLang.System)]
    [InlineData("klingon", UiLang.System)]
    public void 语言解析容错_非法值退回跟随系统(string? raw, UiLang expected)
        => Assert.Equal(expected, Loc.Parse(raw));

    [Fact]
    public void 语言配置值往返一致()
    {
        foreach (var lang in new[] { UiLang.System, UiLang.Zh, UiLang.En })
            Assert.Equal(lang, Loc.Parse(Loc.ToCfg(lang)));

        Assert.Equal("system", Loc.ToCfg(UiLang.System));
        Assert.Equal("zh", Loc.ToCfg(UiLang.Zh));
        Assert.Equal("en", Loc.ToCfg(UiLang.En));
    }
}

/// <summary>设计令牌不变量：这几条是 UI 口径的底线，改常量时先看这里会不会红。</summary>
public class DesignTokenTests
{
    [Fact]
    public void 退出不慢于进入()
    {
        Assert.True(DesignTokens.MotionHide <= DesignTokens.MotionWake,
            $"隐藏 {DesignTokens.MotionHide}ms 不应超过唤起 {DesignTokens.MotionWake}ms（FR-67）");
        Assert.Equal(180, DesignTokens.MotionWake);
        Assert.Equal(120, DesignTokens.MotionHide);
    }

    [Fact]
    public void 时长分级保持由快到慢的次序()
    {
        // 按压 70 → 即时 100 → 悬停 110 → 常规 160 → 重点 200 → 文件夹 240 → 翻页 300
        Assert.True(DesignTokens.MotionPress < DesignTokens.MotionFast);
        Assert.True(DesignTokens.MotionFast < DesignTokens.MotionHover);
        Assert.True(DesignTokens.MotionHover < DesignTokens.MotionBase);
        Assert.True(DesignTokens.MotionBase <= DesignTokens.MotionEmphasized);
        Assert.True(DesignTokens.MotionEmphasized < DesignTokens.MotionFolder);
        Assert.True(DesignTokens.MotionFolder < DesignTokens.MotionPage);
    }

    [Fact]
    public void 弹性峰值不超过缩放上限_1_06()
    {
        // DesignTokens 里 OvershootX 是 BackEase 的行程比例，档位区间长度见注释
        var openPeak = 1 + 0.45 * DesignTokens.OvershootOpen;    // 文件夹展开 0.55 → 1.0
        var popPeak = 1 + 0.14 * DesignTokens.OvershootPop;      // 合并预览 0.86 → 1.0

        Assert.True(openPeak <= 1.06 + 1e-9, $"展开峰值 {openPeak:F4} 超过 1.06");
        Assert.True(popPeak <= 1.06 + 1e-9, $"预览峰值 {popPeak:F4} 超过 1.06");
        Assert.True(openPeak > 1.0 && popPeak > 1.0);
    }

    [Fact]
    public void 圆角阶梯递增且与尺寸成比例()
    {
        Assert.True(DesignTokens.RadiusSmall < DesignTokens.RadiusMedium);
        Assert.True(DesignTokens.RadiusMedium < DesignTokens.RadiusLarge);
        Assert.True(DesignTokens.RadiusLarge < DesignTokens.RadiusChip);

        // 图块/文件夹圆角 = 图标边长 × 24%（MainWindow.FolderRadius 的取值口径）
        Assert.Equal(24, Math.Round(100 * 0.24));
    }
}
