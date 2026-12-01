namespace LaunchDeck.Services;

/// <summary>
/// v2.6.0（方案 v1.0 §3/§5）设置项减法的配置迁移。
///
/// 原则：**字段一个都不删**，只把值改写成新语义 —— 老用户升级后配置不错乱，
/// 也不会因为删掉字段而在反序列化时把整份配置打回默认（EX-07 的坑）。
///
/// 抽成纯函数是为了能自检（--v260test）：不读全局 App.Config，不落盘。
/// </summary>
public static class ConfigMigration
{
    /// <summary>模糊材质来源版本号：≥10 = 界面不再提供来源选择，来源固定。
    /// v2.6.0 固定为壁纸（10）；v2.6.1 按产品反馈改回桌面快照（11）。</summary>
    public const int BackdropRevV260 = 10;

    /// <summary>v2.6.1：固定来源 = 桌面快照。抓屏自模糊的观感更像 Flare（能看清桌面轮廓），
    /// 代价是亮度随唤起前的画面浮动，且会带上一点桌面图标残影。</summary>
    public const int BackdropRevV261 = 11;
    public const string BackdropFixed = "snapshot";

    /// <summary>三档模糊强度对应的遮罩不透明度（关闭 / 默认 / 增强）</summary>
    public static readonly int[] AlphaStops = { 0, 20, 45 };

    /// <summary>老的自定义不透明度取最近档；返回 0 / 20 / 45</summary>
    public static int SnapOverlayAlpha(int pct)
    {
        var best = AlphaStops[0];
        foreach (var s in AlphaStops)
        {
            if (Math.Abs(s - pct) < Math.Abs(best - pct)) best = s;
        }
        return best;
    }

    /// <summary>执行迁移，返回人话变更清单（空 = 无需改动）</summary>
    public static List<string> Apply(AppConfig cfg)
    {
        var notes = new List<string>(4);

        // ① 背景档位 4 → 2：真透明 → 毛玻璃、纯色浅色 → 纯色
        if (string.Equals(cfg.BackgroundMode, "transparent", StringComparison.OrdinalIgnoreCase))
        {
            notes.Add("背景档位 真透明 → 毛玻璃");
            cfg.BackgroundMode = "acrylic";
        }
        else if (string.Equals(cfg.BackgroundMode, "solidLight", StringComparison.OrdinalIgnoreCase))
        {
            notes.Add("背景档位 纯色浅色 → 纯色");
            cfg.BackgroundMode = "solid";
        }
        else if (!string.Equals(cfg.BackgroundMode, "solid", StringComparison.OrdinalIgnoreCase)
                 && !string.Equals(cfg.BackgroundMode, "acrylic", StringComparison.OrdinalIgnoreCase))
        {
            cfg.BackgroundMode = "acrylic";
            notes.Add("背景档位 未知值 → 毛玻璃");
        }

        // ② 模糊材质来源整项删除 → 来源固定（v2.6.1 起 = 桌面快照）
        //    rev < 11 的老配置、以及手改 config.json 写成别的值的，一律收回到固定来源。
        if (cfg.BackdropSourceRev < BackdropRevV261
            || !string.Equals(cfg.BackdropSource, BackdropFixed, StringComparison.OrdinalIgnoreCase))
        {
            notes.Add($"模糊材质来源 {cfg.BackdropSource} → 桌面快照");
            cfg.BackdropSource = BackdropFixed;
        }
        if (cfg.BackdropSourceRev < BackdropRevV261) cfg.BackdropSourceRev = BackdropRevV261;

        // ③ 扫描间隔下拉 → 开关：老配置一律视为"自动发现"开着，间隔回落 30 分钟
        if (cfg.RescanIntervalMin <= 0)
        {
            cfg.RescanIntervalMin = 30;
            notes.Add("扫描间隔 → 30 分钟（界面改为开关）");
        }

        // ④ 不透明度滑块 → 三档模糊强度
        var snapped = SnapOverlayAlpha(cfg.OverlayAlpha);
        if (snapped != cfg.OverlayAlpha)
        {
            notes.Add($"遮罩不透明度 {cfg.OverlayAlpha}% → {snapped}%");
            cfg.OverlayAlpha = snapped;
        }

        return notes;
    }
}
