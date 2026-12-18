#Requires -Version 7
# README.md の利用者向けの部分（「## 開発者向け」より前）を、配布 zip に入れる HTML にする。
# ConvertFrom-Markdown（PowerShell 7 の Markdig）を使うので pwsh で実行する。
#
#   pwsh -NoProfile -File build\make-guide.ps1 -OutFile dist\使い方.html
param(
    [Parameter(Mandatory)] [string]$OutFile
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$lines = Get-Content -Encoding UTF8 (Join-Path $root 'README.md')

$end = [Array]::IndexOf($lines, '## 開発者向け')
if ($end -lt 0) { throw 'README.md に「## 開発者向け」がありません' }
$lines = $lines[0..($end - 1)]

# 開発者向けの資料（リポジトリ内のファイル）へのリンクは zip にないので外す
$lines = $lines | Where-Object { $_ -notmatch '\]\(docs/' }

# 末尾の区切り線と空行を外す
$text = ($lines -join "`n").TrimEnd()
$text = $text -replace '\n---$', ''

$body = (ConvertFrom-Markdown -InputObject $text).Html
$title = 'VoiScripterBoard の使い方'

$html = @"
<!DOCTYPE html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>$title</title>
<style>
  :root { color-scheme: light dark; --fg: #1f1f1f; --bg: #fbfbfa; --line: #dcdcd7; --head: #f0f0ec; --code: #ecece7; }
  @media (prefers-color-scheme: dark) {
    :root { --fg: #e6e6e6; --bg: #1a1a1a; --line: #3a3a3a; --head: #262626; --code: #2c2c2c; }
  }
  body { margin: 0; background: var(--bg); color: var(--fg); font-family: "Yu Gothic UI", "Meiryo UI", sans-serif; font-size: 15px; line-height: 1.75; }
  main { max-width: 880px; margin: 0 auto; padding: 32px 24px 64px; }
  h1 { font-size: 28px; margin: 0 0 16px; }
  h2 { font-size: 21px; margin: 48px 0 12px; padding-bottom: 6px; border-bottom: 1px solid var(--line); }
  h3 { font-size: 17px; margin: 32px 0 8px; }
  hr { border: none; border-top: 1px solid var(--line); margin: 40px 0; }
  ul, ol { padding-left: 1.6em; }
  li { margin: 2px 0; }
  table { border-collapse: collapse; margin: 12px 0; }
  th, td { border: 1px solid var(--line); padding: 6px 12px; text-align: left; vertical-align: top; }
  th { background: var(--head); }
  code { background: var(--code); border-radius: 4px; padding: 1px 5px; font-family: Consolas, monospace; font-size: 0.92em; }
  a { color: inherit; }
</style>
</head>
<body>
<main>
$body
</main>
</body>
</html>
"@

$dir = Split-Path -Parent $OutFile
if ($dir) { New-Item -ItemType Directory -Force $dir | Out-Null }
[System.IO.File]::WriteAllText($OutFile, $html, [System.Text.UTF8Encoding]::new($false))
