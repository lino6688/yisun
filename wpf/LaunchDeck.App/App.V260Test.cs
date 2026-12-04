#if DEBUG
using System.IO;
using System.Text;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.6.0 自检：--v260test
///
/// 覆盖方案 v1.0 里能脱离界面验证的验收口径：
///   V1/V2/V3 → 任意分辨率下，滑杆能停的每个值主网格都画得出来（列宽密度 ≤ 56%、行距放得下图标 + 标签）
///   V4       → 老配置越界值被收口（ClampIcon / MaxCols / MaxRows）
///   V5/V6    → 背景档位与模糊强度迁移（4 档 → 2 档、不透明度 → 两档；v2.7.0 删「关闭」）
///   V7       → 扫描间隔字段保留、界面语义改成开关
///   V9       → 来源开关映射与"关掉某类来源"的过滤真的生效（走真实扫描，只读文件系统）
/// v2.6.2 补 G1~G3：同一组「列×行×图标」，自动档与手动档的几何必须逐位相等
///   （行距 = 可用区高 ÷ 行数），且任何合法组合都不溢出 band、不把标签字形挤掉。
/// 结果写 %TEMP%\yisun-v260test.log。
/// </summary>
public partial class App
{
    private static void RunV260Test()
    {
        var log = new List<string>();
        var pass = 0;
        var fail = 0;

        void Check(string name, bool ok, string detail)
        {
            if (ok) { pass++; log.Add($"PASS {name} — {detail}"); }
            else { fail++; log.Add($"FAIL {name} — {detail}"); }
        }

        try
        {
            // ---------- L1：列数上限（按屏宽反推，不能超过密度线允许的列宽） ----------
            var colCases = new (double W, int Expect)[]
            {
                (1280, 7), (1366, 7), (1600, 9), (1920, 11), (2560, 15), (3840, 16)
            };
            var badCols = colCases
                .Where(c => LayoutLimits.MaxCols(c.W) != c.Expect)
                .Select(c => $"{c.W}→{LayoutLimits.MaxCols(c.W)}（期望 {c.Expect}）")
                .ToList();
            Check("L1 列数上限矩阵", badCols.Count == 0,
                badCols.Count == 0
                    ? string.Join(" / ", colCases.Select(c => $"{c.W}→{c.Expect}"))
                    : string.Join("；", badCols));

            // ---------- L2：行数上限（行距必须放得下最小图标 + 标签） ----------
            var rowCases = new (double W, double H, int Expect)[]
            {
                (1366, 768, 4), (1920, 1080, 7), (2560, 1440, 7), (1280, 720, 4)
            };
            var badRows = rowCases
                .Where(c => LayoutLimits.MaxRows(c.W, c.H) != c.Expect)
                .Select(c => $"{c.W}×{c.H}→{LayoutLimits.MaxRows(c.W, c.H)}（期望 {c.Expect}）")
                .ToList();
            Check("L2 行数上限矩阵", badRows.Count == 0,
                badRows.Count == 0
                    ? string.Join(" / ", rowCases.Select(c => $"{c.W}×{c.H}→{c.Expect}"))
                    : string.Join("；", badRows));

            // ---------- L3：滑块可达的每个值都必须画得出来（V2/V3 的核心口径） ----------
            var screens = new (double W, double H)[]
            {
                (1366, 768), (1440, 900), (1920, 1080), (1920, 1200), (2560, 1440), (3840, 2160)
            };
            var violations = new List<string>();
            foreach (var (w, h) in screens)
            {
                var maxCols = LayoutLimits.MaxCols(w);
                var maxRows = LayoutLimits.MaxRows(w, h);
                for (var cols = LayoutLimits.MinCols; cols <= maxCols; cols++)
                {
                    var cellW = w / (cols + 1);
                    var maxIcon = LayoutLimits.MaxIcon(w, cols);
                    var ratio = maxIcon / cellW;
                    if (ratio > LayoutSpec.IconFillMax + 1e-6)
                        violations.Add($"{w:F0}×{h:F0} {cols}列 图标{maxIcon}/列宽{cellW:F0}={ratio:P0}");
                    if (maxIcon < LayoutLimits.MinIcon)
                        violations.Add($"{w:F0}×{h:F0} {cols}列 上限 {maxIcon} < 最小档 88");
                }
                // 行方向：上限行数的行距必须 ≥ 最小图标 + 该档标签
                var L = LayoutSpec.Solve(w, h);
                var pitch = (L.BandBottom - L.BandTop) / maxRows;
                var need = LayoutLimits.MinIcon + LayoutSpec.LabelAllowanceFor(LayoutLimits.MinIcon);
                if (pitch < need)
                    violations.Add($"{w:F0}×{h:F0} 行数{maxRows} 行距{pitch:F0} < 需要{need:F0}");
            }
            Check("L3 任意分辨率：滑块可达值全部画得出（密度 ≤56%、行距够）",
                violations.Count == 0,
                violations.Count == 0 ? $"{screens.Length} 个分辨率 × 全部列数通过" : string.Join("；", violations.Take(6)));

            // ---------- L4：自动档自己也要守上限（否则实况条永远在报"设定不符"） ----------
            var autoBad = new List<string>();
            foreach (var (w, h) in screens)
            {
                var L = LayoutSpec.Solve(w, h);
                if (L.Cols > LayoutLimits.MaxCols(w))
                    autoBad.Add($"{w:F0}: 自动 {L.Cols} 列 > 上限 {LayoutLimits.MaxCols(w)}");
                if (L.Rows > LayoutLimits.MaxRows(w, h))
                    autoBad.Add($"{w:F0}: 自动 {L.Rows} 行 > 上限 {LayoutLimits.MaxRows(w, h)}");
                var maxIcon = LayoutLimits.MaxIcon(w, L.Cols);
                if (L.Icon > maxIcon)
                    autoBad.Add($"{w:F0}: 自动图标 {L.Icon} > 上限 {maxIcon}");
            }
            Check("L4 自动优先档不超上限", autoBad.Count == 0,
                autoBad.Count == 0 ? "6 个分辨率自动档均在范围内" : string.Join("；", autoBad));

            // ---------- L5：老配置越界值的收口（V4） ----------
            Check("L5a 1920 上 96px + 11 列 → 收到 88px", LayoutLimits.ClampIcon(96, 1920, 11) == 88,
                $"ClampIcon(96,1920,11)={LayoutLimits.ClampIcon(96, 1920, 11)}");
            Check("L5b 不越界时原样保留", LayoutLimits.ClampIcon(96, 1920, 4) == 96,
                $"ClampIcon(96,1920,4)={LayoutLimits.ClampIcon(96, 1920, 4)}");
            Check("L5c 16 列上限在 1920 上为 11", LayoutLimits.MaxCols(1920) == 11,
                $"MaxCols(1920)={LayoutLimits.MaxCols(1920)}");

            // ---------- L6：v2.6.0 设置项迁移（V5/V6/V7） ----------
            // v2.6.1：固定来源从 wallpaper 改回 snapshot，老配置（含已迁到 rev10 的）都要收回
            var old = new AppConfig
            {
                BackgroundMode = "transparent",
                BackdropSource = "wallpaper",
                BackdropSourceRev = ConfigMigration.BackdropRevV260,
                OverlayAlpha = 63,
                RescanIntervalMin = 0
            };
            var notes = ConfigMigration.Apply(old);
            var migrated = string.Equals(old.BackgroundMode, "acrylic", StringComparison.Ordinal)
                && string.Equals(old.BackdropSource, ConfigMigration.BackdropFixed, StringComparison.Ordinal)
                && old.BackdropSourceRev >= ConfigMigration.BackdropRevV261
                && old.OverlayAlpha == 45
                && old.RescanIntervalMin == 30;
            Check($"L6a 老配置迁移（{notes.Count} 处改动）", migrated,
                $"档位={old.BackgroundMode} 来源={old.BackdropSource} rev={old.BackdropSourceRev} "
                + $"alpha={old.OverlayAlpha} 间隔={old.RescanIntervalMin}；{string.Join("；", notes)}");

            var again = ConfigMigration.Apply(old);
            Check("L6b 迁移幂等（第二次 0 处改动）", again.Count == 0,
                again.Count == 0 ? "无变动" : string.Join("；", again));

            var light = new AppConfig { BackgroundMode = "solidLight" };
            ConfigMigration.Apply(light);
            Check("L6c 纯色浅色 → 纯色", light.BackgroundMode == "solid", $"→ {light.BackgroundMode}");

            // ---------- L7：模糊强度两档（v2.7.0 删「关闭」） ----------
            var alphaCases = new (int In, int Expect)[]
            {
                (0, 20), (7, 20), (12, 20), (20, 20), (32, 20), (33, 45), (45, 45), (63, 45), (100, 45)
            };
            var badAlpha = alphaCases
                .Where(c => ConfigMigration.SnapOverlayAlpha(c.In) != c.Expect)
                .Select(c => $"{c.In}%→{ConfigMigration.SnapOverlayAlpha(c.In)}%（期望 {c.Expect}%）")
                .ToList();
            Check("L7a 不透明度取最近档（两档 20/45）", badAlpha.Count == 0,
                badAlpha.Count == 0 ? "9 个取样全对（0 也收到 20，无「关闭」档）" : string.Join("；", badAlpha));

            // 老配置 0（原「关闭」档）→ 静默升到 20，且不再出现"关闭"这种说法
            var oldOff = new AppConfig { OverlayAlpha = 0 };
            var offNotes = ConfigMigration.Apply(oldOff);
            Check("L7b 老配置 0 → 20 静默迁移", oldOff.OverlayAlpha == ConfigMigration.AlphaMin,
                $"→ {oldOff.OverlayAlpha}%（{string.Join("；", offNotes)}）");

            Check("L7c 档位常量只剩 20/45", ConfigMigration.AlphaStops.Length == 2
                && ConfigMigration.AlphaStops[0] == 20 && ConfigMigration.AlphaStops[1] == 45,
                string.Join("/", ConfigMigration.AlphaStops));

            // 渲染层下限：配置被手工改回 0 也必须按 20 画（M-04）
            Check("L7d 渲染层下限 20（手工改 0 按 20 渲染）",
                EffectiveOverlayAlpha(0) == 20 && EffectiveOverlayAlpha(7) == 20
                && EffectiveOverlayAlpha(20) == 20 && EffectiveOverlayAlpha(45) == 45
                && EffectiveOverlayAlpha(100) == 100,
                $"0→{EffectiveOverlayAlpha(0)} 7→{EffectiveOverlayAlpha(7)} "
                + $"20→{EffectiveOverlayAlpha(20)} 45→{EffectiveOverlayAlpha(45)} 100→{EffectiveOverlayAlpha(100)}");

            // ---------- L8：来源开关映射与"关掉了哪些" ----------
            var cfgAll = new AppConfig();
            var allOn = ScanSources.FromConfig(cfgAll);
            Check("L8a 默认四类来源全开", allOn.AllOn, $"AllOn={allOn.AllOn} 描述=\"{allOn.DescribeOff()}\"");

            var cfgOff = new AppConfig { SourceDesktop = false, SourceUwp = false };
            var off = ScanSources.FromConfig(cfgOff);
            Check("L8b 关掉桌面与已安装应用 → 描述准确",
                off.DescribeOff() == $"{ScanSources.DesktopLabel}、{ScanSources.InstalledLabel}",
                $"\"{off.DescribeOff()}\"");

            // ---------- L9：真实扫描按开关过滤（只读文件系统，不写入网格） ----------
            var full = ShortcutScanner.ScanDetailed(new ScanSources());
            var onlyStart = ShortcutScanner.ScanDetailed(new ScanSources
            {
                StartMenu = true, CommonStartMenu = true, Desktop = false, Uwp = false
            });
            var leaked = onlyStart.Entries.Where(e => e.Source == ScanSources.DesktopLabel).ToList();
            Check("L9a 关掉桌面后扫描不含桌面条目", leaked.Count == 0,
                $"全开 {full.Entries.Count} 条 / 仅开始菜单 {onlyStart.Entries.Count} 条 / 泄漏 {leaked.Count} 条");
            Check("L9b 每条结果都带来源标签",
                onlyStart.Entries.Count > 0 && onlyStart.Entries.All(e => !string.IsNullOrEmpty(e.Source)),
                $"空标签 {onlyStart.Entries.Count(e => string.IsNullOrEmpty(e.Source))} 条");
            Check("L9c 关掉的来源不进 FailedSources（用户选择 ≠ 读取失败）",
                !onlyStart.FailedSources.Any(f => f.Contains("Desktop", StringComparison.OrdinalIgnoreCase)
                    || f.Contains("桌面", StringComparison.Ordinal)),
                onlyStart.FailedSources.Count == 0 ? "无失败来源" : string.Join("；", onlyStart.FailedSources.Take(3)));

            // ---------- L10：隐藏列表来源映射（sources.json 往返） ----------
            var mapPath = Path.Combine(AppPaths.Root, "sources.json");
            var hadMap = File.Exists(mapPath);
            byte[]? backup = null;
            try
            {
                if (hadMap) backup = File.ReadAllBytes(mapPath);
                var probe = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["C:\\Probe\\a.exe"] = ScanSources.StartMenuLabel,
                    ["C:\\Probe\\b.exe"] = ScanSources.DesktopLabel
                };
                LayoutStore.SaveSources(probe);
                var back = LayoutStore.LoadSources();
                Check("L10 来源映射往返（隐藏列表第二行）",
                    back.TryGetValue("C:\\probe\\A.EXE", out var v1) && v1 == ScanSources.StartMenuLabel
                    && back.TryGetValue("C:\\Probe\\b.exe", out var v2) && v2 == ScanSources.DesktopLabel,
                    $"读回 {back.Count} 条");
            }
            finally
            {
                // 自检不污染真实数据：还原或删除探针文件
                try
                {
                    if (backup is not null) File.WriteAllBytes(mapPath, backup);
                    else if (File.Exists(mapPath)) File.Delete(mapPath);
                }
                catch { /* ignore */ }
            }

            // ---------- G1~G3：v2.6.2 自动/手动行距一致（方案《行距不一致修复》§3） ----------
            // 手动档的几何 = 自动解 + 覆盖 cols/rows/icon + 重算几何，与 MainWindow.ComputeLayout 同路
            LayoutSpec.Result ManualGeom(double w, double h, int cols, int rows, double icon)
            {
                var r = LayoutSpec.Solve(w, h);
                r.Cols = cols;
                r.Rows = rows;
                r.Icon = icon;
                LayoutSpec.ApplyGeometry(r, w, r.BandBottom - r.BandTop);
                return r;
            }

            // G1：同一组「列×行×图标」，自动档与手动档的几何必须逐位相等（浮点严格 ==）
            var auto1920 = LayoutSpec.Solve(1920, 1080);
            var man1920 = ManualGeom(1920, 1080, auto1920.Cols, auto1920.Rows, auto1920.Icon);
            Check("G1 同值同排（1920×1080 自动 vs 手动）",
                man1920.PitchY == auto1920.PitchY && man1920.Air == auto1920.Air && man1920.CellW == auto1920.CellW,
                $"{auto1920.Cols}列×{auto1920.Rows}行×{auto1920.Icon:F0} → "
                + $"行距 {auto1920.PitchY:F2} / {man1920.PitchY:F2}，Air {auto1920.Air:F2} / {man1920.Air:F2}");

            // G2：行距只由「行数 + 可用区」决定 —— 换图标档位、换模式都不得变形
            var g2Bad = new List<string>();
            var g2Screens = new (double W, double H)[] { (1366, 768), (1920, 1080), (2560, 1440) };
            foreach (var (w, h) in g2Screens)
            {
                var auto = LayoutSpec.Solve(w, h);
                var bandH = auto.BandBottom - auto.BandTop;
                for (var rows = LayoutLimits.MinRows; rows <= LayoutLimits.MaxRows(w, h); rows++)
                {
                    var p1 = ManualGeom(w, h, auto.Cols, rows, auto.Icon).PitchY;
                    var p2 = ManualGeom(w, h, auto.Cols, rows, LayoutLimits.MinIcon).PitchY;
                    var want = bandH / rows;
                    if (Math.Abs(p1 - want) > 1e-9 || Math.Abs(p2 - want) > 1e-9)
                        g2Bad.Add($"{w:F0}×{h:F0} {rows}行 行距 {p1:F1}/{p2:F1} ≠ {want:F1}");
                }
            }
            Check("G2 多分辨率：行距 = 可用区高 ÷ 行数（与图标档、模式无关）", g2Bad.Count == 0,
                g2Bad.Count == 0 ? "3 分辨率 × 全部合法行数通过" : string.Join("；", g2Bad.Take(5)));

            // G3：铺满不得溢出 band（压到页码点），也不得把标签字形挤掉
            //     合法组合 = 滑杆能停的（图标 ≤ MaxIcon(w, cols, h, rows)，行 ≤ MaxRows），
            //     这些组合下行距必须放得下「图标 + 该档标签」，一个都不许挤。
            var g3Bad = new List<string>();
            var g3Slack = double.MaxValue;
            foreach (var (w, h) in screens)
            {
                var probe = LayoutSpec.Solve(w, h);
                var bandH = probe.BandBottom - probe.BandTop;
                var maxCols = LayoutLimits.MaxCols(w);
                var maxRows = LayoutLimits.MaxRows(w, h);
                for (var cols = LayoutLimits.MinCols; cols <= maxCols; cols++)
                {
                    for (var rows = LayoutLimits.MinRows; rows <= maxRows; rows++)
                    {
                        var pitch = bandH / rows;
                        var rowCap = LayoutLimits.MaxIcon(w, cols, h, rows);
                        if (rows * pitch > bandH + 1e-6)
                            g3Bad.Add($"{w:F0}×{h:F0} {cols}列{rows}行 溢出 {rows * pitch - bandH:F1}px");
                        foreach (var icon in LayoutSpec.IconSteps.Where(s => s <= rowCap))
                        {
                            var slack = pitch - (icon + LayoutSpec.LabelAllowanceFor(icon));
                            if (slack < g3Slack) g3Slack = slack;
                            if (slack < -1e-6)
                                g3Bad.Add($"{w:F0}×{h:F0} {cols}列{rows}行 图标{icon} 挤压 {-slack:F1}px");
                        }
                    }
                }
            }
            Check("G3 全组合：不溢出 band、标签不被挤掉字形", g3Bad.Count == 0,
                g3Bad.Count == 0 ? $"最小余量 {g3Slack:F1}px（≥0 即放得下）" : string.Join("；", g3Bad.Take(5)));

            // G4：行高约束真的会收紧图标上限（1366×768 四行：128 放不下 → 收到 104）
            var cap3 = LayoutLimits.MaxIcon(1366, 4, 768, 3);
            var cap4 = LayoutLimits.MaxIcon(1366, 4, 768, 4);
            Check("G4 图标上限随行数收紧", cap4 < cap3 && cap4 == 104,
                $"1366×768 4列：3行→{cap3}px，4行→{cap4}px");
        }
        catch (Exception ex)
        {
            fail++;
            log.Add($"FAIL 异常 — {ex.GetType().Name} {ex.Message}");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"===== yisun v260test {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
        foreach (var line in log) sb.AppendLine(line);
        sb.AppendLine($"汇总：PASS {pass} / FAIL {fail}");
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "yisun-v260test.log"), sb.ToString(), Encoding.UTF8);
        }
        catch { /* ignore */ }
    }
}
#endif
