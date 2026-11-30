using System.IO;
using System.Text.Json;

namespace LaunchDeck.Services;

/// <summary>FR-60 设置项（config.json 持久化）</summary>
public class AppConfig
{
    /// <summary>热键：shift+tab / ctrl+alt+space / ctrl+shift+space / ctrl+alt+q / auto（冲突自动降级）</summary>
    public string Hotkey { get; set; } = "auto";
    /// <summary>图标大小档位：auto / small / medium / large（FR-30 手动档覆盖自动计算）</summary>
    public string IconSizeMode { get; set; } = "auto";
    /// <summary>手动列数（0 = 自动；设置页滑杆）</summary>
    public int Columns { get; set; }
    /// <summary>手动行数（0 = 自动；设置页滑杆）</summary>
    public int Rows { get; set; }
    /// <summary>手动图标像素 48-128（0 = 自动；设置页滑杆）</summary>
    public int IconPx { get; set; }
    /// <summary>背景档位：transparent / acrylic / solid / solidLight（FR-40）。
    /// FR-61：默认档从"真透明"改为"亚克力"（GPU 合成，动效可跑满刷新率）——
    /// 仅影响未做过选择的用户（首次默认值）；已有 config.json 里存了 "transparent"，
    /// 反序列化后原样保留，绝不覆盖用户已保存的选择。</summary>
    public string BackgroundMode { get; set; } = "acrylic";
    /// <summary>文件夹展开视图的网格边：3 = 九宫格（默认），2 = 四宫格（v1.9.5）</summary>
    public int FolderGridSide { get; set; } = 3;
    /// <summary>I-5 创建后行为：合并成文件夹后自动展开并聚焦命名框（默认开，对齐 macOS/iOS）。
    /// 关掉则只建"未命名文件夹"，用户自己点开改名。</summary>
    /// <summary>背景遮罩不透明度 0-100（FR-40 滑杆，即时生效；0 = 完全无遮罩）</summary>
    public int OverlayAlpha { get; set; }
    /// <summary>背景材质来源（v2.0 对标 Flare T2-B/C）：
    /// system = DWM 系统亚克力（半径小、带噪点，需要重压洗色）；
    /// snapshot = 唤起前抓一张桌面自己模糊（默认。动态壁纸/覆盖层场景下唯一能看到真实背景的方式）；
    /// wallpaper = 读壁纸文件自己模糊（只适合静态壁纸，且比抓屏干净：不会有桌面图标残影）。
    /// 用户实测：要达到"糊得看得出轮廓"必须用可控半径 + 轻暗化，DWM 的半径给不了。</summary>
    public string BackdropSource { get; set; } = "snapshot";

    /// <summary>背板来源的用户选择版本。0/1 = 老配置（快照前）→ 迁移到 snapshot；
    /// 2 = 快照版默认；≥3 = v2.0.2 之后的版本，用户明确选过的值必须尊重。</summary>
    public int BackdropSourceRev { get; set; }
    /// <summary>开机自启（HKCU Run）</summary>
    public bool AutoStart { get; set; }
    /// <summary>差量扫描兜底间隔（分钟，FR-11 唤起兜底阈值）</summary>
    public int RescanIntervalMin { get; set; } = 30;

    // ---- FR-01 唤起方式（BUG-001） ----
    /// <summary>热角唤起开关（鼠标移到屏幕角落触发；全屏应用前台时静默忽略）</summary>
    public bool HotCornerEnabled { get; set; } = true;
    /// <summary>热角位置：TopLeft / TopRight / BottomLeft / BottomRight</summary>
    public string HotCornerPosition { get; set; } = "TopLeft";
    /// <summary>热角切换显示/隐藏（true：已显示时再次触发即隐藏；false：只唤起不隐藏）</summary>
    public bool HotCornerToggle { get; set; } = true;
    /// <summary>鼠标中键双击唤起开关</summary>
    public bool MiddleDoubleClickEnabled { get; set; } = true;
}

/// <summary>config.json 读写；损坏自动备份并按默认值重建（EX-07）</summary>
public static class ConfigStore
{
    private static readonly string Dir = AppPaths.Root;
    private static readonly string ConfigPath = System.IO.Path.Combine(Dir, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static AppConfig Load(out bool corrupted)
    {
        corrupted = false;
        try
        {
            if (!File.Exists(ConfigPath))
            {
                var def = new AppConfig();
                Save(def); // 首次启动即生成默认配置，便于用户查看/编辑
                return def;
            }
            var json = File.ReadAllText(ConfigPath);
            var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
            if (cfg is null) throw new JsonException("deserialize null");
            return cfg;
        }
        catch (Exception)
        {
            corrupted = true;
            // EX-07：备份损坏文件 → 默认值重建
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var bak = ConfigPath + ".corrupt";
                    File.Copy(ConfigPath, bak, overwrite: true);
                }
                var fresh = new AppConfig();
                Save(fresh);
                return fresh;
            }
            catch
            {
                return new AppConfig();
            }
        }
    }

    /// <summary>保存配置；返回是否成功（BUG-037：失败由调用方提示一次，不再静默）</summary>
    public static bool Save(AppConfig cfg)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(cfg, JsonOpts));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
