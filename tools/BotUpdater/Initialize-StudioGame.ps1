param(
    [Parameter(Mandatory)]
    [string]$SourceGame,
    [string]$AppDirectory = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceGame).Path
$app = (Resolve-Path -LiteralPath $AppDirectory).Path
$copy = Join-Path $app 'StudioGame'
$target = Join-Path $copy 'game'
$ready = Join-Path $copy 'studio-game.ready'

if ($source.StartsWith($copy + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $copy.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $source -eq $copy -or $app -match '(?i)(^|[\\/])steamapps([\\/]|$)') {
    throw '请将 Studio 解压到 Steam 安装目录以外。'
}
if (Test-Path -LiteralPath $ready) { throw '独立副本已经准备好。现有副本没有被覆盖。' }
if (Get-Process cs2 -ErrorAction SilentlyContinue) { throw '请完全退出 CS2 后再创建独立副本。' }
if (!(Test-Path -LiteralPath (Join-Path $source 'bin/win64/cs2.exe')) -or
    !(Test-Path -LiteralPath (Join-Path $source 'csgo/backup/WithBots/gameinfo.gi'))) {
    throw '请选择已经安装原版人机插件的 CS2 game 文件夹。'
}
if (Test-Path -LiteralPath (Join-Path $source 'csgo/addons/counterstrikesharp/data/BotCrosshair/installed.json')) {
    throw 'Steam 目录还装有旧版 Studio。请先用旧版 Studio 恢复原版，再运行此脚本。'
}
foreach ($folder in @($source,$app,$copy)) {
    $item = Get-Item -LiteralPath $folder -ErrorAction SilentlyContinue
    while ($item) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "目录使用了链接：$($item.FullName)" }
        $item = $item.Parent
    }
}
foreach ($folder in @($source,$copy)) {
    if ((Test-Path -LiteralPath $folder) -and
        (Get-ChildItem -LiteralPath $folder -Force -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
        throw "目录包含链接，请使用普通目录：$folder"
    }
}

New-Item -ItemType Directory -Path $target -Force | Out-Null
Write-Host '正在复制 CS2 文件。原版目录只用于读取，完整复制可能需要几分钟。'
& robocopy.exe $source $target /E /XJ /R:1 /W:1 /MT:12 /NFL /NDL /NP
if ($LASTEXITCODE -ge 8) { throw "复制未完成，robocopy 返回 $LASTEXITCODE。可以重新运行本脚本继续复制。" }
Set-Content -LiteralPath (Join-Path $target 'bin/win64/steam_appid.txt') -Value '730' -Encoding ascii
Set-Content -LiteralPath $ready -Value '730' -Encoding ascii
Write-Host "Studio 独立副本已建立：$target"
exit 0
