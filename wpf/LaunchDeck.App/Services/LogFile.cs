using System.IO;
using System.Text;

namespace LaunchDeck.Services;

/// <summary>
/// 诊断日志缓冲。原来每条日志都 File.AppendAllText（打开/写/关闭一次文件），
/// 在搜索逐键过滤这类关键路径上光落盘就要 0.3~1ms，还会被安全软件扫一遍。
/// 这里改为内存累积 + 定时批量落盘（最后一次写入后 ≤500ms 必落盘），单条日志成本降到可忽略。
/// 进程退出前调用 <see cref="Flush"/> 保证不丢末尾日志。
/// </summary>
public static class LogFile
{
    private static readonly object Gate = new();
    private static readonly StringBuilder Buffer = new(16 * 1024);
    private static System.Threading.Timer? _flushTimer;
    private static string? _path;

    private const int FlushDelayMs = 500;
    private const int FlushBytes = 16 * 1024;

    private static string PathName => _path ??= Path.Combine(AppPaths.Root, "launch.log");

    public static void Write(string msg)
    {
        try
        {
            var flushNow = false;
            lock (Gate)
            {
                Buffer.Append(DateTime.Now.ToString("HH:mm:ss.fff"))
                      .Append(' ')
                      .Append(msg)
                      .Append(Environment.NewLine);

                if (Buffer.Length >= FlushBytes) flushNow = true;
                else ScheduleFlush();
            }
            if (flushNow) Flush();
        }
        catch
        {
            // 日志失败不影响运行
        }
    }

    /// <summary>强制落盘（退出/崩溃前调用）</summary>
    public static void Flush()
    {
        try
        {
            lock (Gate)
            {
                FlushLocked();
            }
        }
        catch
        {
            // ignore
        }
    }

    /// <summary>把“最后一次写入后 500ms 落盘”重新计时（连续写入期间只在结尾落一次盘）</summary>
    private static void ScheduleFlush()
    {
        if (_flushTimer is null)
        {
            _flushTimer = new System.Threading.Timer(_ => Flush(), null, FlushDelayMs, Timeout.Infinite);
            return;
        }
        _flushTimer.Change(FlushDelayMs, Timeout.Infinite);
    }

    private static void FlushLocked()
    {
        if (Buffer.Length == 0) return;
        try
        {
            var path = PathName;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, Buffer.ToString());
        }
        catch
        {
            // 落盘失败不阻断业务
        }
        Buffer.Clear();
    }
}
