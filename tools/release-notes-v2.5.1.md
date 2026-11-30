一瞬之间，应用已开 —— Windows 全屏应用启动器（仿 macOS Launchpad）。

## 本版重点：检查更新真正打通

v2.5.0 的安装包是在填仓库地址**之前**打的，包里地址还是空串，点「检查更新」只会显示「仓库尚未开放」。本版把地址装进二进制，并把三条路径从代码到界面全部验完。

- 「关于」页：仓库地址可点，「打开仓库」「打开 Issues」由灰色转为可用
- 检查更新：已最新 / 发现新版本（按钮变「前往下载」）/ 网络失败，三种界面态均实测
- 10 秒超时未做特殊处理，就是线上真实阈值（实测 10.0s 返回「超时」）

功能零新增。

## 下载

| 文件 | 说明 | SHA256 |
|---|---|---|
| `Yisun-Setup-v2.5.1.exe` | 安装版：向导式安装、可选开机自启、支持卸载（保留配置） | `3d934243cced517f26c17fff21125490742fff17b1adf5467a1fe7a48ebc813b` |
| `Yisun-Portable-v2.5.1.zip` | 绿色版：解压即用 | `3911109ba4076172dee27bc3a4696ed5fc4a805f70ced9070f62b5b0f92eebd6` |

- 需要 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)（安装版缺失时自动弹窗引导）
- 首次安装如遇 SmartScreen「未知发布者」提示：点「更多信息 → 仍要运行」即可（本项目暂未购买代码签名证书，可用上方 SHA256 核对文件）
- 从 LaunchDeck v2.3.x 升级：首次启动自动迁移旧数据，布局不丢

## 验证（开发侧自检，非目测）

- `--updatetest`：**15 条断言全 PASS** —— 有新版本 / 已最新 / 线上更旧 / 404 / 缺 `tag_name` / 非 JSON / **真实 10 秒超时** / User-Agent / tag 解析 9 例 / **真实请求线上 GitHub**
- `--v204test`：R1~R19 全 PASS，连跑 2 轮 0 FAIL
- 真实鼠标点击「检查更新」三种界面态截图归档在仓库 `tools/v251/`

完整变更见 [README](https://github.com/waynewu56-spec/yisun#readme) 与 `tools/README-v251.txt`。
