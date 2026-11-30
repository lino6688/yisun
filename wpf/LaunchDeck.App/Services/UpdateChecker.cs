using System.Net.Http;
using System.Text.Json;

namespace LaunchDeck.Services;

public enum UpdateStatus
{
    /// <summary>仓库地址还没填（尚未开源），不发起任何请求</summary>
    NotConfigured,
    /// <summary>已是最新</summary>
    UpToDate,
    /// <summary>发现新版本</summary>
    Newer,
    /// <summary>网络/接口失败（超时、404、解析失败），静默失败不重试</summary>
    Failed
}

public sealed record UpdateResult(UpdateStatus Status, Version? Latest, string? Tag, string? Error)
{
    public static UpdateResult NotConfigured() =>
        new(UpdateStatus.NotConfigured, null, null, null);
}

/// <summary>
/// v2.5.0 手动检查更新（方案 §4.3）：
///   GET https://api.github.com/repos/{owner}/{repo}/releases/latest 读 tag_name，与当前 Assembly 版本比较。
/// 设计约束（实现即承诺）：
///   · 只在用户点「检查更新」时调用 —— 不启动检查、不定时轮询；
///   · 10 秒超时，失败不重试、不弹窗轰炸（只改页面一行提示）；
///   · 请求体为空、不带任何本地数据/用户标识，只带一个 User-Agent（GitHub 强制要求）；
///   · 不在软件内下载安装，有新版本只给「前往下载」链接。
/// </summary>
public static class UpdateChecker
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static string CurrentVersionText => CurrentVersion()?.ToString(3) ?? "?";

    public static Version? CurrentVersion()
    {
        try
        {
            var v = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version;
            return v is null ? null : new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>检查更新。调用方负责把结果转成界面文字。</summary>
    /// <param name="apiUrlOverride">仅供自检/诊断把请求指向本地桩；正常调用传 null。</param>
    public static Task<UpdateResult> CheckAsync(string? apiUrlOverride = null, CancellationToken ct = default)
    {
        // 仓库地址没填（未开源）时一个字节都不发出去
        if (!AppLinks.RepoReady) return Task.FromResult(UpdateResult.NotConfigured());
        return CheckCoreAsync(apiUrlOverride ?? AppLinks.LatestReleaseApi, CurrentVersion(), Timeout, ct);
    }

    /// <summary>
    /// 检查更新的实际实现（参数化以便自检：可换成本地回环地址 / 指定当前版本 / 缩短超时）。
    /// 正常调用一律走 <see cref="CheckAsync"/>，不要在外面直接传地址。
    /// </summary>
    public static async Task<UpdateResult> CheckCoreAsync(
        string apiUrl, Version? current, TimeSpan timeout, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = timeout };
            using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            req.Headers.UserAgent.ParseAdd("Yisun-UpdateChecker");   // GitHub API 必须带 UA
            req.Headers.Accept.ParseAdd("application/vnd.github+json");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);

            using var resp = await http.SendAsync(req, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                // 404 = 还没有 release 或仓库未公开；403 = 触发限流。都按失败处理，文案不指责任何人
                return new UpdateResult(UpdateStatus.Failed, null, null,
                    $"接口返回 {(int)resp.StatusCode}");
            }

            var json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("tag_name", out var tagEl)) 
                return new UpdateResult(UpdateStatus.Failed, null, null, "响应缺少 tag_name");

            var tag = tagEl.GetString() ?? "";
            var latest = ParseTag(tag);
            if (latest is null) return new UpdateResult(UpdateStatus.Failed, null, tag, "版本号无法解析");

            if (current is null) return new UpdateResult(UpdateStatus.Failed, null, tag, "当前版本未知");

            return Compare(latest, current) > 0
                ? new UpdateResult(UpdateStatus.Newer, latest, tag, null)
                : new UpdateResult(UpdateStatus.UpToDate, latest, tag, null);
        }
        catch (OperationCanceledException)
        {
            return new UpdateResult(UpdateStatus.Failed, null, null, "超时");
        }
        catch (Exception ex)
        {
            return new UpdateResult(UpdateStatus.Failed, null, null, ex.GetType().Name);
        }
    }

    /// <summary>把 "v2.5.1" / "2.5.1" / "v2.5.1-beta" 解析成 Version（只取前三段数字）。</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var s = tag.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];

        var digits = new System.Text.StringBuilder();
        foreach (var ch in s)
        {
            if (char.IsDigit(ch) || ch == '.') digits.Append(ch);
            else break;
        }

        var text = digits.ToString().Trim('.');
        if (text.Length == 0) return null;

        // Version 至少要 major.minor 两段
        var parts = text.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1) text += ".0";
        else if (parts.Length > 3) text = string.Join('.', parts.Take(3));

        return Version.TryParse(text, out var v) ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : null;
    }

    /// <summary>按语义化版本比较（忽略第四段修订号）。返回 &gt;0 表示 a 更新。</summary>
    public static int Compare(Version a, Version b)
    {
        var c = a.Major.CompareTo(b.Major);
        if (c != 0) return c;
        c = a.Minor.CompareTo(b.Minor);
        if (c != 0) return c;
        return Math.Max(a.Build, 0).CompareTo(Math.Max(b.Build, 0));
    }
}
