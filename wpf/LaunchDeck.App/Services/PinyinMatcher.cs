using System.Collections.Concurrent;
using System.Globalization;

namespace LaunchDeck.Services;

/// <summary>
/// FR-50 拼音首字母（BUG-007）。匹配逻辑见 <see cref="SearchIndex"/>（预建索引，逐键只做 IndexOf）。
/// 拼音首字母用 zh-CN 排序规则对 GB2312 一级汉字按拼音序的段首字做二分，
/// 不依赖任何码表文件或第三方拼音库，覆盖常用汉字；非汉字（英文/数字）按原字符参与匹配。
/// </summary>
public static class PinyinMatcher
{
    /// <summary>GB2312 一级汉字（按拼音排序）各声母段的首字</summary>
    private static readonly char[] Boundaries =
    {
        '啊', '芭', '擦', '搭', '蛾', '发', '噶', '哈', '击', '喀', '垃',
        '妈', '拿', '哦', '啪', '期', '然', '撒', '塌', '挖', '昔', '压', '匝'
    };

    /// <summary>与 Boundaries 对应的声母（无 I / U / V）</summary>
    private const string Letters = "ABCDEFGHJKLMNOPQRSTWXYZ";

    private static readonly CompareInfo ZhCompare =
        CultureInfo.GetCultureInfo("zh-CN").CompareInfo;

    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.Ordinal);

    /// <summary>名称 → 拼音首字母串（小写）。缓存避免每次键入重算。</summary>
    public static string Initials(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        return Cache.GetOrAdd(name, Compute);
    }

    private static string Compute(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                sb.Append(char.ToLowerInvariant(ch));
                continue;
            }
            var letter = InitialOf(ch);
            if (letter != '\0') sb.Append(char.ToLowerInvariant(letter)); // 统一小写，避免大写首字母与查询不匹配
        }
        return sb.ToString();
    }

    /// <summary>单字声母；非一级汉字返回 '\0'（不参与首字母，仍可用名称直接匹配）</summary>
    private static char InitialOf(char ch)
    {
        if (ch < 0x4E00 || ch > 0x9FFF) return '\0';
        var lo = 0;
        var hi = Boundaries.Length - 1;
        var found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (ZhCompare.Compare(ch.ToString(), Boundaries[mid].ToString()) >= 0)
            {
                found = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return found < 0 ? '\0' : Letters[found];
    }

}
