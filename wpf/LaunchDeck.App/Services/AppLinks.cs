namespace LaunchDeck.Services;

/// <summary>
/// v2.5.0 对外链接与联系方式，集中一处便于开源时替换（GitHub 仓库地址、反馈邮箱）。
/// 开源仓建好后只需填 <see cref="RepoOwner"/>，关于页 / Issues 入口 / 检查更新三处同时生效。
/// </summary>
public static class AppLinks
{
    /// <summary>GitHub 账号名 —— 开源仓建好后填这里（例："yisun-app"）。留空 = 尚未开放。</summary>
    public const string RepoOwner = "waynewu56-spec";

    /// <summary>仓库名</summary>
    public const string RepoName = "yisun";

    /// <summary>反馈邮箱（素材 M5）</summary>
    public const string ContactEmail = "826702018@qq.com";

    /// <summary>仓库是否已开放（未开放时相关按钮置灰 + 说明，不留空区块、不误导点击）</summary>
    public static bool RepoReady => !string.IsNullOrWhiteSpace(RepoOwner);

    public static string RepoUrl => $"https://github.com/{RepoOwner}/{RepoName}";
    public static string IssuesUrl => RepoUrl + "/issues";
    public static string ReleasesUrl => RepoUrl + "/releases/latest";
    public static string LatestReleaseApi => $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    /// <summary>仓库未开放时的统一说明</summary>
    public const string RepoPendingNote = "开源仓库正在准备中，开放后这里会换成可点击的地址；在此之前请用邮箱反馈。";
}
