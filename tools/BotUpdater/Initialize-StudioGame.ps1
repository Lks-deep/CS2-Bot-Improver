param(
    [Parameter(Mandatory)]
    [string]$SourceGame,
    [string]$BasePackage,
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
if (!(Test-Path -LiteralPath (Join-Path $source 'bin/win64/cs2.exe') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $source 'csgo/gameinfo.gi') -PathType Leaf)) {
    throw '请选择 Steam 安装目录下的 CS2 game 文件夹。里面应有 bin 和 csgo。'
}
if ($BasePackage) {
    $BasePackage = (Resolve-Path -LiteralPath $BasePackage).Path
    $expectedHash = '8F6013BE680236E47FF984E85CA9F6D06224E9F6CDE2A293DF7296639028B515'
    if ((Get-FileHash -LiteralPath $BasePackage -Algorithm SHA256).Hash -ne $expectedHash) {
        throw '基础包版本不匹配。请选择 ed0ard v1.4.10 发布页的 Windows 标准包 CS2BotImprover.zip。'
    }
} elseif (!(Test-Path -LiteralPath (Join-Path $source 'csgo/backup/WithBots/gameinfo.gi') -PathType Leaf)) {
    throw '此游戏还没有安装原版插件。请选中官方 ZIP，或传入 -BasePackage。'
}
if (Test-Path -LiteralPath (Join-Path $source 'csgo/addons/counterstrikesharp/data/BotCrosshair/installed.json')) {
    throw 'Steam 目录还装有旧版 Studio。请先用旧版 Studio 恢复原版，再运行此脚本。'
}
if (!$BasePackage) {
    $releaseFolder = Join-Path $app 'releases'
    if (Test-Path -LiteralPath $releaseFolder) {
        $manifest = Get-ChildItem -LiteralPath $releaseFolder -Directory | Where-Object {
            $_.Name -match '^\d+\.\d+\.\d+$' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'release.json'))
        } | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
        if ($manifest) {
            $original = (Get-Content -LiteralPath (Join-Path $manifest.FullName 'release.json') -Raw -Encoding UTF8 | ConvertFrom-Json).Original
            foreach ($file in $original.PSObject.Properties) {
                $path = Join-Path (Join-Path $source 'csgo') $file.Name
                if (!$file.Value) {
                    $matchesBaseline = !(Test-Path -LiteralPath $path)
                } else {
                    $matchesBaseline = (Test-Path -LiteralPath $path -PathType Leaf) -and
                        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -eq $file.Value
                }
                if (!$matchesBaseline) { throw "现有插件与需要的原版基础包不匹配，请返回并选择官方 ZIP。文件：$($file.Name)" }
            }
        }
    }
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
if ($BasePackage) {
    # Only the hash-checked original release is opened. Panel and its gameinfo
    # are unnecessary here: Studio writes its own gameinfo from WithBots on launch.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($BasePackage)
    try {
        $csgo = Join-Path $target 'csgo'
        foreach ($entry in $archive.Entries) {
            if (!$entry.Name -or $entry.FullName -in @('Panel.exe', 'gameinfo.gi')) { continue }
            $destination = Join-Path $csgo $entry.FullName
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destination, $true)
        }
    } finally { $archive.Dispose() }
}
Set-Content -LiteralPath (Join-Path $target 'bin/win64/steam_appid.txt') -Value '730' -Encoding ascii
Set-Content -LiteralPath $ready -Value '730' -Encoding ascii
Write-Host "Studio 独立副本已建立：$target"
exit 0
