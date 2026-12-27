param(
    [Parameter(Mandatory)] [string]$Game,
    [string]$Controller = 'build/controller/unpacked',
    [switch]$StageOnly,
    [string]$Notes = "Dust II 跑刀赶路，接近交汇点或发现敌情时切枪。根据路线和队友目击选择预瞄位置，回防时减少无关停顿。`n`n控制台输入 bot_crosshair 查看切刀、切枪和回防计数。"
)

$ErrorActionPreference = 'Stop'
$source = 'addons/counterstrikesharp/plugins/BotCrosshair'
$project = [xml](Get-Content "$source/BotCrosshair.csproj" -Raw)
$version = $project.Project.PropertyGroup.Version
$app = 'outputs/CS2BotUpdater'
$release = "$app/releases/$version"
$css = "$Game/addons/counterstrikesharp"
$api = 'addons/counterstrikesharp/shared/BotControllerApi/BotControllerApi.dll'
$plugin = 'addons/counterstrikesharp/plugins/BotCrosshair/BotCrosshair.dll'
if (Test-Path "$release/release.json") { throw "已发布 $version，请先增加版本号。" }
if (!(Select-String -Path "$source/BotCrosshair.cs" -SimpleMatch "ModuleVersion => `"$version`"")) {
    throw '插件和项目的版本号不同。'
}

# Compile against the game installation, without copying the CounterStrikeSharp runtime.
$runtime = Get-ChildItem "$css/dotnet/shared/Microsoft.NETCore.App" -Directory |
    Where-Object Name -Like '10.*' | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$refs = @((Get-ChildItem $runtime.FullName -Filter '*.dll' | Where-Object {
    $_.Name -match '^(System\.|mscorlib|netstandard)' -and $_.Name -notmatch 'Native'
}).FullName)
$refs += @("$css/api/CounterStrikeSharp.API.dll", "$css/api/Microsoft.Extensions.Logging.Abstractions.dll",
    (Resolve-Path "$Controller/$api").Path)
$metadata = [Microsoft.CodeAnalysis.MetadataReference[]]@($refs | ForEach-Object {
    [Microsoft.CodeAnalysis.MetadataReference]::CreateFromFile($_)
})
$globals = "global using System; global using System.Linq; global using System.Collections.Generic; [assembly: System.Reflection.AssemblyVersion(`"$version.0`")]"
$trees = @([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($globals))
$trees += @(Get-ChildItem $source -Filter '*.cs' | ForEach-Object {
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($_.FullName), $null, $_.FullName)
})
$options = [Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions]::new([Microsoft.CodeAnalysis.OutputKind]::DynamicallyLinkedLibrary).
    WithOptimizationLevel([Microsoft.CodeAnalysis.OptimizationLevel]::Release).
    WithNullableContextOptions([Microsoft.CodeAnalysis.NullableContextOptions]::Enable)
$compile = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('BotCrosshair',
    [Microsoft.CodeAnalysis.SyntaxTree[]]$trees, $metadata, $options)
$stream = [IO.MemoryStream]::new()
$result = $compile.Emit($stream)
$result.Diagnostics | Where-Object Severity -ne Hidden | ForEach-Object { $_.ToString() }
if (!$result.Success) { throw '插件编译失败。' }
New-Item -ItemType Directory -Path (Split-Path "$release/$plugin") -Force | Out-Null
[IO.File]::WriteAllBytes((Join-Path $PWD "$release/$plugin"), $stream.ToArray())
$stream.Dispose()

$files = @($api, 'addons/BotController/bin/win64/BotController.dll', 'addons/BotController/gamedata.json',
    'addons/counterstrikesharp/plugins/BotControllerImpl/BotControllerImpl.dll')
foreach ($file in $files) {
    New-Item -ItemType Directory -Path (Split-Path "$release/$file") -Force | Out-Null
    Copy-Item "$Controller/$file" "$release/$file"
}
$original = @{}
$hashes = @{}
foreach ($file in $files + $plugin) {
    $hashes[$file] = (Get-FileHash "$release/$file").Hash
    $original[$file] = if ($file -eq $plugin) { $null } else { (Get-FileHash "$Game/$file").Hash }
}
$previous = Get-ChildItem "$app/releases" -Directory | Where-Object {
    Test-Path (Join-Path $_.FullName 'release.json')
} | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if ($previous) {
    $original = (Get-Content (Join-Path $previous.FullName 'release.json') -Raw | ConvertFrom-Json).Original
}
# A running updater can consume a new release without replacing its executable.
$exe = Get-Item "$app/CS2BotUpdater.exe" -ErrorAction SilentlyContinue
$ui = Get-ChildItem 'tools/BotUpdater' -Filter '*.cs' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$exe -or $ui.LastWriteTime -gt $exe.LastWriteTime) {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:outputs\CS2BotUpdater\CS2BotUpdater.exe tools\BotUpdater\Installer.cs tools\BotUpdater\Program.cs
    if ($LASTEXITCODE) { throw '更新器编译失败。' }
}
Copy-Item 'addons/BotController/LICENSE.AGPL3' "$release/BotController-LICENSE.txt"
$manifest = @{ Version = $version; Notes = $Notes; Files = $hashes; Original = $original } | ConvertTo-Json
Set-Content "$release/release.tmp" $manifest -Encoding utf8
if (!$StageOnly) { Rename-Item "$release/release.tmp" 'release.json' }
