#if DEBUG
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.9.0（I-07）多语言自检：--langtest
///
/// 只查"翻译本身有没有漏/有没有对不上"，不查译得好不好（那是 I-06 走查的事）：
///   T1 两本字典都能被 XAML 加载器读出来
///   T2 key 集合完全一致（缺项 / 多余项逐条列出）
///   T3 同一 key 的占位符集合一致（RK-I2：英文语序不同，但 {0}/{1} 必须对得上）
///   T4 英文值不含中日韩汉字（语言名"简体中文"是唯一例外，故意保留原文）
///   T5 没有空值
///   T6 语言解析：system 跟随 UICulture，zh/en 强制覆盖
/// 结果写 %TEMP%\yisun-langtest.log。
/// </summary>
public partial class App
{
    /// <summary>英文界面里刻意保留中文的 key（语言名自己）</summary>
    private static readonly HashSet<string> CjkAllowedInEn = new(StringComparer.Ordinal) { "Set.Language.Zh" };

    private static void RunLangTest()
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
            var zh = LoadLangDict("zh", out var zhErr);
            var en = LoadLangDict("en", out var enErr);
            Check("T1a 中文字典可加载", zh is not null && zh.Count > 0,
                zh is null ? zhErr : $"{zh.Count} 条");
            Check("T1b 英文字典可加载", en is not null && en.Count > 0,
                en is null ? enErr : $"{en.Count} 条");
            if (zh is null || en is null)
            {
                log.Add($"汇总：PASS {pass} / FAIL {fail}");
                return;
            }

            // ---------- T2 key 集合 ----------
            var missing = zh.Keys.Except(en.Keys, StringComparer.Ordinal).OrderBy(x => x).ToList();
            var extra = en.Keys.Except(zh.Keys, StringComparer.Ordinal).OrderBy(x => x).ToList();
            Check("T2 两本字典 key 一致", missing.Count == 0 && extra.Count == 0,
                missing.Count == 0 && extra.Count == 0
                    ? $"共 {zh.Count} 个 key"
                    : $"英文缺 {missing.Count} 个：{string.Join(", ", missing.Take(6))}"
                      + (extra.Count > 0 ? $"；英文多 {extra.Count} 个：{string.Join(", ", extra.Take(6))}" : ""));

            // ---------- T3 占位符 ----------
            var ph = new Regex(@"\{\d+\}", RegexOptions.Compiled);
            var phBad = new List<string>();
            foreach (var key in zh.Keys.Where(en.ContainsKey))
            {
                var a = ph.Matches(zh[key]).Select(m => m.Value).Distinct().OrderBy(x => x, StringComparer.Ordinal);
                var b = ph.Matches(en[key]).Select(m => m.Value).Distinct().OrderBy(x => x, StringComparer.Ordinal);
                if (!a.SequenceEqual(b))
                {
                    phBad.Add($"{key}: zh[{string.Join("", a)}] vs en[{string.Join("", b)}]");
                }
            }
            Check("T3 占位符一致", phBad.Count == 0,
                phBad.Count == 0 ? "全部对齐" : string.Join("；", phBad.Take(4)));

            // ---------- T4 英文里不该有汉字 ----------
            var cjk = new Regex(@"[\u4e00-\u9fff]");
            var cjkBad = en.Where(kv => !CjkAllowedInEn.Contains(kv.Key) && cjk.IsMatch(kv.Value))
                .Select(kv => kv.Key).OrderBy(x => x).ToList();
            Check("T4 英文文案无残留中文", cjkBad.Count == 0,
                cjkBad.Count == 0 ? "零残留" : $"{cjkBad.Count} 条：{string.Join(", ", cjkBad.Take(6))}");

            // ---------- T5 无空值 ----------
            var emptyZh = zh.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).ToList();
            var emptyEn = en.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).ToList();
            Check("T5 没有空文案", emptyZh.Count == 0 && emptyEn.Count == 0,
                emptyZh.Count == 0 && emptyEn.Count == 0
                    ? "zh/en 均非空"
                    : $"zh 空 {emptyZh.Count}：{string.Join(", ", emptyZh.Take(4))}；en 空 {emptyEn.Count}：{string.Join(", ", emptyEn.Take(4))}");

            // ---------- T6 语言解析 ----------
            var resOk = Loc.Resolve(UiLang.Zh) == "zh" && Loc.Resolve(UiLang.En) == "en";
            var sysLang = Loc.Resolve(UiLang.System);
            Check("T6 语言解析", resOk && (sysLang == "zh" || sysLang == "en"),
                $"zh→{Loc.Resolve(UiLang.Zh)} en→{Loc.Resolve(UiLang.En)} 系统→{sysLang}"
                + $"（UICulture={System.Globalization.CultureInfo.CurrentUICulture.Name}）");

            // 参考信息：长文案长度比（RK-I3 布局挤压的预警，不做判定）
            var longKeys = new[] { "Set.FolderGrid.Desc", "Set.Background.NoteWin11", "Set.GridLimit", "Set.Help.KeysBody", "Set.About.PrivacyDesc" };
            foreach (var k in longKeys)
            {
                if (zh.TryGetValue(k, out var z) && en.TryGetValue(k, out var e))
                {
                    log.Add($"INFO {k} 长度 zh={z.Length} en={e.Length}（英文/中文 {e.Length / (double)Math.Max(1, z.Length):F2}）");
                }
            }
        }
        catch (Exception ex)
        {
            fail++;
            log.Add($"FAIL 异常 — {ex.GetType().Name} {ex.Message}");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"===== yisun langtest {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
        foreach (var line in log) sb.AppendLine(line);
        sb.AppendLine($"汇总：PASS {pass} / FAIL {fail}");
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "yisun-langtest.log"), sb.ToString(), Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    /// <summary>直接按 pack URI 读字典内容（不走 Loc，避免依赖"当前生效语言"）</summary>
    private static Dictionary<string, string>? LoadLangDict(string lang, out string error)
    {
        error = "";
        try
        {
            var d = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Resources/Lang.{lang}.xaml", UriKind.Absolute)
            };
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var k in d.Keys)
            {
                if (k is string key && d[k] is string v) map[key] = v;
            }
            return map;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return null;
        }
    }
}
#endif
