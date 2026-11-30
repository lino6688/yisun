using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.5.1 自检：--updatetest
/// 「检查更新」三条路径（已最新 / 有新版本 / 超时失败）无法靠线上仓库稳定复现，
/// 用一个本地回环 HTTP 桩返回可控的 tag_name，把分支全跑一遍；
/// 再用真实网络请求线上 GitHub，确认仓库地址、UA、TLS、JSON 解析都是通的。
/// 结果写 %TEMP%\yisun-updatetest.log。
/// </summary>
public partial class App
{
    private static async Task RunUpdateTestAsync()
    {
        var log = new List<string>();
        var pass = 0;
        var fail = 0;

        void Check(string name, bool ok, string detail)
        {
            if (ok) { pass++; log.Add($"PASS {name} — {detail}"); }
            else { fail++; log.Add($"FAIL {name} — {detail}"); }
        }

        TcpListener? stub = null;
        string? lastUa = null;

        try
        {
            // ---------- U0：地址拼装 ----------
            Check("U0 仓库地址已配置", AppLinks.RepoReady, $"RepoReady={AppLinks.RepoReady}");
            Check("U0 版本接口地址正确",
                AppLinks.LatestReleaseApi == "https://api.github.com/repos/waynewu56-spec/yisun/releases/latest",
                AppLinks.LatestReleaseApi);
            Check("U0 Issues 地址正确",
                AppLinks.IssuesUrl == "https://github.com/waynewu56-spec/yisun/issues",
                AppLinks.IssuesUrl);

            // ---------- 本地桩 ----------
            stub = new TcpListener(IPAddress.Loopback, 0);
            stub.Start();
            var port = ((IPEndPoint)stub.LocalEndpoint).Port;
            var baseUrl = $"http://127.0.0.1:{port}/";
            var stubListener = stub;   // 闭包捕获局部变量，避免 finally 里置空影响
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient client;
                    try { client = await stubListener.AcceptTcpClientAsync().ConfigureAwait(false); }
                    catch { return; }   // 监听已停，正常退出
                    _ = Task.Run(() => ServeStub(client, ua => lastUa = ua));
                }
            });

            var v250 = new Version(2, 5, 0);
            var shortTimeout = TimeSpan.FromSeconds(5);

            // ---------- U1：有新版本 ----------
            var r1 = await UpdateChecker.CheckCoreAsync(baseUrl + "newer", v250, shortTimeout);
            Check("U1 有新版本 → Newer", r1.Status == UpdateStatus.Newer && r1.Latest == new Version(9, 9, 9),
                $"{r1.Status} tag={r1.Tag} latest={r1.Latest} err={r1.Error}");

            // ---------- U2：已是最新 ----------
            var r2 = await UpdateChecker.CheckCoreAsync(baseUrl + "same", v250, shortTimeout);
            Check("U2 同版本 → UpToDate", r2.Status == UpdateStatus.UpToDate,
                $"{r2.Status} tag={r2.Tag} err={r2.Error}");

            // ---------- U3：线上版本更旧 → 不提示、不降级 ----------
            var r3 = await UpdateChecker.CheckCoreAsync(baseUrl + "lower", v250, shortTimeout);
            Check("U3 线上更旧 → UpToDate（不提示降级）", r3.Status == UpdateStatus.UpToDate,
                $"{r3.Status} tag={r3.Tag} err={r3.Error}");

            // ---------- U4：只在末段不同也能比出来 ----------
            var r4 = await UpdateChecker.CheckCoreAsync(baseUrl + "newer", new Version(2, 5, 9), shortTimeout);
            Check("U4 2.5.9 vs 9.9.9 → Newer", r4.Status == UpdateStatus.Newer,
                $"{r4.Status} latest={r4.Latest}");

            // ---------- U5：404（仓库还没有 release / 未公开） ----------
            var r5 = await UpdateChecker.CheckCoreAsync(baseUrl + "gone", v250, shortTimeout);
            Check("U5 404 → Failed 且不抛异常",
                r5.Status == UpdateStatus.Failed && (r5.Error ?? "").Contains("404"),
                $"{r5.Status} err={r5.Error}");

            // ---------- U6：响应里没有 tag_name ----------
            var r6 = await UpdateChecker.CheckCoreAsync(baseUrl + "notag", v250, shortTimeout);
            Check("U6 缺 tag_name → Failed", r6.Status == UpdateStatus.Failed && (r6.Error ?? "").Contains("tag_name"),
                $"{r6.Status} err={r6.Error}");

            // ---------- U7：返回的不是 JSON（比如被劫持成登录页） ----------
            var r7 = await UpdateChecker.CheckCoreAsync(baseUrl + "badjson", v250, shortTimeout);
            Check("U7 非法 JSON → Failed 不崩", r7.Status == UpdateStatus.Failed,
                $"{r7.Status} err={r7.Error}");

            // ---------- U8：超时（用线上真实的 10 秒） ----------
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var r8 = await UpdateChecker.CheckCoreAsync(baseUrl + "slow", v250, UpdateChecker.Timeout);
            sw.Stop();
            var elapsed = sw.Elapsed.TotalSeconds;
            Check("U8 服务端不响应 → 10 秒超时返回「超时」",
                r8.Status == UpdateStatus.Failed && r8.Error == "超时" && elapsed >= 9.0 && elapsed <= 13.5,
                $"{r8.Status} err={r8.Error} 用时 {elapsed:F1}s（阈值 9.0~13.5s，常量 Timeout={UpdateChecker.Timeout.TotalSeconds}s）");

            // ---------- U9：GitHub 强制要求 UA ----------
            Check("U9 请求带 User-Agent", !string.IsNullOrWhiteSpace(lastUa),
                $"服务端收到 UA=\"{lastUa}\"");

            // ---------- U10：tag 解析表 ----------
            var cases = new (string Tag, string? Expect)[]
            {
                ("v2.5.1", "2.5.1"),
                ("2.5.1", "2.5.1"),
                ("v2.5.1-beta.2", "2.5.1"),
                ("V2.6", "2.6.0"),
                ("v3", "3.0.0"),
                ("v2.5.0.7", "2.5.0"),
                ("", null),
                ("abc", null),
                ("v", null),
            };
            var bad = new List<string>();
            foreach (var (tag, expect) in cases)
            {
                var got = UpdateChecker.ParseTag(tag)?.ToString();
                if (got != expect) bad.Add($"\"{tag}\"→{got ?? "null"}（期望 {(expect ?? "null")}）");
            }
            Check("U10 tag 解析（含 -beta / 四位版本 / 空串 / 非版本号）", bad.Count == 0,
                bad.Count == 0 ? $"{cases.Length} 个用例全对" : string.Join("；", bad));

            // ---------- U11：真实网络走一遍线上仓库 ----------
            var real = await UpdateChecker.CheckAsync();
            Check("U11 线上 GitHub 真实请求可解析",
                real.Status is UpdateStatus.UpToDate or UpdateStatus.Newer,
                $"状态 {real.Status} tag={real.Tag} 当前版本 {UpdateChecker.CurrentVersionText} err={real.Error}");

            if (real.Tag is not null)
            {
                var current = UpdateChecker.CurrentVersion();
                var expected = current is not null && UpdateChecker.Compare(UpdateChecker.ParseTag(real.Tag)!, current) > 0
                    ? UpdateStatus.Newer : UpdateStatus.UpToDate;
                Check("U11 线上结果与本地版本比较一致", real.Status == expected,
                    $"线上 tag={real.Tag} 本地 {current} → 期望 {expected}，实际 {real.Status}");
            }
        }
        catch (Exception ex)
        {
            fail++;
            log.Add($"FAIL 异常 — {ex.GetType().Name} {ex.Message}");
        }
        finally
        {
            try { stub?.Stop(); } catch { /* ignore */ }
        }

        var sb = new StringBuilder();
        sb.AppendLine($"===== yisun updatetest {DateTime.Now:yyyy-MM-dd HH:mm:ss} =====");
        foreach (var line in log) sb.AppendLine(line);
        sb.AppendLine($"汇总：PASS {pass} / FAIL {fail}");
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "yisun-updatetest.log"), sb.ToString(), Encoding.UTF8);
        }
        catch { /* ignore */ }
    }

    /// <summary>极简 HTTP/1.1 桩：按路径返回不同的 tag_name，/slow 故意不回包以触发客户端超时。</summary>
    private static void ServeStub(TcpClient client, Action<string?> recordUa)
    {
        try
        {
            using (client)
            using (var stream = client.GetStream())
            {
                stream.ReadTimeout = 5000;
                var buf = new byte[4096];
                var read = 0;
                while (read < buf.Length)
                {
                    var n = stream.Read(buf, read, buf.Length - read);
                    if (n <= 0) break;
                    read += n;
                    var text = Encoding.ASCII.GetString(buf, 0, read);
                    if (text.Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }

                var head = Encoding.ASCII.GetString(buf, 0, read);
                var path = "/";
                var firstLine = head.Split("\r\n")[0].Split(' ');
                if (firstLine.Length >= 2) path = firstLine[1];

                foreach (var line in head.Split("\r\n"))
                {
                    if (line.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase))
                        recordUa(line["User-Agent:".Length..].Trim());
                }

                string body;
                var code = "200 OK";

                switch (path.TrimEnd('/').Split('/')[^1])
                {
                    case "newer": body = "{\"tag_name\":\"v9.9.9\",\"name\":\"stub newer\"}"; break;
                    case "same": body = "{\"tag_name\":\"v2.5.0\"}"; break;
                    case "lower": body = "{\"tag_name\":\"v2.4.0\"}"; break;
                    case "notag": body = "{\"name\":\"no tag here\"}"; break;
                    case "badjson": body = "<html><body>login page</body></html>"; break;
                    case "slow":
                        Thread.Sleep(30000);   // 不回应 → 客户端取消 → 「超时」分支
                        body = "{\"tag_name\":\"v9.9.9\"}";
                        break;
                    case "gone":
                        code = "404 Not Found";
                        body = "{\"message\":\"Not Found\"}";
                        break;
                    default:
                        code = "404 Not Found";
                        body = "{}";
                        break;
                }

                var bytes = Encoding.UTF8.GetBytes(body);
                var resp = $"HTTP/1.1 {code}\r\nContent-Type: application/json; charset=utf-8\r\n"
                         + $"Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
                var headBytes = Encoding.ASCII.GetBytes(resp);
                stream.Write(headBytes, 0, headBytes.Length);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
        }
        catch
        {
            // 客户端先断开（超时用例的预期路径）——忽略
        }
    }
}
