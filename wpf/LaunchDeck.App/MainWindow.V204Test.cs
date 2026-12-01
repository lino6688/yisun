#if DEBUG
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LaunchDeck.Models;
using LaunchDeck.Services;

namespace LaunchDeck;

/// <summary>
/// v2.0.4 自检（--v204test）：三条 TAPD 缺陷的回归断言。
///
/// R1（BUG-004）重启后跨页补全：构造"3 页、前两页没排满"的格位 → 落盘 → 模拟重启
///    （_all 变成无洞扁平表）→ 还原 → 每页条目数必须与落盘前一致。
/// R2（BUG-006）并入文件夹后补位动效：结构变化后前移的图块必须带着非零位移起步，
///    并在 ~400ms 内平滑归零（不是瞬间跳位、也不会永久偏着）。
/// R3（BUG-005）文件夹悬浮不显示数量：文件夹容器不能再挂 ToolTip。
/// R4（BUG-1000006）中心带落点 = 替换位置：拖 A 到 B 的格位必须"互换"（A 占 B、B 回 A 原位），
///    并且在落盘后的 layout.json 里也保持互换（不能下次扫描又被还原成"退回原位"）。
///    修订史：①无条件合并 → ②插入顺移（不相邻时看着像没动）→ ③互换 → ④v2.1.0 插入顺延 →
///    ⑤v2.0.5.1 回退到"互换 + 0.65s 合并预览 + 0.3s 微开"（用户反馈组合动作太难触发）。
/// R5（BUG-1000006）落在文件夹格位（未微开）：同样互换格位，不能把应用吸进文件夹。
/// R7（v2.2.0）拖动悬停期间网格冻结：全页位移 0（方案 v1.0 规则 1 / V1）。
/// R8（v2.2.0）松手后一次重排：落库这一批整页起步、240ms 收敛、顺序 = 插入顺延（规则 6 / V7）。
/// R9 阈值 600/600/300。
/// R10（v2.1.2 / v2.1.8）中心带边界 = 图标矩形、图标/列宽 ≤ 56%、源格「+」已移除（BUG-125）、
///    文件夹中心带外扩 1.4 倍（BUG-123）。
/// R11（v2.1.3 / v2.1.4 / v2.1.8 / v2.2.2）拖拽选中蒙层只落在被拖起的图标上（全屏压暗已删）、
///    充能 = 目标自己 1.0→1.02→1.06 的慢放大（v2.2.2 起白色蓄力框整体删除，方案 v1.2 规则 2/7）、
///    文件夹目标同样只充能（300ms 档）、松手从落指处 130ms 快落。
/// R13（v2.2.0）换格滞回 80ms：快速扫过不亮反馈、停满 80ms 才转正（规则 4 / V4）。
/// R14（v2.2.0）合并锁定后 半格内抖动不退锁，拖出半格才退锁（规则 3 / V5）。
/// R15（v2.2.1）合并预览 = 槽位内原地变形（规则 7 / V10）。
/// R16（v2.2.2）文件夹 mini 图标顶对齐（规则 8 / V11）。
/// R17（v2.3.0）文件夹展开样式：无整页压暗 / 标题移出卡片 / 卡片尺寸自适应 / 圆角 24（方案 v1.0 F1~F5）。
/// R19（v2.3.2 / BUG-122）连续 3 次跨页拖拽落库：内存页号、落盘 layout.json、重启还原三段都必须停在第 2 页，
///    且页数不变（用户看到的是"日志写插入第 2 页、落盘却全回第 1 页"）。
/// R12（v2.1.8 / BUG-123）慢速正向接近文件夹：目标被让位推开后，指针仍命中该文件夹、
///    判成中心带、启动微开、驻留期间不许让位，落点解析仍是它（松手才真的放得进去）。
///
/// 全程快照 + 复原（含 layout.json 原文），不改变用户真实布局。
/// </summary>
public partial class MainWindow
{
    private void RunV204Test()
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(async () =>
        {
            var pageSize = Math.Max(1, _cols * _rows);
            var savedSlots = new List<AppEntry>(_slots);
            var savedAll = new List<AppEntry>(_all);
            var savedPage = _currentPage;
            var savedLayout = LayoutStore.LoadLayout();

            try
            {
                // v2.1.2：屏蔽真实鼠标事件。自检用函数直调模拟悬停/拖拽，但真实光标可能正好停在
                // 网格上 —— WPF 会在布局变化时补发 MouseMove，把自检摆好的 _hoverTile 清掉，
                // 表现为 R9 偶发"驻留却不出预览"（速度还会从 50 掉到 5，就是 UpdateDragSpeed 跑过）。
                _testFreezeMouse = true;

                // ---------------- R1：重启后页结构不变（BUG-004） ----------------
                var items = savedSlots.Where(x => x.Kind != "hole").ToList();
                if (items.Count >= pageSize + 3 && pageSize >= 8)
                {
                    // 第 1 页放 8 个（不满）、第 2 页放 pageSize-2 个（不满）、其余全放第 3 页起
                    var first = 8;
                    var second = Math.Max(1, pageSize - 2);
                    var rest = Math.Max(0, Math.Min(items.Count - first - second, pageSize));
                    var built = new List<AppEntry>();
                    built.AddRange(items.Take(first));
                    built.AddRange(Enumerable.Repeat(0, pageSize - first).Select(_ => CreateHole()));
                    built.AddRange(items.Skip(first).Take(second));
                    built.AddRange(Enumerable.Repeat(0, pageSize - second).Select(_ => CreateHole()));
                    built.AddRange(items.Skip(first + second).Take(rest));
                    _slots = built;
                    _all = items.Take(first + second + rest).ToList();

                    var beforeSig = PageCounts(_slots, pageSize);
                    SaveLayoutFromGrid();
                    var savedKeys = LayoutStore.LoadLayout();
                    var holeKeys = savedKeys.Count(k => k == HoleKey);

                    // 模拟重启：_all 是一张没有空位的扁平表（扫描结果），只带顺序
                    _all = items.Take(first + second + rest).ToList();
                    ApplySavedOrder(_all);
                    RestoreSlotsFromSaved();
                    var afterSig = PageCounts(_slots, pageSize);

                    var ok1 = beforeSig == afterSig;
                    LogLaunch($"[v204test] R1 页结构还原：保存 {savedKeys.Count} 键（空位 {holeKeys}）"
                        + $" 之前 [{beforeSig}] 之后 [{afterSig}]"
                        + $" → {(ok1 ? "PASS" : "FAIL（重启后图标跨页挪用）")}");
                }
                else
                {
                    LogLaunch($"[v204test] R1 SKIP：条目不足（items={items.Count}, pageSize={pageSize}）");
                }

                // ---------------- R2：补齐位移动效（BUG-006） ----------------
                _slots = new List<AppEntry>(savedSlots);
                _all = new List<AppEntry>(savedAll);
                _currentPage = Math.Min(savedPage, Math.Max(0, _pageCount - 1));
                RefreshAfterStructureChange();
                GoToPage(0, animate: false);
                UpdateLayout();
                await Task.Delay(120);

                var pageStart = _currentPage * pageSize;
                var pageEnd = Math.Min(_slots.Count, pageStart + pageSize);
                var firstNonHole = -1;
                for (var i = pageStart; i < pageEnd; i++)
                {
                    if (_slots[i].Kind != "hole") { firstNonHole = i; break; }
                }
                if (firstNonHole >= 0 && pageEnd - firstNonHole >= 4)
                {
                    var before = SnapshotPageOrder();
                    // 只动格位（不落盘、不动 _all 语义）：把第 2 格抽走，后面整排前移一格。
                    // 与 AddToFolder 的补位路径几何完全一致，但不产生持久化副作用。
                    var victim = _slots[firstNonHole + 1];
                    for (var i = firstNonHole + 1; i < pageEnd - 1; i++) _slots[i] = _slots[i + 1];
                    _slots[pageEnd - 1] = CreateHole();
                    _all.Remove(victim);

                    RefreshAfterStructureChange();
                    AnimateReflowFrom(before);
                    CaptureSelfTest("v204-reflow-0");   // 起步：图块还在旧格位

                    var peak = 0.0;
                    foreach (var (_, tile) in PageTiles(ActivePage).ToList())
                    {
                        if (!TileVisuals.TryGetValue(tile, out var v)) continue;
                        peak = Math.Max(peak, Math.Max(Math.Abs(v.Shift.X), Math.Abs(v.Shift.Y)));
                    }
                    LogLaunch($"[v204test] R2 起步位移峰值 {peak:F0}px（期望 > 0，说明不是瞬间跳位）");
                    await Task.Delay(90);
                    CaptureSelfTest("v204-reflow-90");  // 90ms：滑到中途

                    await Task.Delay(430);
                    var residual = 0.0;
                    foreach (var (_, tile) in PageTiles(ActivePage).ToList())
                    {
                        if (!TileVisuals.TryGetValue(tile, out var v)) continue;
                        residual = Math.Max(residual, Math.Max(Math.Abs(v.Shift.X), Math.Abs(v.Shift.Y)));
                    }
                    // 弹簧靠 CompositionTarget.Rendering 推进；窗口被遮挡（锁屏/远程桌面断开）时
                    // WPF 会停渲染，残差必然停在半路 —— 这种情况判定为环境限制，不当回归。
                    var frameProbe = 0;
                    EventHandler probeHandler = (_, _) => frameProbe++;
                    CompositionTarget.Rendering += probeHandler;
                    await Task.Delay(300);
                    CompositionTarget.Rendering -= probeHandler;
                    var clockRunning = frameProbe >= 3;
                    var ok2 = peak > 8 && (clockRunning ? residual < 1.0 : true);
                    LogLaunch($"[v204test] R2 落位残差 {residual:F2}px（期望 < 1；300ms 内渲染帧={frameProbe}）"
                        + $" → {(ok2 ? (clockRunning ? "PASS" : "PASS（渲染时钟停摆，残差不可判定）") : "FAIL")}");
                }
                else
                {
                    LogLaunch("[v204test] R2 SKIP：当前页可用格位不足 4 个");
                }

                // ---------------- R3：文件夹悬浮不显示数量（BUG-005） ----------------
                RefreshAfterStructureChange();
                var folderIdx = _slots.FindIndex(x => x.Kind == "folder");
                var folderPage = folderIdx < 0 ? -1 : folderIdx / pageSize;
                if (folderPage >= 0)
                {
                    GoToPage(folderPage, animate: false);
                    UpdateLayout();
                    await Task.Delay(100);
                    var box = PageTiles(ActivePage)
                        .Select(x => FindVisualChild<Border>(x.Tile, b => (b.Tag as string) == "folderbox"))
                        .FirstOrDefault(b => b is not null);
                    var tip = box?.ToolTip;
                    var delay = box is null ? "n/a" : ToolTipService.GetInitialShowDelay(box).ToString();
                    var ok3 = box is not null && tip is null;
                    LogLaunch($"[v204test] R3 文件夹容器 ToolTip={(tip is null ? "null" : tip.ToString())}"
                        + $" InitialShowDelay={delay} → {(ok3 ? "PASS" : "FAIL（悬浮仍提示数量）")}");
                }
                else
                {
                    LogLaunch("[v204test] R3 SKIP：没有文件夹");
                }

                // ---------------- R4：中心带落点 = 插入顺延，不是互换（BUG-121） ----------------
                // 拖 A 到 B 的格位：A 占住 B 原来那一格，B 及其后**整体后移一格**。
                // 旧实现是 A/B 直接互换格位（中间的条目一个都不动），与拖动中的让位预览
                // （顺延）演的不是一回事，松手瞬间画面会翻一下 —— 用户报的"闪现地变一下"。
                _slots = new List<AppEntry>(savedSlots);
                _all = new List<AppEntry>(savedAll);
                _currentPage = 0;
                RefreshAfterStructureChange();
                GoToPage(0, animate: false);
                UpdateLayout();
                await Task.Delay(120);

                var r4Start = _currentPage * pageSize;
                var r4End = Math.Min(_slots.Count, r4Start + pageSize);
                var apps = new List<AppEntry>();
                for (var i = r4Start; i < r4End && apps.Count < 6; i++)
                {
                    if (_slots[i].Kind is not ("folder" or "hole")) apps.Add(_slots[i]);
                }
                if (apps.Count >= 3)
                {
                    var a = apps[^1];   // 被拖条目（靠后，与目标不相邻）
                    var b = apps[0];    // 目标
                    var foldersBefore = _slots.Count(x => x.Kind == "folder");
                    var aOld = _slots.IndexOf(a);
                    var bOld = _slots.IndexOf(b);
                    // 期望顺序：先摘掉 A，再把 A 插到 B 的位置（B 及其后顺延一格）
                    var expectOrder = PageEntriesOnCurrentPage();
                    expectOrder.Remove(a);
                    expectOrder.Insert(expectOrder.IndexOf(b), a);

                    RefreshAfterStructureChange();
                    var ok = PlaceEntryOnto(a, b, rightHalf: false);
                    RefreshAfterStructureChange();
                    var aNew = _slots.IndexOf(a);
                    var bNew = _slots.IndexOf(b);
                    var afterOrder = PageEntriesOnCurrentPage();
                    var orderOk = SequenceEqual(expectOrder, afterOrder);
                    var foldersAfter = _slots.Count(x => x.Kind == "folder");
                    var merged = _slots.Any(x => x.Kind == "folder" && (x.Members?.Contains(a) ?? false));
                    // 落盘也要一起验：只改内存、下次扫描又被 layout.json 还原，就是用户说的"退回去了"
                    SaveLayoutFromGrid();
                    var savedNow = LayoutStore.LoadLayout();
                    var aKey = KeyOf(a);
                    var persistPos = savedNow.FindIndex(k => string.Equals(k, aKey, StringComparison.OrdinalIgnoreCase));
                    var pass = ok && !merged && foldersAfter == foldersBefore
                        && aNew == bOld && bNew == bOld + 1 && orderOk && persistPos == bOld;
                    LogLaunch($"[v204test] R4 插入顺延：'{a.Name}' {aOld}→{aNew}（预期 {bOld}），"
                        + $"'{b.Name}' {bOld}→{bNew}（预期 {bOld + 1}），顺序={string.Join(",", afterOrder.Select(e => e.Name))}"
                        + $"（预期 {string.Join(",", expectOrder.Select(e => e.Name))}）"
                        + $" 文件夹 {foldersBefore}→{foldersAfter} 合并={merged} 落盘位置={persistPos}"
                        + $" → {(pass ? "PASS" : "FAIL（没占住落点/没有顺延/被合并）")}");
                }
                else
                {
                    LogLaunch($"[v204test] R4 SKIP：当前页普通图标不足 3 个（{apps.Count}）");
                }

                // ---------------- R5：落点是文件夹格位（未微开）= 插到它前面、它后移一格，不吸入（BUG-121） ----------------
                // 用户实际报的路径就是这一条：拖过去的那个格位恰好是文件夹（"社交软件"），
                // 旧逻辑无条件 AddToFolder，表现成"合并到一起"。后来又变成"互换格位"，
                // 现在与普通图标同一条规则：插入顺延。
                _slots = new List<AppEntry>(savedSlots);
                _all = new List<AppEntry>(savedAll);
                _currentPage = 0;
                RefreshAfterStructureChange();
                GoToPage(0, animate: false);
                UpdateLayout();
                await Task.Delay(100);

                // 文件夹不一定在第 1 页：找到它所在页并切过去
                var anyFolder = _slots.FindIndex(x => x.Kind == "folder");
                if (anyFolder >= 0)
                {
                    var fp = anyFolder / pageSize;
                    if (fp != _currentPage)
                    {
                        GoToPage(fp, animate: false);
                        UpdateLayout();
                        await Task.Delay(100);
                    }
                }

                var r5Start = _currentPage * pageSize;
                var r5End = Math.Min(_slots.Count, r5Start + pageSize);
                var folderPos = -1;
                for (var i = r5Start; i < r5End; i++)
                {
                    if (_slots[i].Kind == "folder") { folderPos = i; break; }
                }
                var appPos = -1;
                if (folderPos >= 0)
                {
                    for (var i = r5Start; i < r5End; i++)
                    {
                        if (i == folderPos || _slots[i].Kind is "folder" or "hole") continue;
                        appPos = i;
                        break;
                    }
                }
                if (folderPos >= 0 && appPos >= 0)
                {
                    var f = _slots[folderPos];
                    var a = _slots[appPos];
                    var membersBefore = f.MemberCount;
                    // 插到文件夹**之后**（中心带右半 / 落点过中线）—— 相邻时 remove+insert
                    // 天然交换外观，关键在于语义统一：先摘自己，再按锚点插入
                    var expectOrder = PageEntriesOnCurrentPage();
                    expectOrder.Remove(a);
                    expectOrder.Insert(expectOrder.IndexOf(f) + 1, a);
                    RefreshAfterStructureChange();
                    var ok = PlaceEntryOnto(a, f, rightHalf: true);
                    RefreshAfterStructureChange();
                    var aNew = _slots.IndexOf(a);
                    var fNew = _slots.IndexOf(f);
                    var absorbed = f.Members?.Contains(a) ?? false;
                    var orderOk = SequenceEqual(expectOrder, PageEntriesOnCurrentPage());
                    // v2.2.0：期望位置由"摘掉 A、再插到 F 之后"的序列直接推导（不再写死成互换）。
                    // 不相邻时互换式期望本来就是错的：A 插到 F 后面，F 只会因为 A 被摘走而前移一格。
                    var expA = expectOrder.IndexOf(a) + r5Start;
                    var expF = expectOrder.IndexOf(f) + r5Start;
                    var pass = ok && !absorbed && f.MemberCount == membersBefore
                        && aNew == expA && fNew == expF && orderOk;
                    LogLaunch($"[v204test] R5 落点是文件夹（未微开）：'{a.Name}' {appPos}→{aNew}"
                        + $"（预期 {expA}），'{f.Name}' {folderPos}→{fNew}（预期 {expF}）"
                        + $" 顺序一致={orderOk} 成员 {membersBefore}→{f.MemberCount} 吸入={absorbed}"
                        + $" → {(pass ? "PASS" : "FAIL（被吸入/没占住落点）")}");
                }
                else
                {
                    LogLaunch($"[v204test] R5 SKIP：当前页没有可测的文件夹+普通图标（folderPos={folderPos}, appPos={appPos}）");
                }

                // R6（v2.0.8）：落点分区必须在"图块被预览推开"时保持不变。
                // 旧实现用 TranslatePoint 量图块当前位置，让位预览把图块推开一格后，
                // 同一指针会被判成 Left/Right，松手时位移归零又变回 Center →
                // 预览按插入演、落库按互换做，用户看到"松手后又演了一遍"。
                var r6Tile = PageTiles(ActivePage)
                    .Select(x => x.Tile)
                    .FirstOrDefault(t => t is not null && EntryOf(t.DataContext) is { Kind: not "hole" });
                if (r6Tile is not null && r6Tile.ActualWidth > 0)
                {
                    var w0 = r6Tile.ActualWidth;
                    var h0 = r6Tile.ActualHeight;
                    var o0 = r6Tile.TranslatePoint(new System.Windows.Point(0, 0), PageHost);
                    var centerPt = new System.Windows.Point(o0.X + w0 / 2, o0.Y + h0 / 2);
                    var z0 = ZoneOf(r6Tile, centerPt);

                    var v0 = VisualOf(r6Tile);
                    // 停掉可能在跑的弹簧/动画，否则读到的 X 是动画值、写进去的 180 不生效，
                    // 测出来的就不是"位移影响分区"这件事本身
                    StopSpring(r6Tile);
                    v0.Shift.BeginAnimation(TranslateTransform.XProperty, null);
                    v0.Shift.BeginAnimation(TranslateTransform.YProperty, null);
                    v0.Lift.BeginAnimation(TranslateTransform.XProperty, null);
                    v0.Lift.BeginAnimation(TranslateTransform.YProperty, null);
                    var savedX = v0.Shift.X;
                    var savedY = v0.Shift.Y;

                    v0.Shift.X = CellW; v0.Shift.Y = 0;
                    var oR = r6Tile.TranslatePoint(new System.Windows.Point(0, 0), PageHost);
                    var zPushedRight = ZoneOf(r6Tile, centerPt);
                    LogLaunch($"[v204test] R6 诊断：w={w0:0} h={h0:0} 原位origin=({o0.X:0},{o0.Y:0}) "
                        + $"移位后origin=({oR.X:0},{oR.Y:0}) Shift.X={v0.Shift.X:0} 指针=({centerPt.X:0},{centerPt.Y:0})");

                    v0.Shift.X = -CellW; v0.Shift.Y = 0;
                    var zPushedLeft = ZoneOf(r6Tile, centerPt);

                    v0.Shift.Y = CellH;
                    var zPushedDown = ZoneOf(r6Tile, centerPt);

                    // 还原，别把测试残留带进正式画面
                    v0.Shift.X = savedX;
                    v0.Shift.Y = savedY;

                    var pass = z0 == DropZone.Center
                        && zPushedRight == DropZone.Center
                        && zPushedLeft == DropZone.Center
                        && zPushedDown == DropZone.Center;
                    LogLaunch($"[v204test] R6 预览位移下的分区稳定性：原位={z0}，"
                        + $"右推 {CellW:0}px={zPushedRight}，左推 {-CellW:0}px={zPushedLeft}，下推 {CellH:0}px={zPushedDown}"
                        + $" → {(pass ? "PASS" : "FAIL（分区跟着预览位移乱跳，松手会多演一遍动画）")}");
                }
                else
                {
                    LogLaunch("[v204test] R6 SKIP：当前页没有可测的普通图块");
                }

                // R7（v2.2.0 / 方案 v1.0 规则 1，验收 V1）：拖动悬停期间**网格冻结**。
                // 旧实现边拖边让位：目标被推开一格 → 悬停目标变了 → 驻留计时被打断/计错对象，
                // 用户看到的就是"目标 icon 一直动、文件夹合并不了"。现在悬停 300ms 全页位移必须为 0。
                var r7Apps = PageTiles(ActivePage)
                    .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                    .Where(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0)
                    .ToList();
                if (r7Apps.Count >= 2)
                {
                    ResetShiftsOnPage();
                    var r7A = r7Apps[0].Current!;
                    var r7B = r7Apps[^1].Current!;
                    var r7TileB = r7Apps[^1].Tile;
                    var cellB7 = SlotOriginOf(r7TileB);
                    var ptB7 = new System.Windows.Point(cellB7.X + CellW / 2, cellB7.Y + CellH / 2);

                    _dragging = true;
                    _pressEntry = r7A;
                    _pressTile = r7Apps[0].Tile;
                    _dragSpeed = 40;                     // 慢速接近（用户路径）
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    StartHoverTick();

                    UpdateHover(ptB7);                   // 进入目标格（候选）
                    await Task.Delay(120);               // 心跳已过 80ms 滞回 → 转正
                    UpdateHover(ptB7);                   // 真实拖拽会有持续的 MouseMove
                    var shiftAtHover = MaxShiftOnPage();
                    var hoveredName = EntryOf(_hoverTile?.DataContext)?.Name ?? "null";
                    var hoveredB = ReferenceEquals(EntryOf(_hoverTile?.DataContext), r7B);
                    await Task.Delay(260);               // 悬停在目标上继续等
                    var shiftLater = MaxShiftOnPage();
                    // v2.2.2：蓄力圈已删，驻留期反馈 = 目标自己 1.0 → 1.06 的慢放大
                    var chargeOn = _chargeTile is not null && ChargeScaleOf(_chargeTile) > 1.0;

                    _dragging = false;
                    _pressEntry = null;
                    _pressTile = null;
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    _dragSpeed = 0;
                    StopCharge();
                    ResetShiftsOnPage();

                    var pass7 = hoveredB && shiftAtHover < 0.5 && shiftLater < 0.5;
                    LogLaunch($"[v204test] R7 拖拽冻结：命中='{hoveredName}'"
                        + $"（预期 '{r7B.Name}'）悬停瞬间全页位移={shiftAtHover:0.00}px、"
                        + $"停留 260ms 后={shiftLater:0.00}px（预期均 <0.5），目标在充能={chargeOn}"
                        + $" → {(pass7 ? "PASS" : "FAIL（拖动中网格还在动/没命中目标）")}");
                }
                else
                {
                    LogLaunch("[v204test] R7 SKIP：当前页普通图标不足 2 个");
                }

                // R8（v2.2.0 / 规则 6，验收 V7）：松手后**一次**重排 ——
                // 拖动中零位移，落库这一下整页图块同一批起步（位移>1，说明不是瞬移），240ms 内收敛，
                // 落点 = 目标格位、顺序 = 插入顺延（A 占 B 的位置，B 及其后各后移一格）。
                ResetShiftsOnPage();
                var r8Pairs = PageTiles(ActivePage)
                    .Select(x => (x.Slot.Current, x.Tile))
                    .Where(x => x.Current is { Kind: not ("folder" or "hole") })
                    .ToList();
                AppEntry? r8A = null;
                AppEntry? r8B = null;
                FrameworkElement? r8TileB = null;
                for (var i = 0; i + 1 < r8Pairs.Count; i++)
                {
                    var ia = _slots.IndexOf(r8Pairs[i].Current!);
                    var ib = _slots.IndexOf(r8Pairs[i + 1].Current!);
                    if (ia < 0 || ib < 0 || Math.Abs(ia - ib) != 1) continue;
                    r8B = r8Pairs[i].Current;
                    r8TileB = r8Pairs[i].Tile;
                    r8A = r8Pairs[i + 1].Current;
                    break;
                }
                if (r8A is not null && r8B is not null && r8TileB is not null && !ReferenceEquals(r8A, r8B))
                {
                    var bOld8 = _slots.IndexOf(r8B);
                    var cellB8 = SlotOriginOf(r8TileB);
                    var ptB8 = new System.Windows.Point(cellB8.X + CellW / 2, cellB8.Y + CellH / 2);

                    _dragging = true;
                    _pressEntry = r8A;
                    _pressTile = GetTileFor(r8A);
                    _dragSpeed = 40;
                    _hoverTile = r8TileB as Border;
                    _hoverSlotIndex = _slots.IndexOf(r8B);
                    await Task.Delay(60);
                    var frozen8 = MaxShiftOnPage();        // 拖动中：应当是 0

                    var landedOk = CommitInsertAtSlot(r8A, ptB8, false);
                    var batch8 = MaxShiftOnPage();         // 松手这一批：>1 才说明补位动画真的起了
                    var landedAt = _slots.IndexOf(r8A);
                    var order8 = PageEntriesOnCurrentPage();
                    var destIdx8 = landedAt - _currentPage * Math.Max(1, _cols * _rows);
                    var orderOk = destIdx8 >= 0 && destIdx8 + 1 < order8.Count
                                  && ReferenceEquals(order8[destIdx8], r8A)
                                  && ReferenceEquals(order8[destIdx8 + 1], r8B);
                    await Task.Delay(460);                 // 240ms 弹簧 + 一帧余量
                    var settled8 = MaxShiftOnPage();       // 收敛

                    _dragging = false;
                    _pressEntry = null;
                    _pressTile = null;
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    _dragSpeed = 0;
                    ResetShiftsOnPage();

                    var pass8 = frozen8 < 0.5 && landedOk && batch8 > 1.0 && settled8 < 1.0
                                && landedAt == bOld8 && orderOk;
                    LogLaunch($"[v204test] R8 松手一次重排：拖动中位移={frozen8:0.00}px（预期<0.5）；"
                        + $"落点={landedAt}/目标={bOld8}，落库这一批位移={batch8:0.0}px（预期>1，整批起步），"
                        + $"460ms 后={settled8:0.00}px（预期<1）；顺序 A→B 顺延={orderOk}"
                        + $" → {(pass8 ? "PASS" : "FAIL（拖动中在动/落点错/没动画/一瞬间跳完）")}");
                }
                else
                {
                    LogLaunch("[v204test] R8 SKIP：当前页普通图标不足 2 个");
                }

                // R9（v2.0.5 / v2.2.0）：驻留阈值必须是 600（合并预览）/ 600（自动展开）/ 300（微开）ms，
                // 且真停够久会弹出合并预览、高速掠过（>800px/s）不会。
                var r9OkConst = MergePreviewDelayMs == 600 && FolderSpringMs == 600 && FolderPeekMs == 300;
                var r9App = PageTiles(ActivePage)
                    .Select(x => (x.Slot.Current, x.Tile))
                    .Where(x => x.Current is { Kind: not ("folder" or "hole") })
                    .ToList();
                if (r9App.Count >= 2)
                {
                    var drag = r9App[^1].Current!;
                    var hoverTile = r9App[0].Tile;
                    var hoverEntry = r9App[0].Current!;
                    _dragging = true;
                    _pressEntry = drag;
                    _hoverTile = hoverTile as Border;
                    _hoverSlotIndex = _slots.IndexOf(hoverEntry);
                    _dragSpeed = 50;                       // 静止悬停
                    RestartHoverIntent();
                    LogLaunch($"[v204test] R9 诊断a：hoverBorder={(_hoverTile is null ? "null" : "ok")} "
                        + $"kind={hoverEntry.Kind} dragging={_dragging} press={_pressEntry?.Name ?? "null"} "
                        + $"timer={(_mergeTimer is null ? "null" : "set")} zone={_hoverZone}");
                    await Task.Delay(MergePreviewDelayMs + 90);
                    var previewAppeared = ReferenceEquals(_mergePreviewTarget, hoverEntry);
                    LogLaunch($"[v204test] R9 诊断：timer={(_mergeTimer is null ? "null" : "armed")} "
                        + $"hoverTile={(hoverTile is null ? "null" : EntryOf(hoverTile.DataContext)?.Name ?? "?")} "
                        + $"drag='{drag.Name}' previewTarget={_mergePreviewTarget?.Name ?? "null"} "
                        + $"speed={DragSpeed:0} wiggle={_wiggleMode}");
                    HideMergePreview();
                    _mergeTimer?.Stop();

                    // 高速掠过：同样的驻留时间，但不该出预览。
                    // v2.1.8：驻留判定新增"静止 ≥120ms 就把速度判 0"（指针停下不再有 MouseMove），
                    // 所以这里必须真的保持"还在动"——每 60ms 刷一次速度与时间戳，否则就成了"停下"。
                    _dragSpeed = 1500;
                    // v2.2.1：先把"最后移动时间"刷成现在 —— 心跳看的是"静止 ≥120ms"，如果这里留着
                    // 上一段的旧时间戳，第一帧就会被判成"停下了"，补起驻留计时 → 掠过也出预览（假红）
                    _lastDragAt = DateTime.UtcNow;
                    RestartHoverIntent();
                    var previewOnFast = false;
                    var fastT0 = DateTime.UtcNow;
                    while ((DateTime.UtcNow - fastT0).TotalMilliseconds < MergePreviewDelayMs + 120)
                    {
                        await Task.Delay(20);              // v2.2.0：心跳 40ms，刷新要更快于"静止 120ms"判定
                        _dragSpeed = 1500;
                        _lastDragAt = DateTime.UtcNow;
                        if (_mergePreviewTarget is not null) { previewOnFast = true; break; }
                    }
                    HideMergePreview();
                    _mergeTimer?.Stop();
                    _dragging = false;
                    _pressEntry = null;
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    _dragSpeed = 0;

                    var pass9 = r9OkConst && previewAppeared && !previewOnFast;
                    LogLaunch($"[v204test] R9 驻留状态机：阈值 {MergePreviewDelayMs}/{FolderSpringMs}/{FolderPeekMs}ms"
                        + $"（预期 600/600/300）{MergePreviewDelayMs}ms 驻留出预览={previewAppeared}，"
                        + $"高速掠过出预览={previewOnFast}"
                        + $" → {(pass9 ? "PASS" : "FAIL（阈值不对/驻留不出预览/掠过误触）")}");
                }
                else
                {
                    LogLaunch("[v204test] R9 SKIP：当前页普通图标不足 2 个");
                }

                // R10（v2.1.2 拖拽降噪 / v2.1.8 BUG-125）：①中心带边界必须正好落在图标左右边上
                // （可见边界），不再是"图块宽的 26%"那种看不见的阈值；②密度：图标 / 列宽 ≤ 56%；
                // ③源格虚线「+」已按用户要求移除 —— 断言改成"视觉树里不应再有这个元素"；
                // ④文件夹目标的中心带要放大 1.4 倍（BUG-123：不然"拖到文件夹上"经常被判成插旁边）。
                var r10Pair = PageTiles(ActivePage)
                    .Select(x => (x.Slot.Current, x.Tile))
                    .FirstOrDefault(x => x.Current is { Kind: not ("folder" or "hole") });
                if (r10Pair.Tile is not null && r10Pair.Tile.ActualWidth > 0 && IconSize > 0)
                {
                    var rt = r10Pair.Tile;
                    // 必须用槽位坐标，不能用 TranslatePoint —— 图块身上可能还挂着上一次测试的
                    // Shift / hover Scale，量出来会偏几个像素（R6 已经吃过一次这个亏）
                    var cell0 = SlotOriginOf(rt);
                    var tw = rt.ActualWidth;
                    var tileX = cell0.X + (CellW - tw) / 2;
                    var tileY = cell0.Y + Math.Max(0, (CellH - rt.ActualHeight) / 2);
                    var iconL = tileX + (tw - IconSize) / 2;
                    var iconR = iconL + IconSize;
                    var midY = tileY + IconSize / 2;

                    var zInL = ZoneOf(rt, new System.Windows.Point(iconL + 3, midY));
                    var zOutL = ZoneOf(rt, new System.Windows.Point(iconL - 8, midY));
                    var zInR = ZoneOf(rt, new System.Windows.Point(iconR - 3, midY));
                    var zOutR = ZoneOf(rt, new System.Windows.Point(iconR + 8, midY));

                    var ratio = CellW > 0 ? IconSize / CellW : 1;
                    var r10ZoneOk = zInL == DropZone.Center && zInR == DropZone.Center
                        && zOutL == DropZone.Left && zOutR == DropZone.Right;
                    var r10DensityOk = ratio <= LayoutSpec.IconFillMax + 0.02;

                    // ③ 源格虚线「+」必须已经移除（BUG-125）
                    var hintGone = FindName("SlotHint") is null
                        && FindVisualChild<System.Windows.Controls.Grid>(DragLayer, g => g.Name == "SlotHint") is null;

                    // ④ 文件夹中心带放大（BUG-123）：图标外 8px 仍应判成 Center
                    var f10 = PageTiles(ActivePage)
                        .Select(x => (x.Slot.Current, x.Tile))
                        .FirstOrDefault(x => x.Current is { Kind: "folder" } && x.Tile.ActualWidth > 0);
                    var folderZoneOk = true;
                    var fzOut = "-";
                    if (f10.Tile is not null)
                    {
                        var fcell = SlotOriginOf(f10.Tile);
                        var ftw = f10.Tile.ActualWidth;
                        // 与 ZoneOf 同一套坐标：图块在格内居中（左右各留 (CellW-w)/2）
                        var fIconL = fcell.X + (CellW - ftw) / 2 + (ftw - IconSize) / 2;
                        var fMidY = fcell.Y + Math.Max(0, (CellH - f10.Tile.ActualHeight) / 2) + IconSize / 2;
                        // 图标边外 10px（旧中心带边界之外、1.4 倍之内）：应仍是 Center
                        var zf = ZoneOf(f10.Tile, new System.Windows.Point(fIconL - 10, fMidY));
                        fzOut = zf.ToString();
                        folderZoneOk = zf == DropZone.Center;
                    }

                    var pass10 = r10ZoneOk && r10DensityOk && hintGone && folderZoneOk;
                    LogLaunch($"[v204test] R10 拖拽降噪：格={CellW:0}x{CellH:0} 图块={tw:0}x{rt.ActualHeight:0} "
                        + $"图标左={iconL:0}；图标边内 3px={zInL}/{zInR}（预期 Center/Center），"
                        + $"边外 8px={zOutL}/{zOutR}（预期 Left/Right）；"
                        + $"密度 {IconSize:0}/{CellW:0} = {ratio:P0}（上限 {LayoutSpec.IconFillMax:P0}）；"
                        + $"源格「+」已移除={hintGone}；文件夹中心带外扩 10px={fzOut}（预期 Center）"
                        + $" → {(pass10 ? "PASS" : "FAIL（边界不是图标边/图标过大/还有空槽/文件夹热区没放大）")}");
                }
                else
                {
                    LogLaunch("[v204test] R10 SKIP：当前页没有可测的普通图块");
                }

                // R11（v2.1.3 拖拽体感 / v2.1.4~v2.1.5 选中蒙层）：
                //   ①拖起后只有**被拖起的那一枚图标**带选中蒙层（GhostMask，半透明暗色），
                //     松手幽灵层与源格「+」一起收起；全屏压暗已按用户反馈删除，不再出现；
                //     ①b 拖文件夹时换同圆角的圆角层（GhostFolderMask）压暗毛玻璃+九宫格，
                //        此时应用图标的图标蒙版必须收起（两者互斥，不能叠两层暗）；
                //   ②悬停普通图标 → 0ms 就有蓄力圈，圈心对准图标中心、直径 = 图标 1.62 倍，
                //     并在 600ms 内收缩到 1.30 倍（= 合并到点）；
                //   ③落库后图块从**松手指针处**收到格位（不是从拖动起点），130ms 到位后归零。
                var r11Pair = PageTiles(ActivePage)
                    .Select(x => (x.Slot.Current, x.Tile))
                    .FirstOrDefault(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0);
                if (r11Pair.Tile is not null && r11Pair.Current is not null && IconSize > 0)
                {
                    var rt11 = r11Pair.Tile;
                    var e11 = r11Pair.Current;

                    // ① 选中蒙层（v2.1.4：全屏压暗已去掉，只压被拖起的那一枚图标）
                    _pressEntry = e11;
                    _pressTile = rt11;
                    BeginItemDrag(new System.Windows.Point(Root.ActualWidth / 2, Root.ActualHeight / 2));
                    Ghost.UpdateLayout();
                    var mask11 = FindVisualChild<System.Windows.Shapes.Rectangle>(
                        Ghost, r => r.Name == "GhostMask");
                    var maskOn = mask11 is { Visibility: Visibility.Visible };
                    var maskA = mask11?.Fill is SolidColorBrush sb11 ? sb11.Color.A : 0;
                    HideGhost(rt11);

                    // ①b 文件夹幽灵同款蒙层（v2.1.5）：圆角层压在毛玻璃+九宫格之上，
                    //     应用图标的图标蒙版同时收起（两者互斥，不能叠成双层暗）
                    var folderPair = PageTiles(ActivePage)
                        .Select(x => (x.Slot.Current, x.Tile))
                        .FirstOrDefault(x => x.Current is { Kind: "folder" } && x.Tile.ActualWidth > 0);
                    var hasFolder = folderPair.Tile is not null && folderPair.Current is not null;
                    var fMaskOn = false;
                    var fMaskA = -1;
                    var appMaskOff = false;
                    if (hasFolder)
                    {
                        _pressEntry = folderPair.Current;
                        _pressTile = folderPair.Tile;
                        BeginItemDrag(new System.Windows.Point(Root.ActualWidth / 2, Root.ActualHeight / 2));
                        Ghost.UpdateLayout();
                        var fMask = FindVisualChild<System.Windows.Controls.Border>(
                            Ghost, b => b.Name == "GhostFolderMask");
                        var appMask = FindVisualChild<System.Windows.Shapes.Rectangle>(
                            Ghost, r => r.Name == "GhostMask");
                        fMaskOn = fMask is { Visibility: Visibility.Visible };
                        fMaskA = fMask?.Background is SolidColorBrush fb ? fb.Color.A : 0;
                        appMaskOff = appMask is null || appMask.Visibility == Visibility.Collapsed;
                        // 出图：文件夹幽灵单独挪到网格下方空白处
                        MoveGhost(new System.Windows.Point(Root.ActualWidth * 0.5, Root.ActualHeight * 0.90));
                        Ghost.UpdateLayout();
                        await Task.Delay(140);
                        CaptureRoot("dragshot-1c-folder-ghost.png");
                        HideGhost(folderPair.Tile);
                    }
                    ReleaseDragCapture();
                    _dragging = false;
                    _hoverTile = null;
                    _pressEntry = null;
                    _pressTile = null;
                    var maskOff = DragLayer.Visibility == Visibility.Collapsed;

                    // ② 充能反馈（v2.2.2 / 方案 v1.2 规则 2 + 规则 7）：**没有任何描边/外框**，
                    //    进度完全由目标自己的缩放表达：起点 1.0 → 120ms 到 1.02（0ms 反馈）→
                    //    驻留结束到 1.06；移走即回 1.0。旧版 MergeRing 节点必须已从 XAML 删除。
                    var img11 = FindVisualChild<System.Windows.Controls.Image>(rt11);
                    var iconOrigin11 = (img11 ?? (FrameworkElement)rt11)
                        .TranslatePoint(new System.Windows.Point(0, 0), Root);
                    var noRingNode = FindName("MergeRing") is null;
                    _chargeTile = null;
                    ChargeTile(rt11, MergePreviewDelayMs);
                    var chgStart = ChargeScaleOf(rt11);
                    await Task.Delay(190);
                    var chgKick = ChargeScaleOf(rt11);
                    await Task.Delay(520);
                    var chgFull = ChargeScaleOf(rt11);
                    StopCharge();
                    await Task.Delay(170);
                    var chgBack = ChargeScaleOf(rt11);
                    var chargeOk = noRingNode
                        && chgStart is > 0.99 and < 1.03        // 起手不跳
                        && chgKick is > 1.005 and < 1.058       // 190ms 时已过 1.02 档但还没满
                        && Math.Abs(chgFull - DwellChargeScale) < 0.008
                        && chgBack < 1.005;                      // 取消后回原尺寸

                    // ②b 文件夹目标同样是"充能"（300ms 档，收满 → 微开 1.12），不再有吸附框
                    var folderChargeOk = true;
                    var folderChargeInfo = "SKIP（本页无文件夹）";
                    if (hasFolder)
                    {
                        _chargeTile = null;
                        ChargeTile(folderPair.Tile!, FolderPeekMs);
                        await Task.Delay(160);
                        var fChg = ChargeScaleOf(folderPair.Tile);
                        folderChargeOk = fChg > 1.005 && FindName("MergeRing") is null;
                        folderChargeInfo = $"充能缩放={fChg:0.000}（预期 >1.005，档位 {FolderPeekMs}ms）";
                        // 出图（人工验收）：充能中的文件夹目标 —— 只有轻微放大，没有白框
                        try { CaptureRoot("dragshot-1d-folder-charge.png"); } catch { }
                        StopCharge();
                    }

                    // ③ 松手快落：把"落指处"造在格位右侧 1.2 格，落库后必须先回到那儿再收回
                    ResetShiftsOnPage();
                    var landed11 = (img11 ?? (FrameworkElement)rt11)
                        .TranslatePoint(new System.Windows.Point(0, 0), PageHost);
                    var off11 = PageHost.TranslatePoint(new System.Windows.Point(0, 0), Root);
                    var dropDx = CellW * 1.2;
                    _dropLandFrom = new System.Windows.Point(off11.X + landed11.X + dropDx, off11.Y + landed11.Y);
                    _skipReflowEntry = e11;
                    AnimateDropLand(e11);
                    var startShift = ShiftMagnitudeOf(rt11);
                    await Task.Delay(45);
                    var midShift = ShiftMagnitudeOf(rt11);
                    await Task.Delay(255);
                    var endShift = ShiftMagnitudeOf(rt11);
                    LogLaunch($"[v204test] R11 诊断 快落位移采样 0ms={startShift:0.0} 45ms={midShift:0.0} 300ms={endShift:0.0}");
                    _skipReflowEntry = null;
                    _dropLandFrom = null;
                    ResetShiftsOnPage();

                    var folderMaskOk = !hasFolder || (fMaskOn && fMaskA is > 40 and < 120 && appMaskOff);
                    var pass11 = maskOn && maskOff && maskA is > 40 and < 120 && folderMaskOk
                        && chargeOk && folderChargeOk
                        && Math.Abs(startShift - dropDx) < 2.0 && endShift < 1.0;
                    LogLaunch($"[v204test] R11 拖拽体感：选中蒙层 出现={maskOn}/alpha={maskA}"
                        + $"幽灵收起={maskOff}；"
                        + $"文件夹蒙层 {(hasFolder ? $"出现={fMaskOn}/alpha={fMaskA}/应用蒙版收起={appMaskOff}" : "SKIP（本页无文件夹）")}；"
                        + $"充能 旧白框节点已删={noRingNode} 缩放 {chgStart:0.000}→{chgKick:0.000}"
                        + $"（190ms）→{chgFull:0.000}（预期 1.000→≈1.02→{DwellChargeScale:0.00}）"
                        + $"/取消后={chgBack:0.000}；"
                        + $"文件夹目标 {folderChargeInfo}；"
                        + $"快落 起点位移={startShift:0}（预期≈{dropDx:0}）到位后={endShift:0.00}"
                        + $" → {(pass11 ? "PASS" : "FAIL（蒙层/框/微开档/快落有一项不对）")}");

                    // 出图（人工验收）：拖起态 = 蒙层 + 源格空槽 + 蓄力圈（圈套在**另一个**图标上，
                    // 也就是真实场景里用户在瞄准的那个）；合并态 = 收满后弹出文件夹
                    try
                    {
                        var shotTarget = PageTiles(ActivePage)
                            .Select(x => (x.Slot.Current, x.Tile))
                            .FirstOrDefault(x => x.Tile is not null && x.Tile.ActualWidth > 0
                                                 && !ReferenceEquals(x.Current, e11)
                                                 && x.Current is { Kind: not ("folder" or "hole") });
                        _pressEntry = e11;
                        _pressTile = rt11;
                        _hoverTile = shotTarget.Tile as Border;
                        var ghostTo = shotTarget.Tile is not null
                            ? shotTarget.Tile.TranslatePoint(
                                new System.Windows.Point(shotTarget.Tile.ActualWidth / 2, 40), Root)
                            : new System.Windows.Point(Root.ActualWidth / 2, Root.ActualHeight / 2);
                        BeginItemDrag(ghostTo);
                        Ghost.UpdateLayout();
                        if (shotTarget.Tile is not null && shotTarget.Current is not null)
                            ChargeTile(shotTarget.Tile, MergePreviewDelayMs);
                        await Task.Delay(260);
                        CaptureRoot("dragshot-1-ring.png");
                        // v2.1.4：把幽灵挪到网格下方的空白处再出一张 —— 单看"被选中图标的蒙层"
                        // 与周围正常图标的对比（全屏不再压暗，蒙层只属于这一枚）
                        MoveGhost(new System.Windows.Point(Root.ActualWidth * 0.5, Root.ActualHeight * 0.90));
                        Ghost.UpdateLayout();
                        await Task.Delay(120);
                        CaptureRoot("dragshot-1b-ghost.png");
                        MoveGhost(ghostTo);
                        Ghost.UpdateLayout();
                        await Task.Delay(80);
                        if (shotTarget.Tile is not null && shotTarget.Current is not null)
                            ShowMergePreview(shotTarget.Tile, shotTarget.Current);
                        await Task.Delay(260);
                        CaptureRoot("dragshot-2-merge.png");
                    }
                    catch (Exception ex)
                    {
                        LogLaunch($"!! [v204test] R11 截图失败：{ex.GetType().Name} {ex.Message}");
                    }
                    finally
                    {
                        HideMergePreview();
                        HideGhost(rt11);
                        ReleaseDragCapture();
                        _dragging = false;
                        _hoverTile = null;
                        _pressEntry = null;
                        _pressTile = null;
                        ResetShiftsOnPage();
                    }
                }
                else
                {
                    LogLaunch("[v204test] R11 SKIP：当前页没有可测的普通图块");
                }

                // R12（v2.1.8 / BUG-123）：慢速正向接近文件夹 —— 让位把目标推开后，
                // 指针仍必须命中**那个文件夹**、判成中心带、启动微开计时，松手才能放进去。
                // 旧实现走 VisualTreeHelper 命中：图块被平移一格后，同一指针命中的是邻格图块，
                // 分区变成 Left、驻留不启动，松手退化成"换位"（用户："从前往后怎么都放不进去"）。
                var r12Folder = PageTiles(ActivePage)
                    .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                    .FirstOrDefault(x => x.Current is { Kind: "folder" } && x.Tile.ActualWidth > 0 && x.Slot >= 0);
                var r12App = PageTiles(ActivePage)
                    .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                    .FirstOrDefault(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0 && x.Slot >= 0);
                if (r12Folder.Current is not null && r12App.Current is not null
                    && !ReferenceEquals(r12Folder.Current, r12App.Current))
                {
                    var fTile12 = r12Folder.Tile;
                    var fCell = SlotOriginOf(fTile12);
                    var ptFolder = new System.Windows.Point(fCell.X + CellW / 2, fCell.Y + CellH / 2);

                    _dragging = true;
                    _dragFromFolder = false;
                    _pressEntry = r12App.Current;
                    _pressTile = r12App.Tile;
                    _openFolder = null;
                    _wiggleMode = false;
                    _dragSpeed = 40;                      // 慢速：与用户路径一致（不是一步直达）
                    ClearHoverVisual();
                    _hoverSlotIndex = -1;
                    _hoverCandidateSlot = -1;
                    _hoverCandidateTile = null;
                    StartHoverTick();

                    // 人为把文件夹平移一格（模拟让位预览把它推开）：可视位置 ≠ 槽位
                    var shifted = false;
                    if (TileVisuals.TryGetValue(fTile12, out var fv12))
                    {
                        fv12.Shift.BeginAnimation(TranslateTransform.XProperty, null);
                        fv12.Shift.X = CellW;
                        shifted = true;
                    }
                    var offBefore = fTile12.TranslatePoint(new System.Windows.Point(0, 0), PageHost);

                    UpdateHover(ptFolder);                 // 指针在文件夹的**槽位**上（记为候选）
                    await Task.Delay(110);                 // v2.2.0：过 80ms 滞回，心跳把它转正
                    UpdateHover(ptFolder);
                    var hitName = EntryOf(_hoverTile?.DataContext)?.Name;
                    var hitFolder = ReferenceEquals(EntryOf(_hoverTile?.DataContext), r12Folder.Current);
                    var zone12 = _hoverZone;

                    // 驻留：计时开始后网格冻结（v2.2.0 起全程冻结，这里断言位移为 0）
                    RestartHoverIntent();
                    var armed = _folderPeekTimer is not null && ReferenceEquals(_dwellEntry, r12Folder.Current);
                    // 除"人为平移的那枚文件夹"外，其余图块位移必须为 0（网格冻结）
                    var noReflow = true;
                    foreach (var (slot, tile) in PageTiles(ActivePage).ToList())
                    {
                        if (ReferenceEquals(tile, fTile12)) continue;
                        if (slot.Current is null || slot.Current.Kind == "hole") continue;
                        if (ShiftMagnitudeOf(tile) >= 0.5) { noReflow = false; break; }
                    }

                    await Task.Delay(FolderPeekMs + 140);
                    var peeked = ReferenceEquals(_peekTarget, r12Folder.Current);
                    var (dropEntry, dropZone, _) = ResolveDropTargetEx(ptFolder, r12App.Current!, null);
                    var dropFolders = ReferenceEquals(dropEntry, r12Folder.Current) && dropZone == DropZone.Center;
                    // 松手分支的判据：HandleDrop 要求 dropTarget == peekTarget 才 AddToFolder
                    var wouldPutIn = dropFolders && ReferenceEquals(_peekTarget, dropEntry);

                    // 复位
                    if (shifted && TileVisuals.TryGetValue(fTile12, out var fv12b))
                    {
                        fv12b.Shift.BeginAnimation(TranslateTransform.XProperty, null);
                        fv12b.Shift.X = 0;
                    }
                    ClearHoverVisual();
                    _dwellEntry = null;
                    _folderHoverTimer?.Stop();
                    _folderPeekTimer?.Stop();
                    PeekFolder(null, false);
                    StopCharge();
                    _dragging = false;
                    _pressEntry = null;
                    _pressTile = null;
                    _dragSpeed = 0;
                    ResetShiftsOnPage();

                    var offAfter = fTile12.TranslatePoint(new System.Windows.Point(0, 0), PageHost);
                    var pass12 = hitFolder && zone12 == DropZone.Center && armed && noReflow
                                 && peeked && dropFolders && wouldPutIn;
                    LogLaunch($"[v204test] R12 慢速接近文件夹：目标被推开 {CellW:0}px（位移 {offBefore.X - offAfter.X:0} 已复位）"
                        + $"命中='{hitName}'（预期 '{r12Folder.Current.Name}'）分区={zone12}（预期 Center）；"
                        + $"驻留起计时={armed} 拖动中位移=0={noReflow} {FolderPeekMs}ms 后微开={peeked}；"
                        + $"落点解析='{dropEntry?.Name ?? "null"}'/{dropZone} 放入={wouldPutIn}"
                        + $" → {(pass12 ? "PASS" : "FAIL（命中被让位带偏/没起计时/没微开/落点不是文件夹）")}");
                }
                else
                {
                    LogLaunch($"[v204test] R12 SKIP：当前页没有「文件夹 + 普通图标」组合"
                        + $"（folder={r12Folder.Current?.Name ?? "null"}, app={r12App.Current?.Name ?? "null"}）");
                }

                // R13（v2.2.0 / 方案 v1.0 规则 4，验收 V4）：换格滞回 80ms ——
                // 相邻格各停 30ms 的快速扫过不许亮任何反馈/起任何计时；在同一格停满 80ms 才转正。
                var r13Apps = PageTiles(ActivePage)
                    .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                    .Where(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0 && x.Slot >= 0)
                    .ToList();
                if (r13Apps.Count >= 2)
                {
                    var r13Drag = r13Apps[0].Current!;
                    _dragging = true;
                    _pressEntry = r13Drag;
                    _pressTile = r13Apps[0].Tile;
                    _dragSpeed = 400;                        // 扫过（未超 800，但也没停）
                    ClearHoverVisual();
                    _hoverCandidateSlot = -1;
                    _hoverCandidateTile = null;
                    StartHoverTick();

                    var sawHover = false;
                    // v2.2.2：反馈从"描边框"变成"目标微放大"，所以扫过时查的是有没有图块被放大
                    var sawCharge = false;
                    foreach (var (_, __, tile) in r13Apps.Skip(1).Take(3))
                    {
                        var c = SlotOriginOf(tile);
                        UpdateHover(new System.Windows.Point(c.X + CellW / 2, c.Y + CellH / 2));
                        await Task.Delay(30);                // 每格 < 80ms
                        if (_hoverTile is not null) sawHover = true;
                        if (ChargeScaleOf(tile) > 1.005) sawCharge = true;
                    }
                    var sweepClean = !sawHover && !sawCharge;

                    // 停在同一格：心跳满 80ms 后转正（目标开始充能）
                    var lastTile = r13Apps.Skip(1).Take(3).Last().Tile;
                    var lastEntry = EntryOf(lastTile.DataContext);
                    var cl = SlotOriginOf(lastTile);
                    var ptStay = new System.Windows.Point(cl.X + CellW / 2, cl.Y + CellH / 2);
                    _dragSpeed = 40;                          // 停下
                    _lastDragAt = DateTime.UtcNow;
                    UpdateHover(ptStay);
                    await Task.Delay(140);
                    var promoted = ReferenceEquals(EntryOf(_hoverTile?.DataContext), lastEntry);
                    var chargeAfter = _chargeTile is not null && ChargeScaleOf(_chargeTile) > 1.0;

                    _dragging = false;
                    _pressEntry = null;
                    _pressTile = null;
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    _dragSpeed = 0;
                    StopCharge();
                    ResetShiftsOnPage();

                    var pass13 = sweepClean && promoted && chargeAfter;
                    LogLaunch($"[v204test] R13 换格滞回：每格停 30ms 扫过 → 出现悬停={sawHover}/出现放大={sawCharge}"
                        + $"（预期均 False）；同一格停满 80ms → 转正={promoted}/充能中={chargeAfter}"
                        + $" → {(pass13 ? "PASS" : "FAIL（扫过就闪 / 停下等不到反馈）")}");
                }
                else
                {
                    LogLaunch("[v204test] R13 SKIP：当前页普通图标不足 2 个");
                }

                // R14（v2.2.0 / 方案 v1.0 规则 3，验收 V5）：合并锁定后 半格内抖动不退锁，
                // 拖出半格以上才退锁（回到 [拖起]）。旧实现是 16px 硬阈值，手一抖预览就没了。
                var r14Pair = PageTiles(ActivePage)
                    .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                    .Where(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0 && x.Slot >= 0)
                    .ToList();
                if (r14Pair.Count >= 2)
                {
                    var r14Drag = r14Pair[0].Current!;
                    var r14Target = r14Pair[1].Current!;
                    var r14Tile = r14Pair[1].Tile;
                    var cellT = SlotOriginOf(r14Tile);
                    var anchor = new System.Windows.Point(cellT.X + CellW / 2, cellT.Y + CellH / 2);
                    var tol = MergeLockTolerancePx();

                    _dragging = true;
                    _pressEntry = r14Drag;
                    _pressTile = r14Pair[0].Tile;
                    _dragSpeed = 20;
                    _hoverTile = r14Tile as Border;
                    _hoverSlotIndex = r14Pair[1].Slot;
                    ShowMergePreview(r14Tile, r14Target);
                    _mergePreviewAnchor = anchor;           // 直接指定锚点，避免真实鼠标位置干扰
                    var locked = _mergePreviewTarget is not null;   // v2.2.1：预览=图块内皮肤，按状态字段判

                    // 抖动 0.4 格（< 半格）。**必须是"手慢慢偏过去"**：一格 72px 的瞬移在真实
                    // 鼠标里等于 4000+ DIP/s，会被速度闸门判成"用户在赶路"而退锁（那是设计，
                    // 不是 bug）。这里把上一次采样摆到 200ms 前，速度 ≈360 DIP/s = 慢速漂移。
                    var shake = Math.Min(CellW, CellH) * 0.4;
                    _lastDragPt = anchor;
                    _lastDragAt = DateTime.UtcNow.AddMilliseconds(-200);
                    _pendingRootPt = PageHost.TranslatePoint(
                        new System.Windows.Point(anchor.X + shake, anchor.Y), Root);
                    FlushDragWork();
                    var heldShake = _mergePreviewTarget is not null;

                    // 拖出 0.75 格（> 半格），同样是慢速挪出去
                    var outPx = Math.Min(CellW, CellH) * 0.75;
                    _lastDragPt = new System.Windows.Point(anchor.X + shake, anchor.Y);
                    _lastDragAt = DateTime.UtcNow.AddMilliseconds(-200);
                    _pendingRootPt = PageHost.TranslatePoint(
                        new System.Windows.Point(anchor.X + outPx, anchor.Y), Root);
                    FlushDragWork();
                    // 退锁 = 目标记录已清（淡出动画 160ms 期间 Visibility 仍是 Visible，不能拿它判）
                    var released = _mergePreviewTarget is null;

                    HideMergePreview();
                    _dragging = false;
                    _pressEntry = null;
                    _pressTile = null;
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    _dragSpeed = 0;
                    ResetShiftsOnPage();

                    var pass14 = locked && heldShake && released && tol >= Math.Min(CellW, CellH) * 0.45;
                    LogLaunch($"[v204test] R14 锁定容差：容忍半径={tol:0.0}px（格 {CellW:0}×{CellH:0}，预期≈半格）；"
                        + $"锁定={locked} 抖 {shake:0}px 后仍锁={heldShake} 拖出 {outPx:0}px 后解锁={released}"
                        + $" → {(pass14 ? "PASS" : "FAIL（抖一下就退锁 / 拖远了还不退）")}");
                }
                else
                {
                    LogLaunch("[v204test] R14 SKIP：当前页普通图标不足 2 个");
                }

                // R15（v2.2.1 / 方案 v1.1 规则 7，验收 V10 + V6）：合并预览形态 = 槽位内原地变形。
                // 判据：①皮肤长在**目标图块里**（不是 DragLayer 上的浮层）；②容器尺寸 == IconSize；
                // ③名称与普通文件夹同字号；④锁定期幽灵缩到 ≤0.2 淡出；⑤悬停期幽灵 0.5~0.6（不遮挡目标）。
                var r15 = PageTiles(ActivePage)
                    .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                    .Where(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0 && x.Slot >= 0)
                    .ToList();
                if (r15.Count >= 2)
                {
                    var r15Drag = r15[0];
                    var r15Target = r15[1];
                    _dragging = true;
                    _pressEntry = r15Drag.Current!;
                    _pressTile = r15Drag.Tile as Border;
                    _dragSpeed = 30;
                    _hoverTile = r15Target.Tile as Border;
                    _hoverSlotIndex = r15Target.Slot;
                    _hoverZone = DropZone.Center;
                    // v2.3.0：心跳 ①「候选转正」会拿上一轮遗留的 _hoverCandidateTile 覆盖 _hoverTile/_hoverZone，
                    // 采样窗口 200ms 里必然被覆盖一次（本机必现 zone 从 Center 变 Left）。手动摆状态前先清候选。
                    _hoverCandidateSlot = -1;
                    _hoverCandidateTile = null;
                    _hoverCenterRoot = IconCenterRoot(r15Target.Tile);
                    MoveGhost(new System.Windows.Point(
                        Root.ActualWidth * 0.5, Root.ActualHeight * 0.9));   // 先摆好幽灵，别让它停在 0,0

                    // ① 悬停期（未锁定）：幽灵 0.55 档
                    // 采样必须是同步的：自检没有真实鼠标，手摆的 _hoverTile 会被 40ms 心跳按
                    // 光标真实位置清掉（→ 幽灵回到 1.0/0.95），等 200ms 再读就是掷骰子。
                    // 用 reduceMotion 让 RefreshGhostLook 立刻落到目标值，读到的才是最终态。
                    var savedReduceMotion = _reduceMotion;
                    _reduceMotion = true;
                    RefreshGhostLook();
                    var hoverGhostScale = GhostScale.ScaleX;
                    var hoverGhostOpacity = Ghost.Opacity;
                    _reduceMotion = savedReduceMotion;

                    // 心跳可能已把悬停清掉，展示预览前再摆一次
                    _hoverTile = r15Target.Tile as Border;
                    _hoverSlotIndex = r15Target.Slot;
                    _hoverZone = DropZone.Center;
                    var g15 = $"诊断 hoverTile={_hoverTile is not null} zone={_hoverZone} "
                        + $"cand={_hoverCandidateSlot} dragging={_dragging} locked={_mergePreviewTarget is not null}";

                    ShowMergePreview(r15Target.Tile, r15Target.Current!);
                    await Task.Delay(220);              // 90ms 皮肤淡入 + 120ms 归位

                    var skin = FindTagged(r15Target.Tile, "merge-skin");
                    var inTile = skin is not null;                       // 长在图块里 = 不是浮层
                    var noOverlay = FindName("MergePreview") is null;    // 旧浮层节点已从 XAML 删除
                    // 双图标 + **顺序**：要与落库后 Members={target,dragged} 一致（A=目标、B=被拖），
                    // 否则松手那一帧两枚 mini 图标会互换（v2.2.1 实测踩到过）
                    var skinA = FindTagged(skin, "merge-skin-a") as System.Windows.Controls.Image;
                    var skinB = FindTagged(skin, "merge-skin-b") as System.Windows.Controls.Image;
                    var iconOk = skinA?.Source is not null && skinB?.Source is not null
                                 && ReferenceEquals(skinA.Source, r15Target.Current!.Icon)
                                 && ReferenceEquals(skinB.Source, r15Drag.Current!.Icon);
                    // 容器尺寸：皮肤里那颗毛玻璃 Border 就是"文件夹外观"，按 IconSize 定死
                    var skinBorder = FindTagged(skin, "merge-skin") is null
                        ? null : FindVisualChild<System.Windows.Controls.Border>(skin!);
                    var borderOk = skinBorder is not null
                                   && Math.Abs(skinBorder.Width - IconSize) < 0.5
                                   && Math.Abs(skinBorder.Height - IconSize) < 0.5
                                   && skinBorder.Width <= CellW + 0.5;
                    // ② 锁定期：幽灵缩进这一格
                    await Task.Delay(200);
                    var lockedGhostScale = GhostScale.ScaleX;
                    var lockedGhostOpacity = Ghost.Opacity;
                    var appHidden = FindTagged(r15Target.Tile, "app-panel") is { Opacity: < 0.05 };

                    if (skin is not null) { skin.BeginAnimation(OpacityProperty, null); skin.Opacity = 1; }
                    CaptureSelfTest("merge-skin");

                    HideMergePreview();
                    _dragging = false;
                    _pressEntry = null;
                    _pressTile = null;
                    _hoverTile = null;
                    _hoverSlotIndex = -1;
                    _hoverCenterRoot = null;
                    _dragSpeed = 0;
                    ResetShiftsOnPage();

                    var pass15 = inTile && noOverlay && iconOk && borderOk && appHidden
                                 && hoverGhostScale is >= 0.5 and <= 0.6 && hoverGhostOpacity is >= 0.8 and <= 0.9
                                 && lockedGhostScale <= 0.2 && lockedGhostOpacity <= 0.05;
                    LogLaunch($"[v204test] R15 预览形态（规则 7）：皮肤在图块内={inTile} 旧浮层已删={noOverlay}"
                        + $" 双图标={iconOk} 容器={skinBorder?.Width:0.#}×{skinBorder?.Height:0.#}（图标 {IconSize:0.#}）={borderOk}"
                        + $" 应用面板隐去={appHidden}；悬停幽灵={hoverGhostScale:0.00}/透明 {hoverGhostOpacity:0.00}"
                        + $"（预期 0.55/0.85），锁定幽灵={lockedGhostScale:0.00}/透明 {lockedGhostOpacity:0.00}（预期 ≤0.20/0）"
                        + $"；{g15}"
                        + $" → {(pass15 ? "PASS" : "FAIL（还是浮层/尺寸超槽位/幽灵遮挡目标/锁定没缩进去）")}");
                }
                else
                {
                    LogLaunch("[v204test] R15 SKIP：当前页普通图标不足 2 个");
                }
                // R16（v2.2.2 / 方案 v1.2 规则 8，验收 V11）：文件夹 mini 图标**顶对齐**。
                // 判据：①合并预览皮肤的 mini 网格 VerticalAlignment=Top、高度 = 单元格边长（2 个成员 = 半格）；
                //       ②网格上边距 == 左右留白（5px，视觉上"贴上不放中"）；③真实文件夹图块同样顶对齐；
                //       ④转换器公式 (icon − 10) / 2 正确（防止绑定写错成整格高）。
                {
                    var r16 = PageTiles(ActivePage)
                        .Select(x => (Slot: _slots.IndexOf(x.Slot.Current!), x.Slot.Current, x.Tile))
                        .Where(x => x.Current is { Kind: not ("folder" or "hole") } && x.Tile.ActualWidth > 0 && x.Slot >= 0)
                        .ToList();
                    var cellH = MiniGridHeightConverter.Height(1, 2, IconSize);
                    var formulaOk = !double.IsNaN(cellH) && Math.Abs(cellH - (IconSize - MiniGridHeightConverter.Pad * 2) / 2) < 0.01;

                    var skinTop = false;
                    var skinH = double.NaN;
                    var skinPad = double.NaN;
                    if (r16.Count >= 2)
                    {
                        var t = r16[1].Tile;
                        _dragging = true;
                        _pressEntry = r16[0].Current!;
                        _pressTile = r16[0].Tile as Border;
                        _dragSpeed = 20;
                        _hoverTile = t as Border;
                        _hoverSlotIndex = r16[1].Slot;
                        _hoverZone = DropZone.Center;
                        _hoverCandidateSlot = -1;      // 同 R15：别被心跳的候选转正覆盖
                        _hoverCandidateTile = null;
                        ShowMergePreview(t, r16[1].Current!);
                        await Task.Delay(200);

                        var grid = FindTagged(t, "merge-skin-grid") as System.Windows.Controls.Primitives.UniformGrid;
                        var box = FindTagged(t, "merge-skin-box") as Border;
                        if (grid is not null)
                        {
                            skinTop = grid.VerticalAlignment == VerticalAlignment.Top;
                            skinH = grid.ActualHeight;
                            if (box is not null)
                                skinPad = grid.TranslatePoint(new System.Windows.Point(0, 0), box).Y;
                        }
                        var skin = FindTagged(t, "merge-skin");
                        if (skin is not null) { skin.BeginAnimation(OpacityProperty, null); skin.Opacity = 1; }
                        CaptureSelfTest("merge-skin-top");
                        HideMergePreview();
                        _dragging = false;
                        _pressEntry = null;
                        _pressTile = null;
                        _hoverTile = null;
                        _hoverSlotIndex = -1;
                        ResetShiftsOnPage();
                    }
                    var skinOk = skinTop
                                 && Math.Abs(skinH - cellH) < 1.5
                                 && Math.Abs(skinPad - MiniGridHeightConverter.Pad) < 1.5;

                    // ② 真实文件夹图块：同一套顶对齐（成员数任意，高度 = rows × 单元格）
                    var realInfo = "SKIP（本页无文件夹）";
                    var realOk = true;
                    var folderTile16 = PageTiles(ActivePage)
                        .Select(x => (x.Slot.Current, x.Tile))
                        .FirstOrDefault(x => x.Current is { Kind: "folder" } && x.Tile?.ActualWidth > 0);
                    if (folderTile16.Tile is not null && folderTile16.Current is not null)
                    {
                        var fp = FindTagged(folderTile16.Tile, "folder-preview");
                        var g = fp is null ? null : FindVisualChild<System.Windows.Controls.Primitives.UniformGrid>(fp);
                        var rows = folderTile16.Current.PreviewRows;
                        var cols = folderTile16.Current.PreviewCols;
                        var want = MiniGridHeightConverter.Height(rows, cols, IconSize);
                        var okTop = g?.VerticalAlignment == VerticalAlignment.Top;
                        var okH = g is not null && (double.IsNaN(want) || Math.Abs(g.ActualHeight - want) < 1.5);
                        realOk = g is not null && okTop && okH;
                        realInfo = $"{folderTile16.Current.Name} {rows}×{cols} 高={g?.ActualHeight:0.#}（预期 {want:0.#}）顶对齐={okTop}";
                    }

                    var pass16 = formulaOk && skinOk && realOk;
                    LogLaunch($"[v204test] R16 mini 顶对齐（规则 8）：公式 {cellH:0.#}（预期 {(IconSize - 10) / 2:0.#}）={formulaOk}；"
                        + $"合并皮肤 顶对齐={skinTop}/高={skinH:0.#}/上边距={skinPad:0.#}（预期 {MiniGridHeightConverter.Pad}）={skinOk}；"
                        + $"真实文件夹 {realInfo} → {(pass16 ? "PASS" : "FAIL（mini 网格还垂直居中/高度不对）")}");
                }

                // R17（v2.3.0 / 方案《文件夹打开样式优化》v1.0，验收 F1~F5 + F8）：
                // ① 卡片外不再整页压暗（F1，像素级）；② FolderScrim 节点已删；③ 标题在卡片**外**上方 16px、
                // 与卡片同轴居中、14px（F3）；④ 宽 = 列数 × 格宽 + 内边距、高 = 行数 × 图块高 + 行间距（F4/F5）；
                // ⑤ 成员列数 = 主网格列数（F5/F8）；⑥ 卡片本体仍垂直居中；⑦ 圆角 24。
                {
                    var f17 = PageTiles(ActivePage)
                        .Select(x => (x.Slot.Current, x.Tile))
                        .FirstOrDefault(x => x.Current is { Kind: "folder" } && x.Tile is { ActualWidth: > 0 });
                    if (f17.Current is null || f17.Tile is null)
                    {
                        LogLaunch("[v204test] R17 文件夹展开样式：SKIP（本页无文件夹）");
                    }
                    else
                    {
                        // 两块纯背景区域（列宽 180 → 左右留白各 90，所以 x<80 一定是空背景）
                        var edgeX = (int)Math.Round(ActualWidth) - 80;
                        var b1 = RootRegionLuma(0, 100, 80, 120);
                        var b2 = RootRegionLuma(edgeX, 100, 80, 120);

                        OpenFolder(f17.Current, f17.Tile);
                        await Task.Delay(620);   // 展开动画 + 标题淡入（220 + 60 + 160）

                        var a1 = RootRegionLuma(0, 100, 80, 120);
                        var a2 = RootRegionLuma(edgeX, 100, 80, 120);
                        var noDim = Math.Abs(a1 - b1) < 2.0 && Math.Abs(a2 - b2) < 2.0;

                        var noScrim = FindName("FolderScrim") is null;
                        var titleOutside = !IsDescendantOf(FolderTitle, FolderCard);

                        var titleBottom = FolderTitle.TranslatePoint(
                            new System.Windows.Point(0, FolderTitle.ActualHeight), Root).Y;
                        var cardTopLeft = FolderCard.TranslatePoint(new System.Windows.Point(0, 0), Root);
                        var titleCx = FolderTitle.TranslatePoint(
                            new System.Windows.Point(FolderTitle.ActualWidth / 2, 0), Root).X;
                        var cardCx = cardTopLeft.X + FolderCard.ActualWidth / 2;
                        var titleGapOk = Math.Abs(cardTopLeft.Y - titleBottom - FolderTitleGap) < 2.0;
                        var titleCentered = Math.Abs(titleCx - cardCx) < 2.0;

                        // v2.3.1（方案 v1.1 / 改造 1 口径修正）：展开时主网格 + 搜索框 + 圆点必须整体淡出
                        var chromeOut = PageHost.Opacity < 0.02 && ChromeDock.Opacity < 0.02 && SearchBox.Opacity < 0.02;
                        var chromeNoHit = !PageHost.IsHitTestVisible && !SearchBox.IsHitTestVisible;

                        var cols = Math.Max(1, _cols);
                        var rows = Math.Max(1, (int)Math.Ceiling(f17.Current.MemberCount / (double)cols));
                        var frame = (CardPad + CardFrame) * 2;
                        // v2.3.1：每格 = 图块 + 四周留白（左右 8 / 上下 14）
                        var cellW = TileW + MemberGapX * 2;
                        var cellH = TileH + MemberGapY * 2;
                        var wantW = Math.Round(cols * cellW + frame);
                        var wantH = Math.Round(Math.Min(rows * cellH + frame, ActualHeight * CardMaxHeightRatio));
                        var sizeOk = Math.Abs(FolderCard.ActualWidth - wantW) < 2.0
                                     && Math.Abs(FolderCard.ActualHeight - wantH) < 2.0
                                     && FolderCard.ActualHeight <= Math.Round(ActualHeight * CardMaxHeightRatio) + 0.5;

                        var ug = FindVisualChild<System.Windows.Controls.Primitives.UniformGrid>(FolderMembers);
                        var colsOk = ug is not null && ug.Columns == cols;

                        var cardCenterY = cardTopLeft.Y + FolderCard.ActualHeight / 2;
                        var centeredOk = Math.Abs(cardCenterY - ActualHeight / 2) < 3.0;

                        // v1.1：标题 17px / 白 90%（#E6）
                        var titleAlpha = (FolderTitle.Foreground as SolidColorBrush)?.Color.A ?? 0;
                        var typeOk = Math.Abs(FolderTitle.FontSize - FolderTitleFontSize) < 0.1
                                     && Math.Abs(FolderCard.CornerRadius.TopLeft - 24) < 0.1
                                     && titleAlpha >= 0xE0;

                        // ⑤ 成员留白：图块到卡片内沿的间距 = CardPad + CardFrame + 留白；同排相邻图块间距 = 图块宽 + 2×留白
                        var memberTiles = FolderMemberTiles().ToList();
                        var gapInfo = "成员不足 1 个";
                        var gapOk = true;
                        double gapLeft = double.NaN, gapTop = double.NaN, stepX = double.NaN, stepY = double.NaN;
                        if (memberTiles.Count >= 1)
                        {
                            var t0 = memberTiles[0];
                            var p0 = t0.TranslatePoint(new System.Windows.Point(0, 0), FolderCard);
                            gapLeft = p0.X - (CardPad + CardFrame);
                            gapTop = p0.Y - (CardPad + CardFrame);
                            gapOk = Math.Abs(gapLeft - MemberGapX) < 2.0 && Math.Abs(gapTop - MemberGapY) < 2.0;
                            if (memberTiles.Count >= 2)
                            {
                                var p1 = memberTiles[1].TranslatePoint(new System.Windows.Point(0, 0), FolderCard);
                                stepX = p1.X - p0.X;
                                stepY = p1.Y - p0.Y;
                                // 同一行（y 相同）→ 横向步进；换行（x 回到起点）→ 纵向步进
                                var sameRow = Math.Abs(stepY) < 1;
                                gapOk = gapOk && (sameRow
                                    ? Math.Abs(stepX - cellW) < 2.0
                                    : Math.Abs(stepY - cellH) < 2.0);
                            }
                            gapInfo = $"左 {gapLeft:0.#}（预期 {MemberGapX}）/上 {gapTop:0.#}（预期 {MemberGapY}）"
                                      + (memberTiles.Count >= 2 ? $"/相邻步进 {stepX:0.#}×{stepY:0.#}" : "");
                        }

                        // ② 玻璃层：背后壁纸的原位裁切（BackdropShot 收起时允许没有）
                        var glassBrush = FolderGlass.Background as VisualBrush;
                        var wantGlass = BackdropShot.Visibility == Visibility.Visible && BackdropShot.Source is not null;
                        var glassVisible = FolderGlass.Visibility == Visibility.Visible;
                        var vb = glassBrush?.Viewbox ?? Rect.Empty;
                        var glassOk = !wantGlass
                            ? !glassVisible    // 无壁纸档 → 玻璃层不该出现（退回半透明色层）
                            : glassVisible
                              && Math.Abs(vb.X - cardTopLeft.X) < 3 && Math.Abs(vb.Y - cardTopLeft.Y) < 3
                              && Math.Abs(vb.Width - FolderCard.ActualWidth) < 3
                              && Math.Abs(vb.Height - FolderCard.ActualHeight) < 3;
                        // 色层透明度跟着背景亮度走：有壁纸时 **基准档** 55%~86%（透出壁纸但仍压得住白字），
                        // 没壁纸时退回 76% 兜底值 —— 两头都算"玻璃"，但不能是实心板（<0xE0）。
                        //
                        // 断言必须卡"基准档"（中间那道 stop），不能卡"最淡那一段"：
                        // 三段渐变是 基准+14 / 基准 / 基准−12（顶亮下暗的受光），最淡段恒等于 基准−12。
                        // v2.6.0 起背景固定取壁纸（方案 L-03），壁纸偏暗时基准会落到 55% 下限 0x8C，
                        // 此时最淡段必然是 0x80 —— 拿 0x8C 去卡最淡段，等于要求基准 ≥ 68%，把下限逻辑判死。
                        var tintStops = (FolderTint.Background as LinearGradientBrush)?.GradientStops;
                        var tintBase = tintStops is { Count: 3 } ? tintStops[1].Color.A : -1;
                        var tintMin = tintStops is null ? 255 : tintStops.Min(g => g.Color.A);
                        var tintMax = tintStops is null ? 0 : tintStops.Max(g => g.Color.A);
                        var tintOk = wantGlass
                            ? tintBase is >= 0x8C and <= 0xDD
                              && tintMax == Math.Min(255, tintBase + 14)
                              && tintMin == Math.Max(0, tintBase - 12)
                            : Math.Abs(tintBase - CardTintAlpha) < 3;

                        // 无整页压暗（卡片外区域像素亮度）
                        CaptureSelfTest("folder-card-v231");
                        var pass17 = noDim && noScrim && titleOutside && titleGapOk && titleCentered
                                     && sizeOk && colsOk && centeredOk && typeOk
                                     && chromeOut && chromeNoHit && gapOk && glassOk && tintOk;
                        LogLaunch($"[v204test] R17 文件夹展开样式（v1.1）：卡片外亮度 左={b1:0.0}→{a1:0.0}/右={b2:0.0}→{a2:0.0}"
                            + $"（无整页压暗={noDim}）；遮罩节点已删={noScrim}；"
                            + $"主网格淡出={chromeOut}/不吃点击={chromeNoHit}；"
                            + $"标题 在卡片外={titleOutside}/间距={cardTopLeft.Y - titleBottom:0.#}（预期 {FolderTitleGap}）/"
                            + $"偏移卡片中心={Math.Abs(titleCx - cardCx):0.#}/{FolderTitle.FontSize:0}px/白 {titleAlpha:X2}；"
                            + $"尺寸 {FolderCard.ActualWidth:0}×{FolderCard.ActualHeight:0}"
                            + $"（预期 {wantW:0}×{wantH:0}，{cols} 列 × {rows} 行 成员 {f17.Current.MemberCount}）={sizeOk}；"
                            + $"成员列数={ug?.Columns}（预期 {cols}）={colsOk}；卡片中心 y={cardCenterY:0.#}"
                            + $"（窗口中心 {ActualHeight / 2:0.#}）={centeredOk}；圆角/字号={typeOk}；"
                            + $"成员留白 {gapInfo}={gapOk}；"
                            + $"玻璃层 可用={wantGlass}({BackdropShot.Visibility}/{BackdropShot.Source is not null}) 可见={glassVisible}"
                            + $"/裁切=({vb.X:0},{vb.Y:0},{vb.Width:0}×{vb.Height:0}) 卡片=({cardTopLeft.X:0},{cardTopLeft.Y:0})/{glassOk}/"
                            + $"色层 α 基准={(tintBase < 0 ? "无" : tintBase.ToString("X2"))}"
                            + $"（{tintMin:X2}~{tintMax:X2}，基准 {0x8C:X2}~{0xDD:X2}）={tintOk}"
                            + $" → {(pass17 ? "PASS" : "FAIL")}");

                        CloseFolder();
                        await Task.Delay(320);
                        var chromeBack = PageHost.Opacity > 0.98 && ChromeDock.Opacity > 0.98
                                         && SearchBox.Opacity > 0.98 && PageHost.IsHitTestVisible;
                        if (!chromeBack)
                            LogLaunch($"[v204test] R17 关闭后主网格未复原：PageHost={PageHost.Opacity:0.00} "
                                + $"圆点={ChromeDock.Opacity:0.00} 搜索框={SearchBox.Opacity:0.00} → FAIL");
                        else
                            LogLaunch("[v204test] R17 关闭后主网格复原：三项 opacity=1.00、可点击 → PASS");
                    }
                }

                // R18（v2.3.1 / 方案 v1.1 §二.5 "成员间距加大"）：两行成员的行间距。
                // 判据：把成员临时铺成 8 个（7 列 → 2 行），卡片高 = 2 × 成员格高 + 内边距，
                //       第 1 行到第 2 行图块的纵向步进 = 图块高 + 2×留白（=153），横向步进 = 图块宽 + 2×留白。
                {
                    var f18 = PageTiles(ActivePage)
                        .Select(x => (x.Slot.Current, x.Tile))
                        .FirstOrDefault(x => x.Current is { Kind: "folder", Members.Count: > 0 } && x.Tile is { ActualWidth: > 0 });
                    if (f18.Current?.Members is null)
                    {
                        LogLaunch("[v204test] R18 两行成员行距：SKIP（本页无文件夹）");
                    }
                    else
                    {
                        OpenFolder(f18.Current, f18.Tile);
                        await Task.Delay(480);

                        var backup = FolderMembers.ItemsSource;
                        var seed = f18.Current.Members.ToList();
                        var many = new List<AppEntry>();
                        for (var i = 0; i < 8; i++)
                        {
                            // 必须是**不同对象**：ItemContainerGenerator.ContainerFromItem 按引用查容器，
                            // 同一对象放 8 次只会拿到同一个容器（第一版就是这么踩的：步进算出 -176）
                            var src = seed[i % seed.Count];
                            many.Add(new AppEntry
                            {
                                Kind = src.Kind,
                                Target = src.Target + "#dup" + i,
                                Icon = src.Icon,
                                Name = src.Name
                            });
                        }
                        FolderMembers.ItemsSource = many;
                        FitFolderCardForCount(8, "自检-8成员");
                        FolderMembers.UpdateLayout();
                        await Task.Delay(140);

                        var tiles18 = FolderMemberTiles().ToList();
                        var wantH = Math.Round(2 * (TileH + MemberGapY * 2) + (CardPad + CardFrame) * 2);
                        var stepYwant = TileH + MemberGapY * 2;
                        var stepXwant = TileW + MemberGapX * 2;
                        var stepX = double.NaN;
                        var stepY = double.NaN;
                        if (tiles18.Count >= 8)
                        {
                            var p0 = tiles18[0].TranslatePoint(new System.Windows.Point(0, 0), FolderCard);
                            var p1 = tiles18[1].TranslatePoint(new System.Windows.Point(0, 0), FolderCard);
                            var p7 = tiles18[7].TranslatePoint(new System.Windows.Point(0, 0), FolderCard);
                            stepX = p1.X - p0.X;     // 同一行相邻两格
                            stepY = p7.Y - p0.Y;     // 第 7 个是第二行第一格（7 列）
                        }
                        var rowsOk = Math.Abs(FolderCard.ActualHeight - wantH) < 2
                                     && tiles18.Count >= 8
                                     && Math.Abs(stepY - stepYwant) < 2
                                     && Math.Abs(stepX - stepXwant) < 2;
                        var rowGap = stepY - TileH;
                        try { CaptureSelfTest("folder-2rows"); } catch { }   // 人工验收：两行成员的行间留白
                        LogLaunch($"[v204test] R18 两行成员行距：8 项 / 7 列 → 卡片高 {FolderCard.ActualHeight:0}"
                            + $"（预期 {wantH:0}）；第 1→2 行步进 ({stepX:0.#},{stepY:0.#})"
                            + $"（预期 ({stepXwant:0.#},{stepYwant:0.#})），行间净距 {rowGap:0.#}（方案要求 ≥24）"
                            + $" → {(rowsOk ? "PASS" : "FAIL")}");

                        FolderMembers.ItemsSource = backup;
                        FitFolderCard(f18.Current);
                        CloseFolder();
                        await Task.Delay(320);
                    }
                }
                // R19（v2.3.2 / BUG-122，TAPD 1145429151001000008）：连续 3 次跨页拖拽落库。
                // 判据三段都要成立：① 内存里三次都落在第 2 页；② 落盘 layout.json 里索引也在第 2 页；
                // ③ 按保存表还原（等价重启）后仍在第 2 页、页数不变。
                // 用户看到的失败是"日志写着插入第 2 页，落盘却全回第 1 页"，所以必须把落盘和还原都算进来。
                {
                    var snapSlots19 = new List<AppEntry>(_slots);
                    var snapAll19 = new List<AppEntry>(_all);
                    var snapLayout19 = LayoutStore.LoadLayout();
                    var pageSize19 = Math.Max(1, _cols * _rows);
                    var pool19 = _slots.Where(s => s.Kind != "hole").ToList();
                    // 页容量随设置里的行列变化（7×4=28、7×3=21…），落点必须按"页内相对格位"给，
                    // 否则固定写 21/23/25 在大页面上没问题、在小页面上会溢出到第 3 页（v2.5.0 踩到过）。
                    var cells19 = new[] { 3, 5, 7 }.Where(c => c < pageSize19).ToArray();
                    if (pool19.Count < pageSize19 + 8 || pageSize19 < 12 || cells19.Length < 3)
                    {
                        LogLaunch($"[v204test] R19 连续跨页落库：SKIP（条目不足 {pool19.Count} < {pageSize19 + 8}）");
                    }
                    else
                    {
                        try
                        {
                            // 造场景：第 1 页排满 + 第 2 页 8 条（其余空位），2 页结构
                            var test19 = new List<AppEntry>(pool19.Take(pageSize19));
                            test19.AddRange(pool19.Skip(pageSize19).Take(8));
                            while (test19.Count < pageSize19 * 2) test19.Add(CreateHole());
                            _slots = test19;
                            _all = test19.Where(x => x.Kind != "hole").ToList();
                            _currentPage = 1;
                            UpdateLayout();

                            // 被搬的 3 项：优先混一个文件夹 —— BUG-122 的实际现场是「folder:社交软件 / folder:音乐」
                            // 这类文件夹键跟应用一起跨页，同名文件夹撞键（BUG-128）会在这里暴露。
                            var movers19 = new List<AppEntry>();
                            var folder19 = _slots.Take(pageSize19)
                                .FirstOrDefault(s => s.Kind == "folder" && s.Members is { Count: > 0 });
                            if (folder19 is not null) movers19.Add(folder19);
                            foreach (var s in _slots.Take(pageSize19))
                            {
                                if (movers19.Count >= 3) break;
                                if (s.Kind == "hole" || movers19.Contains(s)) continue;
                                movers19.Add(s);
                            }
                            var landed19 = new List<int>();
                            for (var i = 0; i < movers19.Count; i++)
                            {
                                PlaceEntryAt(movers19[i], pageSize19 + cells19[i], fromSlots: true);
                                var at = _slots.IndexOf(movers19[i]);
                                landed19.Add(at < 0 ? -1 : at / pageSize19);
                            }
                            var pagesInMemory19 = (int)Math.Ceiling(_slots.Count / (double)pageSize19);
                            SaveFoldersFromGrid();
                            var saved19 = LayoutStore.LoadLayout();
                            var savedPages19 = movers19.Select(m =>
                            {
                                var idx = saved19.IndexOf(KeyOf(m));
                                return idx < 0 ? -1 : idx / pageSize19;
                            }).ToList();
                            RestoreSlotsFromSaved(); // 等价"重启后按保存表还原"
                            var restoredPages19 = movers19.Select(m =>
                            {
                                var idx = _slots.IndexOf(m);
                                return idx < 0 ? -1 : idx / pageSize19;
                            }).ToList();
                            var pagesAfter19 = (int)Math.Ceiling(_slots.Count / (double)pageSize19);
                            var ok19 = movers19.Count == 3
                                       && landed19.All(p => p == 1)
                                       && savedPages19.All(p => p == 1)
                                       && restoredPages19.All(p => p == 1)
                                       && pagesAfter19 == pagesInMemory19;
                            LogLaunch($"[v204test] R19 连续跨页落库：{movers19.Count} 次 → 内存页号 [{string.Join(",", landed19)}]"
                                + $"、落盘 [{string.Join(",", savedPages19)}]、重启还原 [{string.Join(",", restoredPages19)}]"
                                + $"，页数 落库 {pagesInMemory19} → 还原 {pagesAfter19}"
                                + $" → {(ok19 ? "PASS" : "FAIL")}");
                        }
                        finally
                        {
                            _slots = snapSlots19;
                            _all = snapAll19;
                            LayoutStore.SaveLayout(snapLayout19);
                            _currentPage = 0;
                            RefreshAfterStructureChange();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogLaunch($"!! [v204test] 异常：{ex.GetType().Name} {ex.Message}");
            }
            finally
            {
                _testFreezeMouse = false;
                // 复原：格位 / 条目 / 页 / layout.json 原文
                _slots = new List<AppEntry>(savedSlots);
                _all = new List<AppEntry>(savedAll);
                _currentPage = Math.Min(savedPage, Math.Max(0, savedSlots.Count / Math.Max(1, pageSize)));
                LayoutStore.SaveLayout(savedLayout);
                RefreshAfterStructureChange();
                LogLaunch($"[v204test] 已复原：{_pageCount} 页 {DeckSignature()}");
            }
        }));
    }

    /// <summary>把当前页所有图块的让位位移清零（含在跑的弹簧），自检前后收干净</summary>
    private void ResetShiftsOnPage()
    {
        var page = ActivePage;
        if (page is null) return;
        foreach (var (_, tile) in PageTiles(page).ToList())
        {
            StopSpring(tile);
            var v = VisualOf(tile);
            v.Shift.BeginAnimation(TranslateTransform.XProperty, null);
            v.Shift.BeginAnimation(TranslateTransform.YProperty, null);
            v.Shift.X = 0;
            v.Shift.Y = 0;
        }
    }

    /// <summary>当前页图块里最大的让位位移（绝对值合计），用来判断"落库这一刻有没有起动画"</summary>
    /// <summary>Root 上一块区域的**平均亮度**（0~255）。先铺一层 #808080 灰再渲染 Root：
    /// 窗口是真透明分层，不铺底时空白区域全是 alpha=0（亮度恒为 0），压暗层加了也看不出来。</summary>
    private double RootRegionLuma(int x, int y, int w, int h)
    {
        try
        {
            Root.UpdateLayout();
            var fullW = Math.Max(1, (int)Math.Round(Root.ActualWidth));
            var fullH = Math.Max(1, (int)Math.Round(Root.ActualHeight));
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(
                fullW, fullH, 96, 96, PixelFormats.Pbgra32);
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen())
                dc.DrawRectangle(new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x80, 0x80, 0x80)), null,
                    new System.Windows.Rect(0, 0, fullW, fullH));
            rtb.Render(bg);
            rtb.Render(Root);

            var stride = fullW * 4;
            var buf = new byte[stride * fullH];
            rtb.CopyPixels(buf, stride, 0);
            double sum = 0;
            var n = 0;
            for (var yy = Math.Max(0, y); yy < Math.Min(fullH, y + h); yy++)
            {
                for (var xx = Math.Max(0, x); xx < Math.Min(fullW, x + w); xx++)
                {
                    var i = yy * stride + xx * 4;
                    sum += (buf[i] * 0.0722 + buf[i + 1] * 0.7152 + buf[i + 2] * 0.2126);
                    n++;
                }
            }
            return n == 0 ? 0 : sum / n;
        }
        catch (Exception ex)
        {
            LogLaunch($"!! [v204test] 亮度采样失败：{ex.Message}");
            return -1;
        }
    }

    /// <summary>child 是否是 parent 的（视觉树上的）后代</summary>
    private static bool IsDescendantOf(DependencyObject child, DependencyObject parent)
    {
        var cur = child;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, parent)) return true;
            cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    /// <summary>图块当前的缩放倍数 —— 充能进度就是它（1.0 静止 / 1.02 起手 / 1.06 充满）</summary>
    private double ChargeScaleOf(FrameworkElement? tile)
        => tile is null ? 0 : VisualOf(tile).Scale.ScaleX;

    private double MaxShiftOnPage()
    {
        var page = ActivePage;
        if (page is null) return 0;
        var max = 0.0;
        foreach (var (_, tile) in PageTiles(page).ToList())
            max = Math.Max(max, ShiftMagnitudeOf(tile));
        return max;
    }

    /// <summary>当前页每枚图标的图标中心（PageHost 坐标，含让位位移）——用来验证
    /// "松手后画的位置"与"松手前预览演的位置"完全一致（BUG-121 的闪变判据）</summary>
    private Dictionary<AppEntry, System.Windows.Point> TileIconCenters()
    {
        var map = new Dictionary<AppEntry, System.Windows.Point>();
        var page = ActivePage;
        if (page is null) return map;
        foreach (var (slot, tile) in PageTiles(page).ToList())
        {
            if (slot.Current is not { } e) continue;
            var img = FindVisualChild<System.Windows.Controls.Image>(tile);
            var fe = (FrameworkElement?)img ?? tile;
            if (fe.ActualWidth <= 0 || fe.ActualHeight <= 0) continue;
            map[e] = fe.TranslatePoint(
                new System.Windows.Point(fe.ActualWidth / 2, fe.ActualHeight / 2), PageHost);
        }
        return map;
    }

    /// <summary>当前页的条目序列（剔除空位）——落库结果与让位预览都用它对照顺序</summary>
    private List<AppEntry> PageEntriesOnCurrentPage()
    {
        var size = Math.Max(1, _cols * _rows);
        var start = _currentPage * size;
        var end = Math.Min(_slots.Count, start + size);
        return _slots.Skip(start).Take(end - start).Where(x => x.Kind != "hole").ToList();
    }

    /// <summary>两条条目序列是否逐项相同（按引用比，不看名称）</summary>
    private static bool SequenceEqual(IReadOnlyList<AppEntry> a, IReadOnlyList<AppEntry> b)
    {
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
            if (!ReferenceEquals(a[i], b[i])) return false;
        return true;
    }

    /// <summary>每页条目数，形如 "8/12,10/12,3/12"（判断页结构是否原样还原）</summary>
    private static string PageCounts(IReadOnlyList<AppEntry> slots, int pageSize)
    {
        var parts = new List<string>();
        for (var p = 0; p * pageSize < slots.Count; p++)
        {
            var n = slots.Skip(p * pageSize).Take(pageSize).Count(x => x.Kind != "hole");
            parts.Add($"{n}/{Math.Min(pageSize, slots.Count - p * pageSize)}");
        }
        return string.Join(",", parts);
    }
}
#endif
