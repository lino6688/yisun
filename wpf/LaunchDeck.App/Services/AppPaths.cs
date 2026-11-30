using System.IO;

namespace LaunchDeck.Services;

/// <summary>
/// v2.4.0（改名一瞬 Yisun）：全应用唯一的数据根目录来源。
/// 老版本用 %APPDATA%\LaunchDeck，新版本用 %APPDATA%\Yisun；首次启动做一次性整目录搬迁，
/// 旧目录保留不删（回滚兜底）。所有 Store 都从这里取路径，避免再出现"某个文件漏搬"。
/// </summary>
public static class AppPaths
{
    /// <summary>中文显示名（窗口标题/托盘/设置页）</summary>
    public const string DisplayName = "一瞬";
    /// <summary>英文名（exe / 安装目录 / 仓库）</summary>
    public const string EnglishName = "Yisun";
    /// <summary>关于页完整署名</summary>
    public const string Slogan = "一瞬之间，应用已开";

    private const string FolderName = "Yisun";
    private const string LegacyFolderName = "LaunchDeck";

    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>当前数据根目录：%APPDATA%\Yisun</summary>
    public static string Root { get; } = Path.Combine(Roaming, FolderName);

    /// <summary>老版本数据目录：%APPDATA%\LaunchDeck</summary>
    public static string LegacyRoot { get; } = Path.Combine(Roaming, LegacyFolderName);

    public enum MigrateOutcome
    {
        /// <summary>新目录已有内容（或本就没有旧数据），未做任何操作</summary>
        NotNeeded,
        /// <summary>已成功搬迁</summary>
        Migrated,
        /// <summary>搬迁失败 / 一个文件都没搬成</summary>
        Failed
    }

    /// <summary>
    /// 一次性迁移：仅当「新目录不存在或没有真实数据」且「旧目录有文件」时执行。
    /// 逐文件复制，单个文件被占用只记失败、不中断；旧目录全程保留。
    /// </summary>
    public static MigrateOutcome Migrate(out string detail) => MigrateCore(Root, LegacyRoot, out detail);

    /// <summary>可指定目录的迁移实现（--migratetest 用临时目录跑，绝不碰真实用户数据）</summary>
    internal static MigrateOutcome MigrateCore(string target, string legacy, out string detail)
    {
        detail = "";
        try
        {
            if (HasRealContent(target))
            {
                detail = $"数据目录已有内容，跳过迁移（{target}）";
                return MigrateOutcome.NotNeeded;
            }

            if (!HasAnyFile(legacy))
            {
                detail = "未发现旧版本数据，按全新用户启动";
                return MigrateOutcome.NotNeeded;
            }

            Directory.CreateDirectory(target);
            var copied = 0;
            var failed = new List<string>();
            CopyTree(legacy, target, ref copied, failed);

            detail = copied > 0
                ? $"已从 {legacy} 迁移 {copied} 个文件到 {target}（旧目录保留可回滚）"
                : $"迁移未复制到任何文件（{legacy}），按全新配置启动";

            if (failed.Count > 0)
            {
                detail += $"；{failed.Count} 个文件复制失败：{string.Join("、", failed.Take(5))}";
            }

            if (copied > 0)
            {
                // 关键文件校验：缺任何一项都提示，让用户知道可能要重新排布局
                var missing = new[] { "layout.json", "config.json" }
                    .Where(f => !File.Exists(Path.Combine(target, f)))
                    .ToList();
                if (missing.Count > 0) detail += $"；未搬到关键文件：{string.Join("、", missing)}";
            }

            return copied > 0 ? MigrateOutcome.Migrated : MigrateOutcome.Failed;
        }
        catch (Exception ex)
        {
            detail = $"迁移失败，按全新配置启动：{ex.GetType().Name} {ex.Message}";
            return MigrateOutcome.Failed;
        }
    }

    private static void CopyTree(string from, string to, ref int copied, List<string> failed)
    {
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var dest = Path.Combine(to, Path.GetFileName(file));
            try
            {
                File.Copy(file, dest, overwrite: false);
                copied++;
            }
            catch (Exception)
            {
                // 目标已存在（不计失败）/ 源被占用 / 无权限 —— 都不阻断搬迁
                if (!File.Exists(dest)) failed.Add(Path.GetFileName(file));
            }
        }

        foreach (var dir in Directory.EnumerateDirectories(from))
        {
            var sub = Path.Combine(to, Path.GetFileName(dir));
            try { Directory.CreateDirectory(sub); }
            catch (Exception) { failed.Add(Path.GetFileName(dir) + "\\"); continue; }
            CopyTree(dir, sub, ref copied, failed);
        }
    }

    private static bool HasAnyFile(string dir)
    {
        try
        {
            return Directory.Exists(dir)
                && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>「有真实数据」判定：日志不算（诊断实例先写日志会把目录弄脏，
    /// 若把日志算作数据，正式启动时会误判"已迁移"而跳过，等于丢布局）。</summary>
    internal static bool HasRealContent(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return false;
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(f);
                if (name.Equals("launch.log", StringComparison.OrdinalIgnoreCase)) continue;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }
}
