param($Metadata, $Options, $Shared, [string]$Output)

# Keep the upstream submodule pinned. Only the loadout factory and lifecycle
# entry points change in the Studio build. Fail if upstream moves an entry point.
$randomizer = 'addons/counterstrikesharp/plugins/BotRandomizer'
function Replace-Entry([string]$text, [string]$old, [string]$new) {
    if (!$text.Contains($old)) { throw "BotRandomizer entry point changed: $old" }
    return $text.Replace($old, $new)
}
$main = Get-Content "$randomizer/BotRandomizer.cs" -Raw
$main = Replace-Entry $main 'sealed class BotRandomizerPlugin' 'sealed partial class BotRandomizerPlugin'
$main = Replace-Entry $main 'LoadAttributeWriter();' "LoadAttributeWriter();`n        RegisterStudio();"
$round = 'private HookResult OnRoundPrestart(EventRoundPrestart @event, GameEventInfo info)'
$main = Replace-Entry ($main.Replace("`r`n", "`n")) "$round`n    {" "$round`n    {`n        ClearDrops();`n        ReloadStudio();"
$main = Replace-Entry $main '_roller.RollLoadout(team, music)' 'StudioLoadout(player.PlayerName, team, music)'
$main = Replace-Entry $main '_roller.RollLoadout((byte)@event.Team, music)' 'StudioLoadout(player.PlayerName, (byte)@event.Team, music)'
$main = Replace-Entry $main 'ModuleVersion => "1.3.5"' 'ModuleVersion => "1.3.5-studio.4"'
$main = Replace-Entry $main '_pendingRerolls.Remove(playerSlot);' "_pendingRerolls.Remove(playerSlot);`n        lastDrop.Remove(playerSlot);"
$global = 'global using System; global using System.Linq; global using System.Collections.Generic; global using System.IO; [assembly: System.Reflection.AssemblyVersion("2.0.0.0")]'
$roster = Get-Content 'addons/counterstrikesharp/plugins/BotCrosshair/GameRoster.cs' -Raw
$trees = @($Shared) + @([Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($roster),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content "$PSScriptRoot/RoundKnifeDrops.cs" -Raw)),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($global),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($main, $null, 'BotRandomizer.cs'),
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText((Get-Content "$PSScriptRoot/StudioRandomizer.cs" -Raw), $null, 'StudioRandomizer.cs'))
$trees += @(Get-ChildItem "$randomizer/Cosmetics" -Filter '*.cs' | ForEach-Object {
    $text = [IO.File]::ReadAllText($_.FullName)
    if ($_.Name -eq 'CosmeticApplicator.cs') {
        $text = Replace-Entry $text 'sealed class CosmeticApplicator' 'sealed partial class CosmeticApplicator'
    }
    [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree]::ParseText($text, $null, $_.Name)
})
$compiler = [Microsoft.CodeAnalysis.CSharp.CSharpCompilation]::Create('BotRandomizer',
    [Microsoft.CodeAnalysis.SyntaxTree[]]$trees, $Metadata, $Options)
$stream = [IO.MemoryStream]::new()
$result = $compiler.Emit($stream)
$result.Diagnostics | Where-Object Severity -ne Hidden | ForEach-Object { $_.ToString() }
if (!$result.Success) { throw 'BotRandomizer 编译失败。' }
New-Item -ItemType Directory -Path (Split-Path $Output) -Force | Out-Null
[IO.File]::WriteAllBytes((Join-Path $PWD $Output), $stream.ToArray())
$stream.Dispose()
