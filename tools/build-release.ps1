# 一瞬 Yisun 一键发版：publish → 绿色版 zip → Inno Setup 安装包
#
# 用法（在仓库根目录）：
#   powershell -ExecutionPolicy Bypass -File tools\build-release.ps1
#   powershell -ExecutionPolicy Bypass -File tools\build-release.ps1 -SkipInstaller
#
# 产物：dist\Yisun-Portable-v<版本>.zip、dist\Yisun-Setup-v<版本>.exe

param(
    [switch]$SkipInstaller,
    [switch]$SkipPortable
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root 'wpf\LaunchDeck.App'
$csproj = Join-Path $proj 'LaunchDeck.App.csproj'
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish'

# 版本号单一来源：csproj 的 <Version>
$version = (Select-String -Path $csproj -Pattern '<Version>([^<]+)</Version>').Matches[0].Groups[1].Value
if (-not $version) { throw 'csproj 里找不到 <Version>' }
Write-Host "== 版本 $version" -ForegroundColor Cyan

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $publish -Force | Out-Null

Write-Host "== 1/3 dotnet publish（框架依赖，win-x64）" -ForegroundColor Cyan
& dotnet publish $proj -c Release -r win-x64 --self-contained false `
    -p:DebugType=none -p:DebugSymbols=false -p:GenerateDocumentationFile=false `
    -o $publish -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish 失败' }

# 改名后 bin 目录里可能残留旧的 LaunchDeck.exe/dll，绝不打包进发布物
Get-ChildItem $publish -Filter 'LaunchDeck.*' -ErrorAction SilentlyContinue | Remove-Item -Force
Get-ChildItem $publish -Include '*.pdb', '*.xml' -File -ErrorAction SilentlyContinue | Remove-Item -Force

$exe = Join-Path $publish 'Yisun.exe'
if (-not (Test-Path $exe)) { throw "发布目录里没有 Yisun.exe：$publish" }
$sizeMB = [math]::Round(((Get-ChildItem $publish -File -Recurse | Measure-Object Length -Sum).Sum / 1MB), 1)
Write-Host "   Yisun.exe OK，共 $sizeMB MB" -ForegroundColor Green

if (-not $SkipPortable) {
    Write-Host "== 2/3 绿色版 zip" -ForegroundColor Cyan
    $portable = Join-Path $dist 'portable'
    Copy-Item $publish $portable -Recurse -Force
    $readme = Get-Content (Join-Path $root 'installer\PORTABLE-README.txt') -Raw -Encoding UTF8
    $readme = $readme -replace '__VERSION__', $version
    $readmePath = Join-Path $portable '使用说明.txt'
    [System.IO.File]::WriteAllText($readmePath, $readme, (New-Object System.Text.UTF8Encoding $true))
    $zip = Join-Path $dist "Yisun-Portable-v$version.zip"
    Compress-Archive -Path (Join-Path $portable '*') -DestinationPath $zip -CompressionLevel Optimal
    Write-Host ("   {0}（{1} MB）" -f (Split-Path $zip -Leaf), [math]::Round((Get-Item $zip).Length / 1MB, 1)) -ForegroundColor Green
}

if (-not $SkipInstaller) {
    Write-Host "== 3/3 Inno Setup" -ForegroundColor Cyan
    $iscc = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        'C:\Program Files (x86)\Inno Setup 6\ISCC.exe',
        'C:\Program Files\Inno Setup 6\ISCC.exe'
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw '未找到 ISCC.exe，请先安装 Inno Setup 6（winget install JRSoftware.InnoSetup）' }

    & $iscc (Join-Path $root 'installer\Yisun.iss') "/DAppVersion=$version" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup 编译失败' }
}

Write-Host "`n== 产物" -ForegroundColor Cyan
Get-ChildItem $dist -Filter 'Yisun-*' | ForEach-Object {
    Write-Host ("  {0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB)) -ForegroundColor Green
}
