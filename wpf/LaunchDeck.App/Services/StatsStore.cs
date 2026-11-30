using System.Globalization;
using System.IO;
using System.Text.Json;

namespace LaunchDeck.Services;

/// <summary>本地使用统计（PRD 10.2 最小数据能力 / BUG-016）：按日聚合，保留 90 天，不联网。</summary>
public sealed class DayStats
{
    public string Date { get; set; } = "";
    public int Opens { get; set; }
    public int Launches { get; set; }
    public int Captured { get; set; }
    public Dictionary<string, int> LaunchByApp { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<long> ScanMs { get; set; } = new();
}

public sealed class StatsData
{
    public List<DayStats> Days { get; set; } = new();
    public int TotalOpens => Days.Sum(d => d.Opens);
    public int TotalLaunches => Days.Sum(d => d.Launches);
    public int TotalCaptured => Days.Sum(d => d.Captured);
}

public static class StatsStore
{
    private const int KeepDays = 90;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };
    private static StatsData? _cache;

    private static string Dir => AppPaths.Root;
    private static string StatsPath => Path.Combine(Dir, "stats.json");

    private static StatsData Load()
    {
        if (_cache is not null) return _cache;
        try
        {
            if (File.Exists(StatsPath))
            {
                _cache = JsonSerializer.Deserialize<StatsData>(File.ReadAllText(StatsPath)) ?? new StatsData();
            }
            else
            {
                _cache = new StatsData();
            }
        }
        catch
        {
            _cache = new StatsData(); // 统计损坏不影响主流程
        }
        return _cache;
    }

    private static DayStats Today(StatsData data)
    {
        var date = DateTime.Now.ToString("yyyy-MM-dd");
        var day = data.Days.FirstOrDefault(d => d.Date == date);
        if (day is null)
        {
            day = new DayStats { Date = date };
            data.Days.Add(day);
            // 只保留最近 90 天
            var cutoff = DateTime.Now.AddDays(-KeepDays).ToString("yyyy-MM-dd");
            data.Days.RemoveAll(d => string.CompareOrdinal(d.Date, cutoff) < 0);
        }
        return day;
    }

    private static void Mutate(Action<DayStats> action)
    {
        try
        {
            lock (Gate)
            {
                var data = Load();
                action(Today(data));
                Directory.CreateDirectory(Dir);
                File.WriteAllText(StatsPath, JsonSerializer.Serialize(data, Opts));
            }
        }
        catch
        {
            // 统计写入失败静默（不影响使用）
        }
    }

    /// <summary>网格由隐藏态 → 显示态计一次唤起</summary>
    public static void RecordOpen() => Mutate(d => d.Opens++);

    /// <summary>应用启动成功（只记名称，不记路径）</summary>
    public static void RecordLaunch(string name) => Mutate(d =>
    {
        d.Launches++;
        if (string.IsNullOrWhiteSpace(name)) return;
        d.LaunchByApp.TryGetValue(name, out var n);
        d.LaunchByApp[name] = n + 1;
    });

    /// <summary>差量扫描自动收录条目数</summary>
    public static void RecordCaptured(int count)
    {
        if (count <= 0) return;
        Mutate(d => d.Captured += count);
    }

    /// <summary>扫描耗时（最近 20 次，用于 P95 展示）</summary>
    public static void RecordScan(long ms) => Mutate(d =>
    {
        d.ScanMs.Add(ms);
        if (d.ScanMs.Count > 20) d.ScanMs.RemoveRange(0, d.ScanMs.Count - 20);
    });

    public sealed record Summary(int Opens, int Launches, int Captured, long ScanP95, List<KeyValuePair<string, int>> TopApps);

    /// <summary>汇总（设置页展示）：四项指标 + 启动 Top10</summary>
    public static Summary GetSummary()
    {
        lock (Gate)
        {
            var data = Load();
            var allScans = data.Days.SelectMany(d => d.ScanMs).OrderBy(x => x).ToList();
            var p95 = allScans.Count == 0 ? 0 : allScans[(int)Math.Min(allScans.Count - 1, Math.Floor(allScans.Count * 0.95))];

            var top = data.Days
                .SelectMany(d => d.LaunchByApp)
                .GroupBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new KeyValuePair<string, int>(g.Key, g.Sum(x => x.Value)))
                .OrderByDescending(kv => kv.Value)
                .Take(10)
                .ToList();

            return new Summary(data.TotalOpens, data.TotalLaunches, data.TotalCaptured, p95, top);
        }
    }

    /// <summary>清空本地统计（隐私入口）</summary>
    public static bool Clear()
    {
        lock (Gate)
        {
            try
            {
                _cache = new StatsData();
                if (File.Exists(StatsPath)) File.Delete(StatsPath);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
