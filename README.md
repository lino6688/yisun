<div align="center">

<img src="docs/screenshots/icon-256.png" width="128" alt="一瞬 Yisun">

# 一瞬 Yisun

**一瞬之间，应用已开 —— 按一下热键，所有应用都在眼前。**

A full-screen app grid launcher for Windows, in the spirit of macOS Launchpad.<br/>
Windows 全屏网格启动器：热键唤起、多页翻页、拖拽排序、文件夹、搜索、背景毛玻璃。

[下载 / Download](#下载) · [构建 / Build](#构建) · [使用说明](#使用说明)

</div>

> 前身为 **LaunchDeck**（v2.3.x 及以前）；v2.4.0 起改名为「一瞬 Yisun」，老版本数据首次启动自动迁移，布局不丢。

![主界面](docs/screenshots/main-grid.png)

| 文件夹展开（真毛玻璃 + 主网格淡出） | 双行成员留白 |
|---|---|
| ![](docs/screenshots/folder-open.png) | ![](docs/screenshots/folder-2rows.png) |

设置窗口（卡片行 + Toggle 开关，深色标题栏）：

| 通用 | 外观 |
|---|---|
| ![](docs/screenshots/settings-general.png) | ![](docs/screenshots/settings-appearance.png) |
| **行为** | **赞助** |
| ![](docs/screenshots/settings-behavior.png) | ![](docs/screenshots/settings-sponsor.png) |
| **关于** | **隐藏列表一键恢复** |
| ![](docs/screenshots/settings-about.png) | ![](docs/screenshots/v260-restore-one.png) |

自动适配开 / 关，同值同排布（v2.6.2）：

| 自动适配 | 手动钉行列 |
|---|---|
| ![](docs/screenshots/v262-auto.png) | ![](docs/screenshots/v262-manual.png) |

## 功能

- **热键唤起**：一键铺满全屏，Esc 或点空白收起，不打断当前工作
- **多页网格**：按列数自适应排布，滚轮 / 边缘翻页，末尾空页自动回收；行列滑杆按屏幕自动设上限，设置页实况条显示当前屏幕实际生效的行列与图标尺寸，说了就能做到
- **拖拽整理**：拖到格位松手排序、拖到图块上合并成文件夹、拖到屏幕边缘翻页
- **文件夹**：拖拽合并有「充能」进度反馈；展开后是真毛玻璃卡片（透出背后壁纸），主网格整体淡出
- **搜索**：拼音首字母 / 全拼 / 英文名，输入即筛
- **背景**：桌面快照自模糊（锁屏 / 显示器休眠抓屏全黑时自动退回壁纸模糊），模糊强度三档可调（关闭 / 默认 / 增强），支持动态壁纸（Lively）
- **设置**：卡片式深色界面、改一项立即生效并落盘；应用来源四个开关自由组合、隐藏列表行内一键恢复；关于页可手动检查更新（只在点击时访问 GitHub），赞助页静置收款码、不弹窗
- **轻**：框架依赖发布约 6 MB，常驻内存低；无后台网络请求、无遥测（检查更新仅在手动点击时访问 GitHub 取版本号）

## 构建

需要 .NET 8 SDK（Windows 10 1809+ / Windows 11）。

```bash
cd wpf/LaunchDeck.App
dotnet build -c Debug     # 编译
dotnet run                # 启动
```

一键出发布物（绿色 zip + 安装包；安装包需 [Inno Setup 6](https://jrsoftware.org/isdl.php)）：

```powershell
powershell -ExecutionPolicy Bypass -File tools\build-release.ps1
# → dist\Yisun-Portable-v2.6.2.zip
# → dist\Yisun-Setup-v2.6.2.exe
```

图标重新生成（改设计才需要）：`python tools/make-icon.py`，输出 `Assets/app.ico`（16/24/32/48/64/128/256 七个尺寸，≤24px 自动切简化版）。

## 使用说明

| 操作 | 效果 |
|---|---|
| 热键（默认见设置页） | 唤起 / 收起全屏网格 |
| 点击空白 / `Esc` | 收起 |
| 拖图块到另一个图块 | 停留约 0.6s 合并成文件夹 |
| 拖到屏幕左右边缘 | 翻页（停留约 0.4s） |
| 拖出卡片 / 解散文件夹 | 成员按原格位回到网格，页边界不动 |
| 右键图块 | 打开 / 隐藏 / 重命名（文件夹） |
| 设置页 | 热键、翻页方式、背景档位、文件夹网格、隐藏清单、开机自启 |

数据目录：`%APPDATA%\Yisun`（`layout.json` 排列、`folders.json` 文件夹、`hidden.json` 隐藏清单、`config.json` 设置、`cache\` 图标缓存、`launch.log` 诊断日志）。

## 目录

| 路径 | 说明 |
|---|---|
| `wpf/LaunchDeck.App/` | 主线工程（WPF / .NET 8）。**命名空间仍为 `LaunchDeck`**，只改了程序集名，避免 7000 行 using 大搬迁 |
| `wpf/LaunchDeck.App/Services/AppPaths.cs` | 数据目录唯一来源 + 老版本一次性迁移 |
| `wpf/LaunchDeck.App/MainWindow.xaml.cs` | 主窗口：拖拽落点、悬停意图、合并预览、文件夹 |
| `wpf/LaunchDeck.App/MainWindow.Spring.cs` | 让位弹簧、FLIP 补位动效、翻页位移 |
| `wpf/LaunchDeck.App/MainWindow.V204Test.cs` | 自检 `--v204test`（R1~R19） |
| `wpf/LaunchDeck.App/App.MigrateTest.cs` | 迁移自检 `--migratetest`（N1/N2/N2b/N3） |
| `installer/` | Inno Setup 脚本 + 简体中文语言包 + 绿色版说明模板 |
| `tools/build-release.ps1` | 一键发版（publish → zip → Setup） |
| `tools/make-icon.py` | 图标生成（squircle + 3×3 糖果块 + 中央闪电） |
| `docs/screenshots/` | README 截图 |

> 版本台账、缺陷跟踪等内部过程资料不随开源仓库发布；问题反馈请用 [Issues](https://github.com/waynewu56-spec/yisun/issues) 或邮箱。

## 下载

到 [Releases](https://github.com/waynewu56-spec/yisun/releases/latest) 下载两种格式：

| 文件 | 说明 |
|---|---|
| `Yisun-Setup-vX.Y.Z.exe` | 安装版：向导式安装，可选开机自启，支持卸载（保留个人配置） |
| `Yisun-Portable-vX.Y.Z.zip` | 绿色版：解压即用，不写注册表 |

> 首次运行需要 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)（安装版缺失时会弹窗引导）。

**SmartScreen 提示**：本项目暂未购买代码签名证书，首次运行安装包时 Windows 可能弹出「未知发布者」蓝色警告——点「更多信息 → 仍要运行」即可；介意的话可以从源码自行编译（见上方构建命令），或等 Release 附带的 SHA256 校验核对文件完整性。

## 许可证

[MIT](LICENSE)
