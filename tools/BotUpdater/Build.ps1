param(
    [Parameter(Mandatory)] [string]$Game,
    [string]$Controller = 'build/controller/unpacked',
    [switch]$StageOnly,
    [switch]$ReuseStudio,
    [string]$StudioExe = 'CS2BotStudio.exe',
    [string]$Notes = "玩家饰品与默认外观、单点和压枪扫射、沙二回防与枪声转向。"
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
$randomizer = 'addons/counterstrikesharp/plugins/BotRandomizer/BotRandomizer.dll'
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
$globals = "global using System; global using System.Linq; global using System.Collections.Generic; global using System.IO; [assembly: System.Reflection.AssemblyVersion(`"$version.0`")]"
$trees = @([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($globals))
$trees += @(Get-ChildItem $source -Filter '*.cs' | ForEach-Object {
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText([IO.File]::ReadAllText($_.FullName), $null, $_.FullName)
})
$shared = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content 'tools/BotUpdater/StudioSettings.cs' -Raw))
$tuning = [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content 'tools/BotUpdater/TuningCatalog.cs' -Raw))
$trees += @($shared, $tuning)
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
& "$PSScriptRoot/BuildRandomizer.ps1" -Metadata $metadata -Options $options -Shared @($shared, $tuning) -Output "$release/$randomizer"

$nade = 'addons/counterstrikesharp/plugins/NadeSystem/NadeSystem.dll'
& "$PSScriptRoot/BuildNades.ps1" -Metadata $metadata -Options $options -Output "$release/$nade"
Copy-Item 'addons/counterstrikesharp/plugins/NadeSystem/LICENSE' "$release/NadeSystem-LICENSE.txt"
$botState = 'addons/counterstrikesharp/plugins/BotState/BotState.dll'
& "$PSScriptRoot/BuildState.ps1" -Metadata $metadata -Options $options -Output "$release/$botState"
Copy-Item 'addons/counterstrikesharp/plugins/BotState/LICENSE' "$release/BotState-LICENSE.txt"
$files = @($api, 'addons/BotController/bin/win64/BotController.dll', 'addons/BotController/gamedata.json',
    'addons/counterstrikesharp/plugins/BotControllerImpl/BotControllerImpl.dll')
foreach ($file in $files) {
    New-Item -ItemType Directory -Path (Split-Path "$release/$file") -Force | Out-Null
    Copy-Item "$Controller/$file" "$release/$file"
}
$original = @{}
$hashes = @{}
foreach ($file in $files + $plugin + $randomizer + $nade + $botState) {
    $hashes[$file] = (Get-FileHash "$release/$file").Hash
    $original[$file] = if ($file -eq $plugin) { $null } else { (Get-FileHash "$Game/$file").Hash }
}
$previous = Get-ChildItem "$app/releases" -Directory | Where-Object {
    Test-Path (Join-Path $_.FullName 'release.json')
} | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
if ($previous) {
    $prior = (Get-Content (Join-Path $previous.FullName 'release.json') -Raw | ConvertFrom-Json -AsHashtable).Original
    foreach ($file in $prior.Keys) { $original[$file] = $prior[$file] }
}
if ($ReuseStudio) {
    if (!(Test-Path "$app/CS2BotStudio.exe" -PathType Leaf)) { throw '未找到可复用的 Studio。' }
} else {
    & "$PSScriptRoot/BuildStudio.ps1" -App $app -Executable $StudioExe
}
node "$PSScriptRoot/catalog-labels.cjs" $Game "$app/catalog-labels.json" schinese
if ($LASTEXITCODE) { throw '中文饰品名称目录生成失败。' }
node "$PSScriptRoot/catalog-labels.cjs" $Game "$app/catalog-labels-en.json" english
if ($LASTEXITCODE) { throw '英文饰品名称目录生成失败。' }
Copy-Item 'addons/BotController/LICENSE.AGPL3' "$release/BotController-LICENSE.txt"
Copy-Item 'addons/counterstrikesharp/plugins/BotRandomizer/LICENSE' "$release/BotRandomizer-LICENSE.txt"
$manifest = @{ Version = $version; Notes = $Notes; Files = $hashes; Original = $original } | ConvertTo-Json
Set-Content "$release/release.tmp" $manifest -Encoding utf8
if (!$StageOnly) { Rename-Item "$release/release.tmp" 'release.json' }
