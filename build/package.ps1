# VoiScripterBoard の配布用 zip を作る。
# .NET を入れていない PC でも動くよう、ランタイムを同梱（自己完結）して win-x64 向けに発行する。
#
#   powershell -ExecutionPolicy Bypass -File build\package.ps1
#
# 出力: dist\VoiScripterBoard-<バージョン>-win-x64.zip（中に同名のフォルダ）
param(
    [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
[xml]$props = Get-Content -Encoding UTF8 (Join-Path $root 'Directory.Build.props')
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw 'Directory.Build.props に Version がありません' }

$name = "VoiScripterBoard-$version-win-x64"
$dist = Join-Path $root 'dist'
$stage = Join-Path $dist $name
$zip = Join-Path $dist "$name.zip"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

Write-Host "発行: $name"
dotnet publish (Join-Path $root 'src\VoiScripterBoard.App\VoiScripterBoard.App.csproj') `
    -c $Configuration -r win-x64 --self-contained true `
    -p:DebugType=none -p:DebugSymbols=false `
    -p:SatelliteResourceLanguages=ja `
    -o $stage
if ($LASTEXITCODE -ne 0) { throw "dotnet publish が失敗しました（$LASTEXITCODE）" }

# 実行に必要なもの（libmypaint のラッパーとブラシ）がそろっているか
foreach ($required in 'VoiScripterBoard.exe', 'vsb_mypaint.dll', 'Brushes\deevad_2B_pencil.myb') {
    if (-not (Test-Path (Join-Path $stage $required))) { throw "$required が発行先にありません" }
}

# 利用者向けの説明と、同梱しているソフトのライセンス
Copy-Item (Join-Path $PSScriptRoot 'package\はじめにお読みください.txt') $stage
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stage 'LICENSE.txt')
# 使い方は README.md の利用者向けの部分から作る（ConvertFrom-Markdown が要るので pwsh で実行）
if (-not (Get-Command pwsh -ErrorAction SilentlyContinue)) { throw '使い方.html を作るには PowerShell 7（pwsh）が必要です' }
pwsh -NoProfile -File (Join-Path $PSScriptRoot 'make-guide.ps1') -OutFile (Join-Path $stage '使い方.html')
if ($LASTEXITCODE -ne 0) { throw "使い方.html を作れませんでした（$LASTEXITCODE）" }
$licenses = Join-Path $stage 'licenses'
New-Item -ItemType Directory -Force $licenses | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'package\THIRD-PARTY-NOTICES.txt') $licenses
Move-Item (Join-Path $stage 'libmypaint-COPYING.txt') (Join-Path $licenses 'libmypaint-COPYING.txt') -Force
Move-Item (Join-Path $stage 'json-c-COPYING.txt') (Join-Path $licenses 'json-c-COPYING.txt') -Force
Copy-Item (Join-Path $root 'third_party\mypaint-brushes\COPYING') (Join-Path $licenses 'mypaint-brushes-COPYING.txt')
Copy-Item (Join-Path $root 'third_party\mypaint-brushes\AUTHORS') (Join-Path $licenses 'mypaint-brushes-AUTHORS.txt')
foreach ($f in 'COPYING', 'AUTHORS') {
    $p = Join-Path $stage "Brushes\$f"
    if (Test-Path $p) { Remove-Item $p }
}

Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "できました: $zip（$size MB）"
