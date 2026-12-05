using System.Globalization;
using System.Windows;

namespace LaunchDeck.Services;

/// <summary>界面语言选择（I-02：跟随系统 / 简体中文 / English）</summary>
public enum UiLang
{
    System = 0,
    Zh = 1,
    En = 2
}

/// <summary>
/// v2.9.0（I-01~I-07）多语言基础设施。
///
/// 做法：两本 <c>Resources/Lang.*.xaml</c> 资源字典，XAML 侧一律 <c>{DynamicResource S.Xxx}</c>，
/// C# 侧一律 <c>Loc.T("S.Xxx")</c>。切换时只替换 Application.Resources.MergedDictionaries 里的
/// 那一本 —— DynamicResource 会自己重绘，不需要重启，也不需要重建窗口。
///
/// 三条自我约束：
///   ① 只翻译"用户看得见的文案"；日志、异常消息保持中文（面向开发者，翻了反而难搜）。
///   ② 动态拼接一律走占位符模板（{0}/{1}），不做字符串相加 —— 英文语序和中文不同（RK-I2）。
///   ③ 任何 key 取不到都退回中文那本，再取不到返回 key 本身：界面上出现 "S.Xxx" 说明漏了，
///      但不会因为缺一条文案就崩。
/// </summary>
public static class Loc
{
    public const string LangZh = "zh";
    public const string LangEn = "en";
    public const string CfgSystem = "system";

    private static ResourceDictionary? _current;
    private static ResourceDictionary? _zhFallback;
    /// <summary>常驻的"活字典"：所有可见 key 都写在这本里，切换语言 = 原地覆写它的值</summary>
    private static readonly ResourceDictionary _live = new();
    private static bool _liveAttached;
    private static readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    /// <summary>当前生效语言（zh / en）</summary>
    public static string Current { get; private set; } = LangZh;

    /// <summary>用户在设置里的选择（可能仍是"跟随系统"）</summary>
    public static UiLang Choice { get; private set; } = UiLang.System;

    /// <summary>语言真的换了才触发（用于刷新 C# 侧那些不是绑定的文本）</summary>
    public static event Action? Changed;

    /// <summary>启动入口：读配置 → 定语言 → 装字典</summary>
    public static void Init(string? cfgValue)
    {
        Choice = Parse(cfgValue);
        Apply(Resolve(Choice), notify: false);
    }

    public static UiLang Parse(string? cfgValue) => (cfgValue ?? CfgSystem).Trim().ToLowerInvariant() switch
    {
        "zh" or "zh-cn" or "zh-hans" => UiLang.Zh,
        "en" or "en-us" => UiLang.En,
        _ => UiLang.System
    };

    public static string ToCfg(UiLang lang) => lang switch
    {
        UiLang.Zh => LangZh,
        UiLang.En => LangEn,
        _ => CfgSystem
    };

    /// <summary>选择 → 实际生效语言。跟随系统时只认中文/非中文两分，不做第三门语言。</summary>
    public static string Resolve(UiLang choice) => choice switch
    {
        UiLang.Zh => LangZh,
        UiLang.En => LangEn,
        _ => IsChineseSystem() ? LangZh : LangEn
    };

    private static bool IsChineseSystem()
    {
        var name = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        // 繁体/简体都算中文（当前只提供简体文案，繁体环境也不该突然变英文）
        return string.Equals(name, "zh", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>设置页调用：换语言并通知界面（落盘由调用方负责）</summary>
    public static void SetChoice(UiLang choice)
    {
        Choice = choice;
        Apply(Resolve(choice), notify: true);
    }

    private static void Apply(string lang, bool notify)
    {
        var changed = !string.Equals(Current, lang, StringComparison.Ordinal);
        _current = Load(lang);
        if (_zhFallback is null) _zhFallback = Load(LangZh);

        _values.Clear();
        Fill(_values, _zhFallback);      // 先铺中文作为兜底
        Fill(_values, _current);         // 再用目标语言覆盖
        Current = lang;

        Publish(_values, notify);

        if (notify && changed) Changed?.Invoke();
    }

    /// <summary>
    /// 把文案"写进"一本常驻字典，而不是去换 MergedDictionaries 里的整本。
    ///
    /// 踩过的坑：一开始是"移除旧字典 + 插入新字典"，TryFindResource 立刻能拿到新值，
    /// 但界面上已经解析过的 {DynamicResource} 一个都不刷新（Application 级 MergedDictionaries
    /// 的增删没有把失效通知传到每个依赖项）。改成逐 key 覆写同一个字典 —— 每个 key 的
    /// Changed 都会通知到引用它的元素，这才是"换肤"能即时生效的路径。
    /// 两本字典 key 集合一致（--langtest T2 保证），所以不需要删 key。
    /// </summary>
    private static void Publish(Dictionary<string, string> values, bool notify)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        if (!_liveAttached)
        {
            // 必须追加到末尾：WPF 查 MergedDictionaries 是"后加入的优先"，
            // 插到 0 会被 App.xaml 里那本中文兜底字典（index 1）反压回去。
            app.Resources.MergedDictionaries.Add(_live);
            _liveAttached = true;
        }

        var sw = notify ? System.Diagnostics.Stopwatch.StartNew() : null;
        foreach (var kv in values) _live[kv.Key] = kv.Value;

        if (notify && sw is not null)
        {
            App.Log($"[i18n] 文案已发布：{values.Count} 条 / 用时 {sw.Elapsed.TotalMilliseconds:F1}ms "
                + $"/ probe={app.TryFindResource("Nav.General") ?? "(null)"}");
        }
    }

    private static ResourceDictionary Load(string lang)
    {
        var langName = lang == LangEn ? LangEn : LangZh;
        try
        {
            return new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Resources/Lang.{langName}.xaml", UriKind.Absolute)
            };
        }
        catch (Exception ex)
        {
            // 打包资源缺失时退回中文空字典，界面显示 key 而不是崩
            App.Log($"!! [i18n] 加载语言字典失败（{langName}）：{ex.GetType().Name} {ex.Message}");
            return new ResourceDictionary();
        }
    }

    private static void Fill(Dictionary<string, string> into, ResourceDictionary dict)
    {
        foreach (var key in dict.Keys)
        {
            if (key is not string k) continue;
            if (dict[k] is string v) into[k] = v;
        }
    }

    private static bool IsLangDictionary(ResourceDictionary d)
        => d.Source?.OriginalString.Contains("Lang.", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>当前字典里所有 key（--langtest 用）</summary>
    public static IEnumerable<string> Keys() => _current?.Keys.Cast<object>()
        .OfType<string>().OrderBy(x => x, StringComparer.Ordinal) ?? Enumerable.Empty<string>();

    public static bool Has(string key)
    {
        EnsureLoaded();
        return _values.ContainsKey(key);
    }

    public static string T(string key)
    {
        EnsureLoaded();
        if (_values.TryGetValue(key, out var v)) return v;
        return key;
    }

    /// <summary>
    /// 惰性兜底：像 --v260test 这种"纯逻辑自检"会在 Loc.Init 之前就跑，
    /// 那时字典还没装。没有值就先把中文那本读进来 —— 绝不让界面/自检里冒出 "Set.Xxx" 这种 key。
    /// </summary>
    private static void EnsureLoaded()
    {
        if (_values.Count > 0) return;
        Apply(LangZh, notify: false);
    }

    /// <summary>带占位符的文案（{0}/{1} …）；参数不足时不抛，原样返回模板</summary>
    public static string F(string key, params object?[] args)
    {
        var tpl = T(key);
        try { return string.Format(tpl, args); }
        catch (FormatException) { return tpl; }
    }
}
