using System.Runtime.CompilerServices;
using System.Text;
using LaunchDeck.Models;

namespace LaunchDeck.Services;

/// <summary>
/// FR-50 搜索索引：给每个条目预生成一条“干草堆”字符串（小写名称 + 拼音首字母 + 进程文件名；
/// 文件夹再拼上全部成员的同样信息），匹配退化为一次 <c>IndexOf</c>。
/// 逐键过滤因此不再做 ToLower / Path.GetFileName / 文化比较，也不再逐条分配字符串。
/// </summary>
public static class SearchIndex
{
    /// <summary>自身可搜文本（名称 / 拼音首字母 / 进程文件名）</summary>
    private static readonly ConditionalWeakTable<AppEntry, string> OwnCache = new();

    /// <summary>整体可搜文本（自身 + 文件夹成员）</summary>
    private static readonly ConditionalWeakTable<AppEntry, string> FullCache = new();

    private static readonly char[] Separators = { ' ', '\t', '\u3000' };

    /// <summary>拆词（多关键词按空格分开，全部命中才算匹配）</summary>
    public static string[] Tokenize(string query)
        => query.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>命中：所有关键词都出现在“自身 + 成员”文本里（文件夹成员名也能搜到）</summary>
    public static bool Matches(AppEntry entry, string[] tokens)
    {
        if (tokens.Length == 0) return true;
        var hay = FullCache.GetValue(entry, BuildFull);
        foreach (var token in tokens)
        {
            if (hay.IndexOf(token, StringComparison.Ordinal) < 0) return false;
        }
        return true;
    }

    /// <summary>仅命中自身名称/首字母（用来区分“文件夹名命中”与“成员命中”）</summary>
    public static bool MatchesOwn(AppEntry entry, string[] tokens)
    {
        if (tokens.Length == 0) return true;
        var hay = OwnCache.GetValue(entry, e => BuildOwn(e.Name, e.Target, e.Kind));
        foreach (var token in tokens)
        {
            if (hay.IndexOf(token, StringComparison.Ordinal) < 0) return false;
        }
        return true;
    }

    /// <summary>名称/成员变化后让缓存失效（重命名、并入、移出、解散）</summary>
    public static void Invalidate(AppEntry entry)
    {
        OwnCache.Remove(entry);
        FullCache.Remove(entry);
    }

    private static string BuildFull(AppEntry entry)
    {
        var own = OwnCache.GetValue(entry, e => BuildOwn(e.Name, e.Target, e.Kind));
        if (entry.Kind != "folder" || entry.Members is not { Count: > 0 }) return own;

        var sb = new StringBuilder(own.Length + entry.Members.Count * 24);
        sb.Append(own);
        foreach (var m in entry.Members)
        {
            sb.Append('\n').Append(BuildOwn(m.Name, m.Target, m.Kind));
        }
        return sb.ToString();
    }

    private static string BuildOwn(string? name, string? target, string? kind)
    {
        var sb = new StringBuilder(48);
        if (!string.IsNullOrEmpty(name))
        {
            sb.Append(name.ToLowerInvariant()).Append('\n');
            var initials = PinyinMatcher.Initials(name);
            if (initials.Length > 0) sb.Append(initials).Append('\n');
        }
        // UWP 的 Target 是 AUMID（含随机包哈希，如 ..._v826wp6bftszj!App），
        // 拿它当“进程名”匹配会搜出无关应用（"wp" 命中 TranslucentTB），因此只对 win32 取文件名。
        if (!string.IsNullOrEmpty(target) && kind != "uwp")
        {
            var file = System.IO.Path.GetFileName(target);
            if (!string.IsNullOrEmpty(file)) sb.Append(file.ToLowerInvariant()).Append('\n');
        }
        return sb.ToString();
    }
}
