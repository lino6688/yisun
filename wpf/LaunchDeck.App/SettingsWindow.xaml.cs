using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using LaunchDeck.Models;
using LaunchDeck.Services;
using ComboBox = System.Windows.Controls.ComboBox;
using MessageBox = System.Windows.MessageBox;

namespace LaunchDeck;

/// <summary>FR-60 设置界面：通用 / 外观 / 行为 / 隐藏列表 / 帮助与诊断 / 赞助 / 关于，即改即存（config.json）</summary>
public partial class SettingsWindow : Window
{
    private readonly MainWindow _main;
    private bool _loading = true;      // 初始化赋值阶段不触发保存
    private bool _switchingBackground; // 换档会重建主窗口并关闭本窗，避免重入
    private bool _applyingLimits;      // v2.6.0：改滑杆上限会引起值钳制，不能当成用户拖动
    /// <summary>v2.6.0：加载时把越界的老配置收口到当前屏幕上限，只提示一次</summary>
    private string? _clampNote;
    private System.Windows.Threading.DispatcherTimer? _toastTimer;
    /// <summary>检查更新发现的新版本（非空时「检查更新」按钮变成「前往下载」）</summary>
    private string? _pendingTag;
    private bool _checkingUpdate;

    public SettingsWindow(MainWindow main)
    {
        InitializeComponent();
        _main = main;
        // BUG-071：设置窗靠屏幕右侧，网格保持可见 —— 改滑杆/背景档能立即看到效果
        var wa = SystemParameters.WorkArea;
        Left = Math.Max(wa.Left + 24, wa.Right - Width - 48);
        Top = wa.Top + Math.Max(24, (wa.Height - Height) / 3);
        Loaded += (_, _) => LoadFromConfig();
        Loaded += (_, _) => _ = ReloadHiddenListAsync();
        Loaded += (_, _) => ShowClampNoteOnce();
        // v2.6.0：主网格重排后实况条立刻刷新（列/行/图标是真实生效值）
        _main.LayoutChanged += OnMainLayoutChanged;
        Closed += (_, _) => _main.LayoutChanged -= OnMainLayoutChanged;
        SourceInitialized += (_, _) => ApplyDarkTitleBar();
        // 个别系统首次 NC 绘制会把深色标志冲掉，窗口真出来后再补一次
        ContentRendered += (_, _) => ApplyDarkTitleBar();
        // 诊断：--combotest 展开热键下拉，用于截图核验 Popup 皮肤（不影响正式运行）
        Loaded += (_, _) =>
        {
            if (App.ComboTest && NavList.SelectedIndex == 0) HotkeyBox.IsDropDownOpen = true;
        };
    }

    private void OnMainLayoutChanged()
    {
        UpdateLiveLayout();
        // 屏幕/DPI 变化会让上限跟着变（V3），但用户正在拖滑杆时不要动它
        if (!ColsSlider.IsMouseCaptureWithin) ApplySliderLimits();
    }

    /// <summary>老配置越界（如 16 列）收口后的提示：只弹一次，值已落盘</summary>
    private void ShowClampNoteOnce()
    {
        if (_clampNote is null) return;
        ShowToast(_clampNote, 3600);
        _clampNote = null;
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint flags);

    /// <summary>v2.5.0：设置窗跟随深色主题 —— 否则内容是深色、标题栏是白色，割裂感明显。
    /// 20 = DWMWA_USE_IMMERSIVE_DARK_MODE（Win10 20H1+），19 = 早期预览版编号，失败不抛。
    /// 有的机器上首次 NC 绘制会把属性冲掉，所以先设一次、再 SetWindowPos(FRAMECHANGED) 逼 DWM 重画。</summary>
    private void ApplyDarkTitleBar()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            var on = 1;
            var hr = DwmSetWindowAttribute(h, 20, ref on, sizeof(int));
            if (hr != 0) hr = DwmSetWindowAttribute(h, 19, ref on, sizeof(int));
            const uint swpFrameChanged = 0x0020, swpNoMove = 0x0002, swpNoSize = 0x0001,
                swpNoZOrder = 0x0004, swpNoActivate = 0x0010;
            SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0,
                swpFrameChanged | swpNoMove | swpNoSize | swpNoZOrder | swpNoActivate);
            App.Log($"[设置] 深色标题栏 hwnd=0x{h:X} hr={hr}");
        }
        catch
        {
            // 老系统不支持就保持系统默认标题栏，不影响使用
        }
    }

    /// <summary>Esc 关闭设置窗（网格不跟着关）</summary>
    private void OnWindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private static string DataDir => AppPaths.Root;

    private static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    /// <summary>诊断用：直接切到指定页签（0 通用 / 1 外观 / 2 行为 / 3 隐藏 / 4 帮助 / 5 赞助 / 6 关于）</summary>
    public void SelectPane(int index)
    {
        if (index >= 0 && index < NavList.Items.Count) NavList.SelectedIndex = index;
    }

    private void LoadFromConfig()
    {
        var cfg = App.Config;

        SelectByTag(HotkeyBox, cfg.Hotkey);
        LoadGridSliders(cfg);
        UpdateLiveLayout();
        SelectByTag(HotCornerPosBox, cfg.HotCornerPosition);
        SelectByTag(FolderGridBox, cfg.FolderGridSide == 2 ? "2" : "3");
        SelectByTag(AlphaBox, App.SnapOverlayAlpha(cfg.OverlayAlpha).ToString());
        AutoRefreshCheck.IsChecked = cfg.AutoRefresh;

        SourceStartMenuCheck.IsChecked = cfg.SourceStartMenu;
        SourceCommonCheck.IsChecked = cfg.SourceCommonStartMenu;
        SourceDesktopCheck.IsChecked = cfg.SourceDesktop;
        SourceUwpCheck.IsChecked = cfg.SourceUwp;
        UpdateSourceHint();

        // v2.6.0：背景只剩两档；Win10 没有系统亚克力，但不再禁止选择 ——
        // 运行时会自动降级为半透明壁纸（App.ResolveBackgroundMode），比"置灰一个档位"更好懂。
        var mode = string.Equals(cfg.BackgroundMode, "solid", StringComparison.OrdinalIgnoreCase)
            ? "solid" : "acrylic";
        SelectByTag(BackgroundBox, mode);
        UpdateBackgroundNote();

        AutoStartCheck.IsChecked = cfg.AutoStart;
        HotCornerCheck.IsChecked = cfg.HotCornerEnabled;
        HotCornerPosBox.IsEnabled = cfg.HotCornerEnabled;
        MiddleClickCheck.IsChecked = cfg.MiddleDoubleClickEnabled;
        HotCornerToggleCheck.IsChecked = cfg.HotCornerToggle;

        HotkeyEffective.Text = _main.CurrentHotkey;
        AboutVersion.Text = $"一瞬 Yisun v{GetVersion()}　·　.NET {Environment.Version}　·　"
            + (IsWindows11 ? "Windows 11" : "Windows 10");
        AboutSlogan.Text = "一瞬之间，应用已开";
        ApplyLinkAvailability();
        UpdateStatusText.Text = $"当前版本 v{GetVersion()}。手动检查，不后台轮询，不自动下载安装。";
        if (!string.IsNullOrWhiteSpace(App.MigrateNote))
        {
            // v2.4.0：老版本数据迁移失败时才提示（成功不打扰），给出可操作信息
            AboutMigrate.Text = "数据迁移提示：" + App.MigrateNote
                + "\n如布局丢失，可把 %APPDATA%\\LaunchDeck 里的文件手动复制到 "
                + AppPaths.Root + " 后重启。";
            AboutMigrate.Visibility = Visibility.Visible;
        }
        AboutConfig.Text = $"配置文件：{Path.Combine(DataDir, "config.json")}";
        AboutLog.Text = $"诊断日志：{Path.Combine(DataDir, "launch.log")}";
        DiagHint.Text = "导出包内含脱敏日志与配置（应用路径以哈希代替），可直接发给开发排查；不含任何个人文件。";

        _loading = false;
    }

    /// <summary>v2.6.0（方案 §3.1）：背景只剩「毛玻璃 / 纯色」两档，
    /// 模糊材质来源整项删除；v2.6.1 起固定为「桌面快照」（抓屏自模糊）。</summary>
    private void UpdateBackgroundNote()
    {
        var mode = (BackgroundBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "acrylic";
        BackgroundNote.Text = mode switch
        {
            "solid" => "纯色背景 #141A20，不显示桌面；标题与图标保持浅色。",
            _ => IsWindows11
                ? "唤起时抓一张当前桌面、模糊后压一层深色，图标与文字始终清楚；模糊强度在下面单独调。切换后会重建一次窗口。"
                : "当前系统（Windows 10）没有系统亚克力，会用模糊桌面代替，观感基本一致。切换后会重建一次窗口。"
        };
    }

    private static string GetVersion()
    {
        try
        {
            return System.Reflection.Assembly.GetEntryAssembly()?
                .GetName().Version?.ToString(3) ?? "?";
        }
        catch
        {
            return "?";
        }
    }

    // ---------------- 关于 / 帮助：仓库、Issues、邮箱、检查更新（v2.5.0） ----------------

    /// <summary>仓库未开放时按钮置灰 + 说明，避免点了没反应（S5：不留空区块、不误导）</summary>
    private void ApplyLinkAvailability()
    {
        var ready = AppLinks.RepoReady;
        RepoBtn.IsEnabled = ready;
        IssuesBtn.IsEnabled = ready;
        HelpIssuesBtn.IsEnabled = ready;
        if (!ready)
        {
            RepoBtn.ToolTip = AppLinks.RepoPendingNote;
            IssuesBtn.ToolTip = AppLinks.RepoPendingNote;
            HelpIssuesBtn.ToolTip = AppLinks.RepoPendingNote;
            RepoDesc.Text = "开源仓库正在准备中，开放后这里会换成可点击的地址。";
            IssuesDesc.Text = $"开源仓库上线后可在这里提交问题与建议；在此之前请发邮件到 {AppLinks.ContactEmail}。";
            HelpIssuesDesc.Text = $"开源仓库上线后可在这里提交问题；在此之前请用上面的邮箱 {AppLinks.ContactEmail}。";
        }
        else
        {
            RepoDesc.Text = AppLinks.RepoUrl;
            IssuesDesc.Text = "发现 bug 或有建议，欢迎提交 Issue；也可以直接发邮件。";
            HelpIssuesDesc.Text = "在 GitHub 上提交问题与建议，处理进度公开可见。";
            RepoBtn.ToolTip = IssuesBtn.ToolTip = HelpIssuesBtn.ToolTip = null;
        }
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast("打开链接失败：" + ex.Message);
        }
    }

    private void OpenRepo_Click(object sender, RoutedEventArgs e)
    {
        if (!AppLinks.RepoReady) { ShowToast("开源仓库尚未开放。"); return; }
        OpenUrl(AppLinks.RepoUrl);
    }

    private void OpenIssues_Click(object sender, RoutedEventArgs e)
    {
        if (!AppLinks.RepoReady) { ShowToast("开源仓库尚未开放，请先发邮件反馈。"); return; }
        OpenUrl(AppLinks.IssuesUrl);
    }

    private void MailBtn_Click(object sender, RoutedEventArgs e) =>
        OpenUrl($"mailto:{AppLinks.ContactEmail}?subject=一瞬 Yisun 反馈");

    private void CopyMailBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(AppLinks.ContactEmail);
            ShowToast($"已复制邮箱：{AppLinks.ContactEmail}");
        }
        catch
        {
            ShowToast("复制失败，请手动记录：" + AppLinks.ContactEmail);
        }
    }

    /// <summary>关于页底部「♥ 赞助支持」：跳到赞助页，不做任何弹窗</summary>
    private void SponsorLink_Click(object sender, RoutedEventArgs e) => SelectPane(5);

    /// <summary>
    /// 检查更新：仅手动触发（方案 §4.3）。网络失败只改这一行提示，不弹窗、不重试。
    /// 发现新版本后按钮变「前往下载」，点击在浏览器打开 Releases 页（软件内不下载安装）。
    /// </summary>
    private async void CheckUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate) return;

        if (_pendingTag is not null)
        {
            OpenUrl(AppLinks.ReleasesUrl);
            return;
        }

        if (!AppLinks.RepoReady)
        {
            UpdateStatusText.Text = "开源仓库尚未开放，暂时无法检查更新；开放后会在此处直接比对版本。";
            ShowToast("开源仓库尚未开放。");
            return;
        }

        _checkingUpdate = true;
        CheckUpdateBtn.IsEnabled = false;
        CheckUpdateBtn.Content = "检查中…";
        UpdateStatusText.Text = "正在向 GitHub 查询最新版本（10 秒超时）…";
        try
        {
            var r = await UpdateChecker.CheckAsync(App.UpdateApiOverride);
            switch (r.Status)
            {
                case UpdateStatus.Newer:
                    _pendingTag = r.Tag;
                    UpdateStatusText.Text = $"发现新版本 {r.Tag}（当前 v{GetVersion()}）。点「前往下载」在浏览器打开下载页。";
                    CheckUpdateBtn.Content = "前往下载";
                    ShowToast($"发现新版本 {r.Tag}");
                    break;
                case UpdateStatus.UpToDate:
                    UpdateStatusText.Text = $"已是最新版本（v{GetVersion()}）。";
                    ShowToast("已是最新版本。");
                    break;
                case UpdateStatus.NotConfigured:
                    UpdateStatusText.Text = "开源仓库尚未开放，暂时无法检查更新。";
                    break;
                default:
                    UpdateStatusText.Text = "检查失败，请稍后再试（可能无法访问 GitHub）。";
                    ShowToast("检查失败，请稍后再试。");
                    break;
            }
            App.Log($"[设置] 检查更新：{r.Status} tag={r.Tag ?? "-"} err={r.Error ?? "-"}");
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateBtn.IsEnabled = true;
            if (_pendingTag is null) CheckUpdateBtn.Content = "检查更新";
        }
    }

    /// <summary>快捷键说明 + 使用统计（前台不展示，统一放这里）</summary>
    private void ReloadHelpPane()
    {
        HelpKeys.Text = "Shift+Tab　　唤起 / 隐藏网格（可在「通用」页修改）\n"
            + "热角 / 中键双击　唤起网格（「通用」页可开关与换角落）\n"
            + "直接键入　　即时搜索（支持中文、拼音首字母、进程名）\n"
            + "Enter　　　启动唯一搜索结果；多结果时先选中再回车\n"
            + "← → ↑ ↓　移动焦点环　·　Tab / Shift+Tab　顺序切换\n"
            + "PgUp / PgDn　翻页\n"
            + "Esc　　　　退出搜索 / 文件夹 / 整理模式 / 隐藏网格\n"
            + "长按图标　　进入整理模式；右键图标 = 打开 / 打开文件位置 / 移除\n"
            + "Del　　　　整理模式下隐藏焦点条目\n"
            + "拖拽　　　　拖到另一图标上合并为文件夹；拖到屏幕边缘跨页";

        try
        {
            var s = StatsStore.GetSummary();
            var hidden = LayoutStore.LoadHidden().Count;
            var folders = LayoutStore.LoadFolders().Count;
            var sb = new StringBuilder();
            sb.AppendLine($"条目总数：{_main.EntryCount}　·　文件夹：{folders} 个　·　隐藏：{hidden} 个");
            sb.AppendLine($"唤起次数：{s.Opens}　·　启动次数：{s.Launches}　·　自动收录：{s.Captured}");
            sb.AppendLine($"扫描耗时 P95：{(s.ScanP95 > 0 ? s.ScanP95 + " ms" : "（暂无样本）")}");
            sb.AppendLine();
            sb.AppendLine("启动 Top10：");
            if (s.TopApps.Count == 0)
            {
                sb.AppendLine("（暂无记录，使用一段时间后自动统计）");
            }
            else
            {
                var rank = 1;
                foreach (var kv in s.TopApps)
                {
                    sb.AppendLine($"{rank++}. {kv.Key}　{kv.Value} 次");
                }
            }
            if (_main.FailedSources.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("本次扫描不可用的来源：");
                foreach (var f in _main.FailedSources.Take(4)) sb.AppendLine("· " + f);
            }
            StatsText.Text = sb.ToString();
        }
        catch (Exception ex)
        {
            StatsText.Text = "统计读取失败：" + ex.Message;
        }
    }

    private static void SelectByTag(ComboBox box, string tag)
    {
        foreach (var item in box.Items.Cast<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        box.SelectedIndex = 0;
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // XAML 初始化阶段（首个 ListBoxItem IsSelected）触发时 Pane 字段尚未赋值
        if (PaneHotkey is null || PaneAppearance is null) return;
        var idx = NavList.SelectedIndex;
        PaneHotkey.Visibility = idx == 0 ? Visibility.Visible : Visibility.Collapsed;
        PaneAppearance.Visibility = idx == 1 ? Visibility.Visible : Visibility.Collapsed;
        PaneBehavior.Visibility = idx == 2 ? Visibility.Visible : Visibility.Collapsed;
        PaneHidden.Visibility = idx == 3 ? Visibility.Visible : Visibility.Collapsed;
        PaneHelp.Visibility = idx == 4 ? Visibility.Visible : Visibility.Collapsed;
        PaneSponsor.Visibility = idx == 5 ? Visibility.Visible : Visibility.Collapsed;
        PaneAbout.Visibility = idx == 6 ? Visibility.Visible : Visibility.Collapsed;
        if (idx == 3) _ = ReloadHiddenListAsync();
        if (idx == 4) ReloadHelpPane();
    }

    private void OnSettingChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        var cfg = App.Config;

        if (ReferenceEquals(sender, HotkeyBox))
        {
            cfg.Hotkey = (HotkeyBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";
        }
        else if (ReferenceEquals(sender, HotCornerPosBox))
        {
            cfg.HotCornerPosition = (HotCornerPosBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "TopLeft";
        }
        else if (ReferenceEquals(sender, BackgroundBox))
        {
            // BUG-005：换档需要重建窗口（AllowsTransparency 不能热改），由 App 统一处理并回开设置页
            if (_switchingBackground) return;
            var mode = (BackgroundBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "acrylic";
            UpdateBackgroundNote();
            _switchingBackground = true;
            (System.Windows.Application.Current as App)?.ApplyBackgroundMode(mode);
            // 渲染档没变（Win10 上两档同一种实现）时 App 不会重建窗口，本窗还开着 → 解除重入锁
            if (IsLoaded) _switchingBackground = false;
            return;
        }
        else if (ReferenceEquals(sender, FolderGridBox))
        {
            // v1.9.5：文件夹九宫格 / 四宫格，立即作用到已展开的文件夹
            var tag = (FolderGridBox.SelectedItem as ComboBoxItem)?.Tag as string;
            cfg.FolderGridSide = string.Equals(tag, "2", StringComparison.Ordinal) ? 2 : 3;
        }

        SaveAndApply();
        HotkeyEffective.Text = _main.CurrentHotkey;
    }

    /// <summary>v2.7.0（M-01）：模糊强度两档「默认 20% / 增强 45%」（「关闭」档已删）</summary>
    private void OnAlphaLevelChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (int.TryParse((AlphaBox.SelectedItem as ComboBoxItem)?.Tag as string, out var pct))
        {
            App.Config.OverlayAlpha = Math.Clamp(pct, ConfigMigration.AlphaMin, 100);
        }
        SaveAndApply();
    }

    // ---------------- v2.6.0（方案 §4）：应用来源开关 ----------------

    private void AutoRefreshCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Config.AutoRefresh = AutoRefreshCheck.IsChecked == true;
        SaveAndApply();
        ShowToast(App.Config.AutoRefresh
            ? "已开启：新装的程序会自动出现在最后一页。"
            : "已关闭：新装的程序不会自动出现，重新打开「自动发现」即可补上。");
    }

    private void SourceCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var cfg = App.Config;
        cfg.SourceStartMenu = SourceStartMenuCheck.IsChecked == true;
        cfg.SourceCommonStartMenu = SourceCommonCheck.IsChecked == true;
        cfg.SourceDesktop = SourceDesktopCheck.IsChecked == true;
        cfg.SourceUwp = SourceUwpCheck.IsChecked == true;
        UpdateSourceHint();
        SaveAndApply();

        // 用户显式改来源 → 立刻一次差量重扫（不受「自动发现」开关约束）：
        // 关掉的来源条目会消失，重新打开的会回到网格末尾。
        _ = _main.DiffScanAsync("应用来源变更");
        ShowToast("已按新的来源重新扫描。");
    }

    private void SourceReset_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var cfg = App.Config;
        cfg.SourceStartMenu = cfg.SourceCommonStartMenu = cfg.SourceDesktop = cfg.SourceUwp = true;
        SourceStartMenuCheck.IsChecked = true;
        SourceCommonCheck.IsChecked = true;
        SourceDesktopCheck.IsChecked = true;
        SourceUwpCheck.IsChecked = true;
        UpdateSourceHint();
        SaveAndApply();
        _ = _main.DiffScanAsync("应用来源恢复默认");
        ShowToast("已恢复默认：四类来源全部参与扫描。");
    }

    private void UpdateSourceHint()
    {
        var off = ScanSources.FromConfig(App.Config).DescribeOff();
        var anyOff = off.Length > 0;
        SourceHint.Text = anyOff
            ? $"已关闭：{off}。从这里进来的图标不会出现在网格里；新装软件来自「已安装应用」，别轻易关。"
            : "关掉某类来源后，从这里进来的图标会消失；新装软件来自「已安装应用」，别轻易关。";
        SourceResetBtn.Visibility = anyOff ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------- 网格布局滑杆（列/行/图标，拖动即生效） ----------------

    private System.Windows.Threading.DispatcherTimer? _gridTimer;

    /// <summary>
    /// v2.6.0（方案 §1.3 + §2 F-2）：
    /// 滑杆值 = 用户设定值；上限 = 当前屏幕"画得出"的上限；实况条 = 主网格真实生效值。
    /// 老配置里越界的值（如 16 列 / 96px）在这里收口到合法值并落盘，只提示一次。
    /// </summary>
    private void LoadGridSliders(AppConfig cfg)
    {
        var (w, h) = _main.ScreenDip;
        var maxCols = LayoutLimits.MaxCols(w);
        var maxRows = LayoutLimits.MaxRows(w, h);

        var manual = cfg.Columns > 0 || cfg.Rows > 0 || cfg.IconPx > 0;
        AutoGridCheck.IsChecked = !manual;

        // 0 = 该维度跟随屏幕 → 滑杆显示当前实际值（首次打开也看不出跳变）
        var wantsCols = cfg.Columns > 0 ? cfg.Columns : _main.LayoutColumns;
        var wantsRows = cfg.Rows > 0 ? cfg.Rows : _main.LayoutRows;
        var wantsIcon = cfg.IconPx > 0 ? cfg.IconPx : _main.LayoutIconPx;

        var cols = Math.Clamp(wantsCols, LayoutLimits.MinCols, maxCols);
        var rows = Math.Clamp(wantsRows, LayoutLimits.MinRows, maxRows);
        var maxIcon = LayoutLimits.MaxIcon(w, cols, h, rows);
        var icon = Math.Clamp(wantsIcon / 8 * 8, LayoutLimits.MinIcon, Math.Max(maxIcon, LayoutLimits.MinIcon));

        ColsSlider.Minimum = LayoutLimits.MinCols;
        ColsSlider.Maximum = maxCols;
        RowsSlider.Minimum = LayoutLimits.MinRows;
        RowsSlider.Maximum = maxRows;
        IconPxSlider.Minimum = LayoutLimits.MinIcon;
        IconPxSlider.Maximum = Math.Max(maxIcon, LayoutLimits.MinIcon);

        ColsSlider.Value = cols;
        RowsSlider.Value = rows;
        IconPxSlider.Value = icon;

        UpdateGridLabels();
        GridManualPanel.IsEnabled = manual;
        ApplySliderLimits();

        // F-3：老配置越界 → 收口 + 落盘 + 提示一次（落盘后下次打开不再提示）
        if (manual)
        {
            var notes = new List<string>(3);
            if (cfg.Columns > 0 && cfg.Columns != cols) notes.Add($"{cfg.Columns} 列调整为 {cols} 列");
            if (cfg.Rows > 0 && cfg.Rows != rows) notes.Add($"{cfg.Rows} 行调整为 {rows} 行");
            if (cfg.IconPx > 0 && cfg.IconPx != icon) notes.Add($"图标 {cfg.IconPx}px 调整为 {icon}px");
            if (notes.Count > 0)
            {
                cfg.Columns = cols;
                cfg.Rows = rows;
                cfg.IconPx = icon;
                ConfigStore.Save(cfg);
                _clampNote = "旧布局在当前屏幕放不下，已调整：" + string.Join("，", notes) + "。";
                App.Log($"[设置] 布局越界收口：{string.Join("，", notes)}（屏幕 {w:F0}×{h:F0}）");
            }
        }
    }

    /// <summary>上限随屏幕 / 列数 / 行数重算；Max 变小会把 Value 自动夹住（改上限期间不算用户操作）</summary>
    private void ApplySliderLimits()
    {
        var (w, h) = _main.ScreenDip;
        var maxCols = LayoutLimits.MaxCols(w);
        var maxRows = LayoutLimits.MaxRows(w, h);
        var cols = (int)Math.Round(ColsSlider.Value);
        var rows = (int)Math.Round(RowsSlider.Value);
        // v2.6.2：图标上限也看行高 —— 行距铺满 band 后，大图标 + 多行会把标签压到下一行图标上
        var maxIcon = Math.Max(LayoutLimits.MaxIcon(w, Math.Clamp(cols, LayoutLimits.MinCols, maxCols), h, rows),
            LayoutLimits.MinIcon);

        _applyingLimits = true;
        try
        {
            ColsSlider.Maximum = maxCols;
            RowsSlider.Maximum = maxRows;
            IconPxSlider.Maximum = maxIcon;
        }
        finally
        {
            _applyingLimits = false;
        }

        GridLimitNote.Text = $"拖滑杆 160ms 后生效（拖动过程只更新数字）。当前屏幕最多 {maxCols} 列 × {maxRows} 行、"
            + $"图标 {maxIcon}px（行数越多，图标上限越低）—— 滑块能停的位置，主网格都画得出来。"
            + "图标超过列宽 56% 会自动降一档：图标两侧要留出空白，拖拽时「落到图标上」和「落到它旁边」才分得清。";
    }

    private void UpdateGridLabels()
    {
        ColsValue.Text = ((int)Math.Round(ColsSlider.Value)).ToString();
        RowsValue.Text = ((int)Math.Round(RowsSlider.Value)).ToString();
        IconPxValue.Text = ((int)Math.Round(IconPxSlider.Value)) + "px";
    }

    /// <summary>v2.6.0（方案 §1.3）：实况条 —— 只读，显示主网格真正生效的列/行/图标，
    /// 设定值与生效值不一致时把原因写在后面（无障碍：不靠颜色、不靠弹窗）。</summary>
    private void UpdateLiveLayout()
    {
        if (LiveLayoutText is null) return;
        var cols = _main.LayoutColumns;
        var rows = _main.LayoutRows;
        var icon = _main.LayoutIconPx;
        if (cols <= 0 || rows <= 0)
        {
            LiveLayoutText.Text = "当前屏幕实际生效：正在按屏幕计算…";
            return;
        }

        var cfg = App.Config;
        var manual = cfg.Columns > 0 || cfg.Rows > 0 || cfg.IconPx > 0;
        var sb = new StringBuilder();
        sb.Append($"当前屏幕实际生效：{cols} 列 × {rows} 行，图标 {icon}px");
        sb.Append(manual ? "（手动）" : "（自动适配）");

        var diffs = new List<string>(3);
        if (cfg.Columns > 0 && cfg.Columns != cols) diffs.Add($"设定 {cfg.Columns} 列，屏幕放不下，已按 {cols} 列排");
        if (cfg.Rows > 0 && cfg.Rows != rows) diffs.Add($"设定 {cfg.Rows} 行，屏幕放不下，已按 {rows} 行排");
        if (cfg.IconPx > 0 && cfg.IconPx != icon) diffs.Add($"设定图标 {cfg.IconPx}px 太密，已降到 {icon}px");
        if (diffs.Count > 0) sb.Append("｜" + string.Join("；", diffs));

        LiveLayoutText.Text = sb.ToString();
    }

    private void OnGridSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || _applyingLimits) return;
        // 列数/行数变了 → 图标上限跟着变（列越密、行越多，能放下的图标越小）
        if (ReferenceEquals(sender, ColsSlider) || ReferenceEquals(sender, RowsSlider)) ApplySliderLimits();
        UpdateGridLabels();
        UpdateLiveLayout();
        // 滑杆拖动会连续触发：合并成一次重建（规范 v1.2 §07：160ms 防抖，拖动过程只更新数字）
        _gridTimer ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _gridTimer.Tick += (_, _) =>
        {
            _gridTimer!.Stop();
            ApplyGridFromSliders();
        };
        _gridTimer.Stop();
        _gridTimer.Start();
    }

    private void ApplyGridFromSliders()
    {
        if (_loading) return;
        var (w, h) = _main.ScreenDip;
        var cfg = App.Config;
        // 双保险：滑杆上限已经是"画得出"的范围，这里再夹一次（屏幕刚变、上限还没重算时）
        var cols = Math.Clamp((int)Math.Round(ColsSlider.Value), LayoutLimits.MinCols, LayoutLimits.MaxCols(w));
        var rows = Math.Clamp((int)Math.Round(RowsSlider.Value), LayoutLimits.MinRows, LayoutLimits.MaxRows(w, h));
        var icon = LayoutLimits.ClampIcon((int)Math.Round(IconPxSlider.Value / 8) * 8, w, cols, h, rows);
        cfg.Columns = cols;
        cfg.Rows = rows;
        cfg.IconPx = icon;
        ConfigStore.Save(cfg);
        _main.ApplySettings();
        UpdateLiveLayout();
    }

    private void AutoGridCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var auto = AutoGridCheck.IsChecked == true;
        GridManualPanel.IsEnabled = !auto;
        var cfg = App.Config;
        if (auto)
        {
            cfg.Columns = 0;
            cfg.Rows = 0;
            cfg.IconPx = 0;
        }
        else
        {
            // 关闭自动时以当前实际布局为起点，用户再拖滑杆微调（钳到当前屏幕的上限）
            var (w, h) = _main.ScreenDip;
            ColsSlider.Value = Math.Clamp(_main.LayoutColumns, LayoutLimits.MinCols, LayoutLimits.MaxCols(w));
            RowsSlider.Value = Math.Clamp(_main.LayoutRows, LayoutLimits.MinRows, LayoutLimits.MaxRows(w, h));
            ApplySliderLimits();
            IconPxSlider.Value = Math.Clamp(_main.LayoutIconPx, LayoutLimits.MinIcon,
                Math.Max((int)Math.Round(IconPxSlider.Maximum), LayoutLimits.MinIcon));
            cfg.Columns = (int)Math.Round(ColsSlider.Value);
            cfg.Rows = (int)Math.Round(RowsSlider.Value);
            cfg.IconPx = (int)Math.Round(IconPxSlider.Value / 8) * 8;
        }
        UpdateGridLabels();
        ConfigStore.Save(cfg);
        _main.ApplySettings();
        UpdateLiveLayout();
    }

    private void AutoStartCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = AutoStartCheck.IsChecked == true;
        App.Config.AutoStart = on;
        App.SetAutoStart(on); // HKCU Run
        SaveAndApply();
    }

    private void HotCornerCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = HotCornerCheck.IsChecked == true;
        App.Config.HotCornerEnabled = on;
        HotCornerPosBox.IsEnabled = on;
        SaveAndApply();
    }

    private void MiddleClickCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Config.MiddleDoubleClickEnabled = MiddleClickCheck.IsChecked == true;
        SaveAndApply();
    }

    /// <summary>热角切换：已显示时再次触发即隐藏（左上角默认位置 → 一处即可显示/隐藏）</summary>
    private void HotCornerToggleCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Config.HotCornerToggle = HotCornerToggleCheck.IsChecked == true;
        SaveAndApply();
    }

    private void SaveAndApply()
    {
        // BUG-037：写盘失败不再静默
        if (!ConfigStore.Save(App.Config))
        {
            (System.Windows.Application.Current as App)?.NotifySaveFailed();
            ShowToast("设置未能保存，请检查磁盘权限。");
        }
        _main.ApplySettings();
    }

    // ---------------- 隐藏列表管理（FR-60 / 9.2 Hidden → Active 仅手动恢复） ----------------

    /// <summary>隐藏列表行（v2.6.0）：图标 + 名称 + 来源标签，完整路径改悬浮提示</summary>
    public sealed class HiddenRow
    {
        public string Target { get; init; } = "";
        public string Name { get; init; } = "";
        /// <summary>来源标签（开始菜单 / 公共开始菜单 / 桌面快捷方式 / 已安装应用），未知留空</summary>
        public string Source { get; init; } = "";
        public System.Windows.Media.ImageSource? Icon { get; init; }
    }

    private async System.Threading.Tasks.Task ReloadHiddenListAsync()
    {
        var hidden = LayoutStore.LoadHidden().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        var sources = LayoutStore.LoadSources();   // v2.6.0：来源标签取自每次扫描留下的映射
        var rows = new List<HiddenRow>(hidden.Count);
        foreach (var target in hidden)
        {
            var name = await NameFromTargetAsync(target);
            // 图标走缓存（隐藏条目的图标通常早就在缓存里）；没有就后台补，不阻塞列表
            var icon = IconCache.GetCachedIcon(target) ?? IconCache.GetIcon(target);
            rows.Add(new HiddenRow
            {
                Target = target,
                Name = string.IsNullOrEmpty(name) ? Path.GetFileNameWithoutExtension(target) : name,
                Source = sources.TryGetValue(target, out var src) ? src : "",
                Icon = icon
            });
        }
        HiddenList.ItemsSource = rows;
        HiddenCount.Text = $"共 {hidden.Count} 条隐藏条目";
    }

    /// <summary>v2.6.0（方案 §3.4）：行内 − 一键恢复，不用先选中（对齐 Flare）</summary>
    private void RestoreOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not HiddenRow row) return;
        if (string.IsNullOrEmpty(row.Target)) return;

        var actual = _main.RestoreHiddenTargets(new[] { row.Target });
        _ = ReloadHiddenListAsync();
        ShowToast(actual > 0
            ? $"已恢复「{row.Name}」，差量扫描完成后回到网格。"
            : "这个条目已在网格中（或已被恢复），无需重复操作。");
    }

#if DEBUG
    /// <summary>诊断（--settingsact=restoreone）：找到隐藏列表第一行的 − 按钮并真的点它，
    /// 用来验证 XAML 绑定（Tag=HiddenRow）+ 处理器 + 刷新列表整条链路，不绕过任何真实代码。</summary>
    public bool InvokeFirstRowRestore()
    {
        var btn = FindDescendant<System.Windows.Controls.Button>(HiddenList,
            b => b.Content is string s && s == "−" && b.Tag is HiddenRow);
        if (btn is null) return false;
        btn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return true;
    }

    private static T? FindDescendant<T>(System.Windows.DependencyObject root, Func<T, bool> match)
        where T : System.Windows.DependencyObject
    {
        var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t && match(t)) return t;
            var deeper = FindDescendant(child, match);
            if (deeper is not null) return deeper;
        }
        return null;
    }
#endif

    /// <summary>隐藏表存的是目标标识；BUG-028：不再硬编码 C:/D:/E:，任何带根路径的目标都按路径取名</summary>
    private static async System.Threading.Tasks.Task<string> NameFromTargetAsync(string target)
    {
        try
        {
            if (Path.IsPathRooted(target))
            {
                return Path.GetFileNameWithoutExtension(target);
            }
            // UWP AUMID：取包名可读化
            return await System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    var pm = new Windows.Management.Deployment.PackageManager();
                    var family = target.Split('!')[0];
                    var pkg = pm.FindPackagesForUser("", family).FirstOrDefault();
                    return pkg?.DisplayName ?? "";
                }
                catch
                {
                    return "";
                }
            });
        }
        catch
        {
            return "";
        }
    }

    /// <summary>恢复隐藏项：按真实恢复条数提示，且不使用模态弹窗（BUG-035 / BUG-011 / BUG-040）</summary>
    private void RestoreBtn_Click(object sender, RoutedEventArgs e)
    {
        var targets = HiddenList.SelectedItems.Cast<HiddenRow>()
            .Select(i => i.Target).Where(t => !string.IsNullOrEmpty(t)).ToList();
        if (targets.Count == 0)
        {
            ShowToast("请先选中要恢复的条目。");
            return;
        }

        var actual = _main.RestoreHiddenTargets(targets); // 内部触发差量扫描重新收录
        _ = ReloadHiddenListAsync();
        ShowToast(actual > 0
            ? $"已恢复 {actual} 条，差量扫描完成后会回到网格。"
            : "这些条目已在网格中（或已被恢复），无需重复操作。");
    }

    // ---------------- 诊断导出 / 清理（BUG-019 / BUG-039） ----------------

    private void ExportDiagBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var zipPath = Path.Combine(DataDir, $"diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            using var fs = new FileStream(zipPath, FileMode.Create, FileAccess.Write);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Create);

            var logPath = Path.Combine(DataDir, "launch.log");
            if (File.Exists(logPath))
            {
                var entry = zip.CreateEntry("launch.log", CompressionLevel.Optimal);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                foreach (var line in File.ReadLines(logPath))
                {
                    writer.WriteLine(Sanitize(line));
                }
            }

            var cfgPath = Path.Combine(DataDir, "config.json");
            if (File.Exists(cfgPath)) zip.CreateEntryFromFile(cfgPath, "config.json");

            DiagResult.Text = "已导出：" + zipPath;
            ShowToast("诊断包已导出到一瞬数据目录。");
            App.Log(" [设置] 导出诊断日志 " + Path.GetFileName(zipPath));        }
        catch (Exception ex)
        {
            DiagResult.Text = "导出失败：" + ex.Message;
            ShowToast("导出失败：" + ex.Message);
        }
    }

    private void ClearLogBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var logPath = Path.Combine(DataDir, "launch.log");
            if (File.Exists(logPath)) File.Delete(logPath);
            DiagResult.Text = "日志已清理。";
            ShowToast("日志已清理。");
        }
        catch (Exception ex)
        {
            DiagResult.Text = "清理失败：" + ex.Message;
        }
    }

    private void ClearStatsBtn_Click(object sender, RoutedEventArgs e)
    {
        var ok = StatsStore.Clear();
        ReloadHelpPane();
        DiagResult.Text = ok ? "本地统计已清空。" : "统计清空失败（文件被占用）。";
        ShowToast(DiagResult.Text);
    }

    /// <summary>BUG-039：把盘符路径替换为占位符，日志外发不泄露安装路径</summary>
    private static string Sanitize(string line) =>
        Regex.Replace(line, @"[A-Za-z]:[\\/][^\s""'）)]+", "«path»");

    private void ShowToast(string text, int ms = 2200)
    {
        try
        {
            ToastText.Text = text;
            ToastHost.Visibility = Visibility.Visible;
            if (_toastTimer is null)
            {
                _toastTimer = new System.Windows.Threading.DispatcherTimer();
                _toastTimer.Tick += (_, _) =>
                {
                    _toastTimer!.Stop();
                    ToastHost.Visibility = Visibility.Collapsed;
                };
            }
            _toastTimer.Stop();
            _toastTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(800, ms));
            _toastTimer.Start();
        }
        catch
        {
            // 提示失败不影响主流程
        }
    }
}
