using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using LaunchDeck.Models;
using Windows.Management.Deployment;

namespace LaunchDeck.Services;

/// <summary>UWP 应用枚举（PackageManager WinRT）+ Logo 提取入缓存</summary>
public static class UwpScanner
{
    public static List<AppEntry> Scan()
    {
        var result = new List<AppEntry>();
        // BUG-026：按 PackageFamilyName 去重（同一包内多个入口只留一条），而不是按 AUMID
        var seenFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var pm = new PackageManager();
            // FindPackagesForUser("") = 当前用户，标准权限即可
            foreach (var pkg in pm.FindPackagesForUser(string.Empty))
            {
                try
                {
                    if (pkg.IsFramework) continue;

                    var id = pkg.Id;
                    var family = id?.FamilyName;
                    if (string.IsNullOrEmpty(family)) continue;
                    if (!seenFamilies.Add(family)) continue;

                    // 同一包存在多个入口时优先主入口（AUMID 以 "!App" 结尾），否则取第一个
                    var apps = pkg.GetAppListEntries()?.ToList();
                    if (apps is null || apps.Count == 0) continue;
                    var app = apps.FirstOrDefault(a =>
                                  a.AppUserModelId?.EndsWith("!App", StringComparison.OrdinalIgnoreCase) == true)
                              ?? apps[0];
                    var aumid = app.AppUserModelId;
                    if (string.IsNullOrWhiteSpace(aumid)) continue;

                    var name = app.DisplayInfo?.DisplayName;
                    if (string.IsNullOrWhiteSpace(name)) name = pkg.DisplayName;
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    // Logo 提取为 PNG 缓存（后台线程执行；失败则留占位符）
                    var cacheFile = IconCache.CacheFileFor(aumid);
                    if (!File.Exists(cacheFile))
                    {
                        TryExtractLogo(app, cacheFile);
                    }

                    result.Add(new AppEntry
                    {
                        Name = name,
                        Kind = "uwp",
                        Target = aumid,
                        Source = ScanSources.InstalledLabel
                    });
                }
                catch
                {
                    // 单个包元数据读取失败不影响整体
                }
            }
        }
        catch
        {
            // 企业策略等导致枚举失败：跳过 UWP 来源
        }

        return result;
    }

    private static void TryExtractLogo(Windows.ApplicationModel.Core.AppListEntry app, string cacheFile)
    {
        try
        {
            var logo = app.DisplayInfo?.GetLogo(new Windows.Foundation.Size(256, 256));
            if (logo is null) return;

            using var rtStream = logo.OpenReadAsync().GetAwaiter().GetResult();
            using var netStream = rtStream.AsStream();

            var decoder = BitmapDecoder.Create(netStream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return;

            // 与 win32 图标同规格归一化（裁边+方画布），保证视觉大小一致
            IconCache.SavePng(IconCache.Normalize(decoder.Frames[0]), cacheFile);
        }
        catch
        {
            // 该包 logo 不可读：留占位符
        }
    }
}
