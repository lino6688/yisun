using System.IO;
using System.Text;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.4.0（改名迁移）自检：--migratetest
/// 全部在 %TEMP% 下的临时目录里跑，绝不碰真实用户数据；结果写 %TEMP%\yisun-migratetest.log。
/// 覆盖：N1 老用户升级搬迁 / N1 旧目录保留 / N2 已有数据不覆盖 /
///       N2b 目录里只有日志时仍要迁移（诊断实例污染目录的坑）/ N3 全新用户不动。
/// </summary>
public partial class App
{
    private static void RunMigrateTest()
    {
        var log = new List<string>();
        var pass = 0;
        var fail = 0;

        void Check(string name, bool ok, string detail)
        {
            if (ok) { pass++; log.Add($"PASS {name} — {detail}"); }
            else { fail++; log.Add($"FAIL {name} — {detail}"); }
        }

        var root = Path.Combine(Path.GetTempPath(), "yisun-migrate-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            // ---------- N1：旧目录有数据、新目录不存在 ----------
            var oldA = Path.Combine(root, "a", "LaunchDeck");
            var newA = Path.Combine(root, "a", "Yisun");
            Directory.CreateDirectory(Path.Combine(oldA, "cache"));
            File.WriteAllText(Path.Combine(oldA, "layout.json"), "{\"page\":2}");
            File.WriteAllText(Path.Combine(oldA, "config.json"), "{\"bg\":\"snapshot\"}");
            File.WriteAllText(Path.Combine(oldA, "folders.json"), "[]");
            File.WriteAllText(Path.Combine(oldA, "cache", "abc.png"), "PNG");

            var r1 = AppPaths.MigrateCore(newA, oldA, out var d1);
            Check("N1 老用户升级迁移", r1 == AppPaths.MigrateOutcome.Migrated, d1);
            Check("N1 文件全搬且内容一致", Snapshot(newA) == Snapshot(oldA),
                $"新目录 {Snapshot(newA).Replace("|", " ")}");
            Check("N1 旧目录保留（可回滚）",
                File.Exists(Path.Combine(oldA, "layout.json")) && File.Exists(Path.Combine(oldA, "config.json")),
                "旧 layout.json/config.json 仍在");

            // ---------- N2：新目录已有数据 → 跳过、不覆盖 ----------
            File.WriteAllText(Path.Combine(newA, "layout.json"), "{\"page\":9}");
            var r2 = AppPaths.MigrateCore(newA, oldA, out var d2);
            Check("N2 已有数据跳过迁移", r2 == AppPaths.MigrateOutcome.NotNeeded, d2);
            Check("N2 不覆盖已有布局",
                File.ReadAllText(Path.Combine(newA, "layout.json")) == "{\"page\":9}",
                "新目录 layout.json 保持原样");

            // ---------- N2b：新目录只有 launch.log（诊断实例先落日志）→ 仍要迁移 ----------
            var oldB = Path.Combine(root, "b", "LaunchDeck");
            var newB = Path.Combine(root, "b", "Yisun");
            Directory.CreateDirectory(oldB);
            Directory.CreateDirectory(newB);
            File.WriteAllText(Path.Combine(oldB, "layout.json"), "{\"page\":1}");
            File.WriteAllText(Path.Combine(newB, "launch.log"), "diagnostic noise");

            var r3 = AppPaths.MigrateCore(newB, oldB, out var d3);
            Check("N2b 目录内只有日志仍触发迁移", r3 == AppPaths.MigrateOutcome.Migrated, d3);
            Check("N2b 布局已搬入",
                File.Exists(Path.Combine(newB, "layout.json")),
                "新目录出现 layout.json");

            // ---------- N3：全新机器，无旧目录 ----------
            var oldC = Path.Combine(root, "c", "LaunchDeck");
            var newC = Path.Combine(root, "c", "Yisun");
            var r4 = AppPaths.MigrateCore(newC, oldC, out var d4);
            Check("N3 全新用户不迁移", r4 == AppPaths.MigrateOutcome.NotNeeded, d4);
            Check("N3 不新建空目录", !Directory.Exists(newC), "新目录未被创建");
        }
        catch (Exception ex)
        {
            fail++;
            log.Add($"FAIL 异常 — {ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { /* ignore */ }
        }

        var sb = new StringBuilder();
        sb.AppendLine($"===== yisun migratetest {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
        foreach (var line in log) sb.AppendLine(line);
        sb.AppendLine($"汇总：PASS {pass} / FAIL {fail}");
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "yisun-migratetest.log"), sb.ToString());
        }
        catch { /* ignore */ }
    }

    /// <summary>目录快照：相对路径 + 内容，用于比对「搬得一模一样」</summary>
    private static string Snapshot(string dir)
    {
        if (!Directory.Exists(dir)) return "<missing>";
        return string.Join("|", Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/') + "=" + File.ReadAllText(f))
            .OrderBy(x => x, StringComparer.Ordinal));
    }
}
