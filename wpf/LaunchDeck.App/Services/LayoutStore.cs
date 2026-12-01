using System.IO;
using System.Text.Json;

namespace LaunchDeck.Services;

/// <summary>文件夹持久化模型：名称 + 成员目标键（win32=exe 路径 / uwp=AUMID）</summary>
public sealed class FolderData
{
    public string Name { get; set; } = "";
    public List<string> Targets { get; set; } = new();
}

/// <summary>
/// FR-20/21 布局持久化：%AppData%\Yisun\hidden.json（隐藏表，扫描不复活）与 folders.json（文件夹）。
/// 隐藏表统一用 OrdinalIgnoreCase（BUG-011：大小写不一致会导致恢复失效/复活）。
/// </summary>
public static class LayoutStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    private static string Dir => AppPaths.Root;
    private static string HiddenPath => Path.Combine(Dir, "hidden.json");
    private static string FoldersPath => Path.Combine(Dir, "folders.json");
    private static string LayoutPath => Path.Combine(Dir, "layout.json");
    /// <summary>v2.6.0：目标 → 来源标签（隐藏列表第二行显示"开始菜单 / 桌面快捷方式"等）。
    /// 隐藏条目本身不参与扫描，来源无从现算，只能在每次扫描时留一份映射。</summary>
    private static string SourcesPath => Path.Combine(Dir, "sources.json");

    /// <summary>读取「目标 → 来源标签」映射（缺失/损坏按空表，界面留空即可）</summary>
    public static Dictionary<string, string> LoadSources()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(SourcesPath)) return map;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SourcesPath));
            if (loaded is null) return map;
            foreach (var kv in loaded)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                    map[kv.Key] = kv.Value;
            }
        }
        catch
        {
            // 损坏不影响功能：隐藏列表来源标签留空
        }
        return map;
    }

    /// <summary>保存来源映射；返回是否成功。列表太长（扫描异常）时只留前 2000 条。</summary>
    public static bool SaveSources(IDictionary<string, string> map)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var trimmed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in map)
            {
                if (trimmed.Count >= 2000) break;
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value)) continue;
                trimmed[kv.Key] = kv.Value;
            }
            File.WriteAllText(SourcesPath, JsonSerializer.Serialize(trimmed, Options));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>加载隐藏表。reset=true 表示文件损坏已备份并按空表运行（调用方需提示一次）。</summary>
    public static HashSet<string> LoadHidden(out bool reset)
    {
        reset = false;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!File.Exists(HiddenPath)) return set;
            var loaded = JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(HiddenPath));
            if (loaded is null) return set;
            foreach (var t in loaded)
            {
                if (!string.IsNullOrWhiteSpace(t)) set.Add(t); // 重新装填 → OrdinalIgnoreCase 生效
            }
            return set;
        }
        catch
        {
            reset = true;
            // BUG-011：损坏时备份，保留文件供排查；隐藏语义无法恢复，按空表运行并提示
            try
            {
                if (File.Exists(HiddenPath))
                {
                    File.Copy(HiddenPath, HiddenPath + ".corrupt", overwrite: true);
                }
            }
            catch
            {
                // 备份失败不影响运行
            }
            return set;
        }
    }

    public static HashSet<string> LoadHidden() => LoadHidden(out _);

    /// <summary>
    /// BUG-057：网格顺序持久化。此前只有隐藏表和文件夹落盘，普通应用的手动排序
    /// 重启/重扫后全部回滚（表现为"拖拽的记录不见了、图标跑到别的页"）。
    /// 键 = 应用 Target；文件夹 = "folder:名称"。
    /// </summary>
    public static List<string> LoadLayout()
    {
        try
        {
            if (!File.Exists(LayoutPath)) return new List<string>();
            var loaded = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(LayoutPath));
            return loaded ?? new List<string>();
        }
        catch
        {
            return new List<string>(); // 损坏按空表运行，不阻塞启动
        }
    }

    public static bool SaveLayout(IEnumerable<string> keys)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(LayoutPath, JsonSerializer.Serialize(keys.ToList(), Options));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>保存隐藏表；返回是否成功（BUG-037）</summary>
    public static bool SaveHidden(IEnumerable<string> targets)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // 去重 + 统一小写落盘，避免同一目标因大小写不同重复记录
            var list = targets
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            File.WriteAllText(HiddenPath, JsonSerializer.Serialize(list, Options));
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static List<FolderData> LoadFolders(out bool reset)
    {
        reset = false;
        try
        {
            if (!File.Exists(FoldersPath)) return new List<FolderData>();
            return JsonSerializer.Deserialize<List<FolderData>>(File.ReadAllText(FoldersPath)) ?? new List<FolderData>();
        }
        catch
        {
            reset = true;
            try
            {
                if (File.Exists(FoldersPath)) File.Copy(FoldersPath, FoldersPath + ".corrupt", overwrite: true);
            }
            catch
            {
                // 备份失败不影响运行
            }
            return new List<FolderData>();
        }
    }

    public static List<FolderData> LoadFolders() => LoadFolders(out _);

    /// <summary>保存文件夹；返回是否成功（BUG-037）</summary>
    public static bool SaveFolders(List<FolderData> folders)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FoldersPath, JsonSerializer.Serialize(folders, Options));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
