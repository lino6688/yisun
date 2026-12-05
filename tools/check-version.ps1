# D-02c（v2.9.1）：版本号一致性校验 —— CI 与本地共用同一份逻辑。
#
# 背景：BUG-133 —— 包名写 2.6.2、exe 属性却是 2.6.1，因为"版本号散在多处 + 先提交后构建"。
# 现在版本只有一处来源（csproj 的 <Version>），这个脚本负责**回读产物**证明三者一致：
#   ① exe 的 FileVersion 必须是 <Version>.0
#   ② exe 的 ProductVersion 必须以 <Version> 开头（后面跟 +<commit> 是 SDK 自动加的）
#   ③ 安装包文件名、绿色版文件名、安装包自身的 ProductVersion 都必须是 <Version>
#
# 用法（在仓库根目录）：
#   powershell -ExecutionPolicy Bypass -File tools\check-version.ps1
# 退出码 0 = 一致；非 0 = 有不一致（CI 直接失败）。

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $root 'wpf\LaunchDeck.App\LaunchDeck.App.csproj'
$dist = Join-Path $root 'dist'

$version = (Select-String -Path $csproj -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value
if (-not $version) { throw 'csproj 里找不到 <Version>' }
# 只匹配**真的写了一个版本号**的 FileVersion 元素，注释里提到这个标签不算
if (Select-String -Path $csproj -Pattern '<FileVersion>\s*[0-9]' -Quiet) {
    throw 'csproj 不应再写 <FileVersion>，版本号只能有 <Version> 一处'
}

$fail = @()

# Inno Setup 写进 VersionInfo 的字符串是**定长缓冲区**，会留尾随空格（"2.9.1      "）。
# 直接比较会假失败，统一 Trim 后再比。
function Trim-Str($v) { if ($null -eq $v) { return '' } return ([string]$v).Trim() }

$exe = Join-Path $dist 'publish\Yisun.exe'
if (-not (Test-Path $exe)) {
    $fail += "缺少 $exe（先跑 tools\build-release.ps1）"
}
else {
    $vi = (Get-Item $exe).VersionInfo
    $fv = Trim-Str $vi.FileVersion
    $pv = Trim-Str $vi.ProductVersion
    if ($fv -ne "$version.0") { $fail += "exe FileVersion=$fv，应为 $version.0" }
    if (-not $pv.StartsWith($version)) { $fail += "exe ProductVersion=$pv，应以 $version 开头" }
}

$setup = Join-Path $dist "Yisun-Setup-v$version.exe"
if (-not (Test-Path $setup)) {
    $fail += "缺少 $(Split-Path $setup -Leaf)"
}
else {
    $sv = Trim-Str (Get-Item $setup).VersionInfo.ProductVersion
    if ($sv -ne $version) { $fail += "安装包 ProductVersion=[$sv]，应为 $version" }
}

$zip = Join-Path $dist "Yisun-Portable-v$version.zip"
if (-not (Test-Path $zip)) { $fail += "缺少 $(Split-Path $zip -Leaf)" }

# 装错版本的残留（上一版产物没清干净）也算失败：防止手动上传时抓错文件
Get-ChildItem $dist -Filter 'Yisun-*-v*.exe' -ErrorAction SilentlyContinue | ForEach-Object {
    if ($_.Name -ne "Yisun-Setup-v$version.exe") { $fail += "dist 里有别的版本残留：$($_.Name)" }
}

if ($fail.Count -gt 0) {
    $fail | ForEach-Object { Write-Host "❌ $_" -ForegroundColor Red }
    exit 1
}

Write-Host "✅ 版本一致：$version（exe FileVersion $version.0 / 安装包 ProductVersion $sv / 产物文件名 v$version）" -ForegroundColor Green
