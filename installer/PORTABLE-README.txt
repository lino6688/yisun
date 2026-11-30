一瞬 Yisun —— 绿色版使用说明
================================================

版本：__VERSION__
构建：Windows 10/11 x64 · .NET 8（框架依赖）

【怎么用】
1. 把整个文件夹解压到任意位置（不要只拷 exe，同级 dll 都是运行必需的）
2. 双击 Yisun.exe
3. 默认热键唤起全屏网格；托盘图标可打开设置、切换开机自启

【需要 .NET 8 桌面运行时】
本程序基于 .NET 8 构建，体积因此只有十几 MB。
没装运行时时双击会提示缺少 .NET，按提示装一次即可（只需装一次）：
  https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0
选择「.NET Desktop Runtime 8.x」→ Windows x64。

【数据放在哪】
%APPDATA%\Yisun
  layout.json    图标排列（含分页）
  folders.json   文件夹结构
  hidden.json    隐藏清单
  config.json    设置
  cache\         应用图标缓存（可删，会自动重建）
  launch.log     诊断日志（排查问题用）

从旧版 LaunchDeck 升级：首次启动会自动把 %APPDATA%\LaunchDeck 整个搬过来，
旧目录保留不删（想彻底清可以手动删）。

【卸载绿色版】
删掉本文件夹即可。想连配置一起清，再手动删 %APPDATA%\Yisun。
（安装版请在「设置 → 应用」里卸载，会在卸载时询问是否保留配置。）

【和安装版的关系】
绿色版与安装版共用同一个单实例互斥量：同一时间只会运行一个，
后启动的会唤起已在运行的那个，不会出现两个托盘图标。
