using System.IO;
using System.Text;
using LaunchDeck.Interop;
using LaunchDeck.Models;

namespace LaunchDeck.Services;

/// <summary>扫描结果：条目 + 失败来源（BUG-038：无权限目录需如实上报）</summary>
public sealed class ScanResult
{
    public List<AppEntry> Entries { get; } = new();
    /// <summary>读取失败/不可用的扫描来源（路径或 UWP 枚举），用于设置页与空态提示"部分来源不可用"</summary>
    public List<string> FailedSources { get; } = new();
}

/// <summary>开始菜单（系统级 + 用户级）+ 桌面 .lnk 扫描，按目标 exe 路径去重</summary>
public static class ShortcutScanner
{
    /// <summary>v2.6.0：按「应用来源」开关挑目录，并给每条结果打来源标签（隐藏列表第二行用）</summary>
    public static ScanResult ScanDetailed(ScanSources? sources = null)
    {
        var on = sources ?? new ScanSources();
        var result = new ScanResult();

        var roots = new List<(string Path, string Label, bool Enabled)>
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                ScanSources.CommonStartMenuLabel, on.CommonStartMenu),
            (Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                ScanSources.StartMenuLabel, on.StartMenu),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                ScanSources.DesktopLabel, on.Desktop),
            // 公共桌面：语义上也是"桌面快捷方式"，合并成一类开关（方案只给 4 个开关）
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                ScanSources.DesktopLabel, on.Desktop)
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (path, label, enabled) in roots)
        {
            if (string.IsNullOrEmpty(path)) continue;
            // 关掉的来源不进 FailedSources：那是"读不到"，和"用户不想要"是两件事
            if (!enabled) continue;
            if (!Directory.Exists(path))
            {
                result.FailedSources.Add(path);
                continue;
            }

            foreach (var lnk in EnumerateLnkFiles(path, result))
            {
                var target = ResolveLnk(lnk);
                if (string.IsNullOrEmpty(target)) continue;
                if (!seen.Add(target)) continue; // 同一 exe 只收录一次

                var name = Path.GetFileNameWithoutExtension(lnk);
                if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(target);

                result.Entries.Add(new AppEntry
                {
                    Name = name,
                    Kind = "win32",
                    Target = target,
                    Source = label
                });
            }
        }

        return result;
    }

    public static List<AppEntry> Scan(ScanSources? sources = null)
    {
        return ScanDetailed(sources).Entries;
    }

    private static IEnumerable<string> EnumerateLnkFiles(string dir, ScanResult result)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(dir, "*.lnk", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.System
            });
        }
        catch (Exception ex)
        {
            // BUG-038 / EX-09：企业策略限制等导致来源不可用 → 记录来源，不中断整体扫描
            result.FailedSources.Add($"{dir}（{ex.GetType().Name}）");
            yield break;
        }

        foreach (var f in files)
        {
            yield return f;
        }
    }

    /// <summary>解析 .lnk 目标；目标不存在或解析失败返回 null</summary>
    public static string? ResolveLnk(string lnkPath)
    {
        object? com = null;
        try
        {
            com = new NativeMethods.ShellLinkCoClass();
            var link = (NativeMethods.IShellLinkW)com;
            var pf = (NativeMethods.IPersistFile)com;

            if (pf.Load(lnkPath, 0) != 0) return null;

            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, NativeMethods.SLGP_RAWPATH);

            var target = sb.ToString();
            if (string.IsNullOrWhiteSpace(target)) return null;

            return File.Exists(target) ? target : null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (com is not null)
            {
                try { System.Runtime.InteropServices.Marshal.ReleaseComObject(com); } catch { /* ignore */ }
            }
        }
    }
}
