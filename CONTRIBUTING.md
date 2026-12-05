# 参与贡献 · Contributing to Yisun

先谢谢你有兴趣参与。一瞬是一个 Windows 全屏应用启动器，用 WPF / .NET 8 写成；
这个仓库的规矩很简单：**能跑、能测、能和文档对得上**。

---

## 一、环境要求

| 项 | 版本 | 说明 |
|---|---|---|
| 操作系统 | Windows 10 **2004（内部版本 19041）** 及以上 / Windows 11 | 目标框架是 `net8.0-windows10.0.19041.0`；更早的 Win10 不支持 |
| .NET SDK | **8.0.x** | <https://dotnet.microsoft.com/download/dotnet/8.0> |
| 编辑器 | Visual Studio 2022（含「.NET 桌面开发」）或 VS Code + C# Dev Kit | 任选；不需要装 WPF 工作负载以外的组件 |
| Inno Setup | 6.x（**只有打安装包时需要**） | <https://jrsoftware.org/isdl.php>；只跑 `dotnet run` 不用装 |

检查环境：

```powershell
dotnet --version      # 应输出 8.0.x
```

---

## 二、从零跑起来（clone → build → run）

```powershell
git clone https://github.com/waynewu56-spec/yisun.git
cd yisun

# 1) 构建（Release 与 CI 同口径：警告即错误）
dotnet build wpf/LaunchDeck.App/LaunchDeck.App.csproj -c Release

# 2) 运行
dotnet run --project wpf/LaunchDeck.App/LaunchDeck.App.csproj

# 3) 跑测试（纯函数契约，不需要桌面会话，CI 上跑的就是这一份）
dotnet test tests/LaunchDeck.Tests/LaunchDeck.Tests.csproj
```

预期：构建 0 警告 0 错误，测试 **34 条全绿**。

> **命名空间提示**：工程目录叫 `LaunchDeck.App`、`RootNamespace` 也是 `LaunchDeck`，但程序集名是 `Yisun`（→ `Yisun.exe`）。
> 这是 v2.4.0 改名的历史遗留：改命名空间要动 7000+ 行 `using`，收益为零。**新代码请沿用 `LaunchDeck.*` 命名空间。**

### 打发布物（可选）

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1
# → dist\Yisun-Portable-v<版本>.zip
# → dist\Yisun-Setup-v<版本>.exe
```

CI 走的是**同一份脚本**（`.github/workflows/build.yml`），所以本地能出包，CI 就不会出不来。

---

## 三、功能自检（需要桌面会话，不能进 CI）

仓库里没有「打开窗口做交互」的自动化测试 —— 这类验证需要真实桌面、真实图标、真实输入。
它们被做成了应用内的自检开关，**只在 Debug 构建里存在**（Release 会把这些参数整组编译掉）：

| 参数 | 覆盖内容 | 结果写在哪 |
|---|---|---|
| `--v204test` | 拖拽落点、翻页、文件夹、跨页落库（20 条） | `%TEMP%\yisun-v204test.log` |
| `--v260test` | 布局上限矩阵、配置迁移、来源过滤（24 条） | `%TEMP%\yisun-v260test.log` |
| `--animetest` | 唤起/收起时长、弹性峰值、错峰预算（11 条） | `%TEMP%\yisun-animetest.log` |
| `--langtest` | 两本语言字典 key / 占位符 / 空值（7 条） | `%TEMP%\yisun-langtest.log` |
| `--memtest=15` | 隐藏态内存、静置增长、唤起劣化（6 条） | `%TEMP%\yisun-memtest.log` |
| `--migratetest` | 老数据目录迁移（9 条，全在临时目录跑） | `%TEMP%\yisun-migratetest.log` |

跑法：

```powershell
dotnet build wpf/LaunchDeck.App/LaunchDeck.App.csproj -c Debug
.\wpf\LaunchDeck.App\bin\Debug\net8.0-windows10.0.19041.0\Yisun.exe --animetest
```

两条经验（踩过坑）：

- **跑 `--memtest` 前把鼠标移出屏幕左下角**（默认热角位置），否则热角会反复唤起，内存采样全是干扰项。
- 正式实例在运行时，带值的自检参数（`--memtest=15`）需要能被单实例逻辑识别为「独立诊断实例」；
  这一点由 `IsSelfTestArg()` 保证，加新参数时**记得把它加进去**。

---

## 四、分支与 PR 规范

```
main                 ← 始终可构建、可发布；受保护，只能通过 PR 合入
 └─ feat/xxx         ← 新功能
 └─ fix/xxx          ← 修缺陷
 └─ docs/xxx         ← 只改文档
```

1. **先开 Issue**（非平凡改动）：说清现象/需求、复现步骤、期望行为。小的拼写/文档修正可以直接提 PR。
2. Fork → 从 `main` 切分支 → 提交 → 向 `main` 提 PR。
3. PR 标题与提交信息用前缀：`feat:` / `fix:` / `refactor:` / `docs:` / `test:` / `chore:`。
4. **CI 必须全绿**（构建 → 测试 → 打包 → 版本一致性校验）才可合并；未通过不要请求 review。
5. 改动涉及界面或交互时，PR 里附**改前/改后截图**；涉及动效时附说明（时长、曲线、峰值）。
6. 一个 PR 只做一件事。顺手重构请在描述里单独说明，并保证不改变行为。

### PR 自检清单（提交前逐条过）

- [ ] `dotnet build -c Release` 0 警告 0 错误（CI 用 `-warnaserror`，警告会直接失败）
- [ ] `dotnet test tests/LaunchDeck.Tests` 全绿
- [ ] 改到界面相关的自检断言时，跑过对应的 `--xxxxtest`
- [ ] **改了 `DesignTokens.cs` / `LayoutSpec.cs` / `LayoutLimits.cs` 的数值 → 同步改 `DESIGN.md`**（代码与文档不一致时以代码为准，但不许放着不管）
- [ ] 改了用户可见文案 → 两本字典 `Resources/Lang.zh.xaml` / `Lang.en.xaml` 都要加，key 保持一致（`tools/gen-lang.py` 会断言）
- [ ] 没有把调试开关、临时打印、`Console.WriteLine` 带进 Release 路径
- [ ] 版本号只在 `LaunchDeck.App.csproj` 的 `<Version>` 里改（发版时由维护者改，PR 不要动）
- [ ] 没有把用户数据目录（`%APPDATA%\Yisun`）、构建产物（`dist/`）、截图临时文件提交进来

---

## 五、几条硬约定

1. **不动用户数据**：任何迁移逻辑必须幂等、必须保留旧数据、必须在临时目录可自检（参考 `--migratetest`）。
2. **不加后台联网**：一瞬唯一的网络请求是用户在「关于」页手动点「检查更新」。新增任何联网行为都需要在 PR 里单独说明理由。
3. **不请求管理员权限**：`app.manifest` 是 `asInvoker`，不要改。需要提权的功能不做。
4. **热路径不分配**：唤起、翻页、拖拽路径上不要 new 大对象、不要挂全屏 `BitmapCache`（会重光栅化整屏）。
5. **调试开关只在 Debug 生效**：新自检参数请放进 `App.xaml.cs` 的 `#if DEBUG` 区块，并在 Release 的 `IsSelfTestArg` 里保持返回 false。

---

## 六、提交信息怎么写

```
feat: 唤起动效加 180ms 淡入与轻弹（A-10~A-12）

- 为什么改：原来整窗瞬间显形，观感生硬
- 改了什么：MainWindow.Motion.cs 新增三段关键帧；ShowGrid 接入
- 怎么验的：--animetest 11/11；肉眼在 1440×960@200% 复核
```

三行足够：**为什么 / 改了什么 / 怎么验的**。出问题时这三行比代码更好用。

---

## 七、行为准则

参与本项目即表示你同意遵守 [CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md)。
安全问题请**不要**开公开 Issue，走 [SECURITY.md](SECURITY.md) 的私密通道。
