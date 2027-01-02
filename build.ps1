# Sweep hyper 构建脚本
# 用法：
#   .\build.ps1                 编译出 out\Sweep.exe（单文件）
#   .\build.ps1 -SelfTest       编译后自动跑核心自检
#   .\build.ps1 -Run            编译后启动界面

param(
  [switch]$SelfTest,
  [switch]$Run
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$src  = Join-Path $root 'src'
$ui   = Join-Path $root 'ui'
$lib  = Join-Path $root 'lib'
$out  = Join-Path $root 'out'
$temp = Join-Path $root 'temp'
New-Item -ItemType Directory -Force -Path $out, $temp | Out-Null

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "找不到 csc.exe：$csc" }

# ---------- 1. 把 CSS / JS 内联成一个 HTML ----------
Write-Host '[1/3] 内联界面资源...'
$html = Get-Content (Join-Path $ui 'index.html') -Raw -Encoding UTF8
$css  = Get-Content (Join-Path $ui 'styles.css') -Raw -Encoding UTF8
$js   = Get-Content (Join-Path $ui 'app.js') -Raw -Encoding UTF8
$html = $html.Replace('/*__CSS__*/', $css).Replace('/*__JS__*/', $js)
$bundle = Join-Path $temp 'ui.html'
[System.IO.File]::WriteAllText($bundle, $html, (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("      ui.html = {0:N0} 字节" -f (Get-Item $bundle).Length)

# ---------- 2. 编译 ----------
Write-Host '[2/3] 编译...'
$csFiles = @()
$csFiles += Get-ChildItem (Join-Path $src '*.cs') | ForEach-Object { $_.FullName }
$csFiles += Get-ChildItem (Join-Path $src 'Core') -Filter *.cs | ForEach-Object { $_.FullName }

$exePath = Join-Path $out 'Sweep.exe'
$resources = @(
  "/resource:$bundle,ui.html",
  "/resource:$(Join-Path $lib 'Microsoft.Web.WebView2.Core.dll'),lib.Microsoft.Web.WebView2.Core.dll",
  "/resource:$(Join-Path $lib 'Microsoft.Web.WebView2.WinForms.dll'),lib.Microsoft.Web.WebView2.WinForms.dll",
  "/resource:$(Join-Path $lib 'WebView2Loader.dll'),lib.WebView2Loader.dll",
  "/resource:$(Join-Path $root 'build\icon.ico'),icon.ico"
)

$cscArgs = @(
  '/nologo', '/utf8output', '/codepage:65001',
  '/target:winexe', '/platform:x64', '/optimize+', '/warn:2',
  "/out:$exePath",
  "/win32icon:$(Join-Path $root 'build\icon.ico')",
  '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll',
  '/r:System.Windows.Forms.dll', '/r:System.Web.Extensions.dll',
  "/r:$(Join-Path $lib 'Microsoft.Web.WebView2.Core.dll')",
  "/r:$(Join-Path $lib 'Microsoft.Web.WebView2.WinForms.dll')"
) + $resources + $csFiles

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

$exe = Get-Item $exePath
Write-Host ("[3/3] 完成：{0}" -f $exe.FullName)
Write-Host ("      大小：{0:N0} 字节（{1:N2} MB）" -f $exe.Length, ($exe.Length / 1MB))

# ---------- 3. 发布副本 ----------
$release = Join-Path $root 'release'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$pubName = 'AI-Sweep-0.3.1-hyper.exe'
Copy-Item $exePath (Join-Path $release $pubName) -Force
Write-Host ("      发布：{0}" -f (Join-Path $release $pubName))

if ($SelfTest) {
  Write-Host ''
  Write-Host '=== 跑核心自检 ==='
  & $exePath '--selftest'
  Write-Host ("自检退出码：$LASTEXITCODE")
}

if ($Run) {
  Write-Host ''
  Write-Host '启动界面...'
  Start-Process $exePath
}